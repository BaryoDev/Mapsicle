"""A read-only copy of api.nuget.org, served over a unix socket. It is the only thing a restore can reach.

It answers GET and HEAD for three kinds of address and refuses everything else, so there is nothing to
upload to and no other host to ask for. Answers are kept on disk and never refreshed, so a floating
version resolves to the same package before and after a move.

Packages in the local feed folder (our own unpublished builds) are listed alongside the public ones and
win when both have a version. They are never put in the shared folder, because a local version number can
be packed again with different content.
"""
import gzip
import hashlib
import http.server
import json
import os
import re
import shutil
import socketserver
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.request
import zipfile
from concurrent.futures import ThreadPoolExecutor

from . import packages

UPSTREAM = "https://api.nuget.org"
BASE = "http://127.0.0.1:5555"
ID = r"[a-z0-9_][a-z0-9_.\-]{0,127}"
VERSION = r"[0-9][0-9a-z.\-+]{0,127}"
VERSIONS = re.compile(r"/v3-flatcontainer/(%s)/index\.json" % ID)
PACKAGE = re.compile(r"/v3-flatcontainer/(%s)/(%s)/\1\.\2\.nupkg" % (ID, VERSION))
NUSPEC = re.compile(r"/v3-flatcontainer/(%s)/(%s)/\1\.nuspec" % (ID, VERSION))
REGISTRATION = re.compile(
    r"/v3/registration5-gz-semver2/%s/(index|%s|page/%s/%s)\.json" % (ID, VERSION, VERSION, VERSION))
MAX_PACKAGE = 700 * 1024 ** 2
MISSING_TTL = 24 * 3600

INDEX = json.dumps({"version": "3.0.0", "resources": [
    {"@id": BASE + "/v3-flatcontainer/", "@type": "PackageBaseAddress/3.0.0"},
    {"@id": BASE + "/v3/registration5-gz-semver2/", "@type": "RegistrationsBaseUrl/3.6.0"},
    {"@id": BASE + "/v3/registration5-gz-semver2/", "@type": "RegistrationsBaseUrl/Versioned"},
]}).encode()


class NotFound(Exception):
    pass


class Store:
    def __init__(self, root, feed=None, reserve=6 * 1024 ** 3):
        self.root, self.feed, self.reserve = root, feed, reserve
        self.shared = os.path.join(root, "shared")
        self.files = os.path.join(root, "http")
        os.makedirs(self.shared, exist_ok=True)
        os.makedirs(self.files, exist_ok=True)
        self.locks, self.guard = {}, threading.Lock()
        self.unpacker = ThreadPoolExecutor(1)
        self.requests = self.fetched = self.fetched_bytes = 0
        self._local, self._local_stamp = {}, None

    def _lock(self, key):
        with self.guard:
            return self.locks.setdefault(key, threading.Lock())

    def fetch(self, path):
        """The path is always one this module built or matched, so it cannot name another host."""
        target = os.path.join(self.files, hashlib.sha256(path.encode()).hexdigest())
        with self._lock(path):
            if os.path.exists(target):
                return target
            missing = target + ".404"
            if os.path.exists(missing) and time.time() - os.path.getmtime(missing) < MISSING_TTL:
                raise NotFound(path)
            if shutil.disk_usage(self.root).free < self.reserve:
                raise OSError("mirror stopped fetching, disk is low")
            for attempt in range(4):
                try:
                    self._download(path, target)
                    return target
                except urllib.error.HTTPError as error:
                    if error.code == 404:
                        open(missing, "w").close()
                        raise NotFound(path)
                    failure = error
                except OSError as error:
                    failure = error
                time.sleep(2 ** attempt)
            raise failure

    def _download(self, path, target):
        with urllib.request.urlopen(UPSTREAM + path, timeout=120) as reply:
            handle, partial = tempfile.mkstemp(dir=self.files)
            try:
                size = 0
                with os.fdopen(handle, "wb") as sink:
                    while True:
                        block = reply.read(1024 * 1024)
                        if not block:
                            break
                        size += len(block)
                        if size > MAX_PACKAGE:
                            raise ValueError("package is over the size limit")
                        sink.write(block)
                expected = reply.headers.get("Content-Length")
                if expected and int(expected) != size:
                    raise OSError("short read")
                os.rename(partial, target)
            except BaseException:
                os.unlink(partial)
                raise
        with self.guard:
            self.fetched += 1
            self.fetched_bytes += size

    def local(self):
        if not self.feed or not os.path.isdir(self.feed):
            return {}
        found = sorted(e.path for e in os.scandir(self.feed) if e.name.endswith(".nupkg"))
        stamp = [(p, os.path.getmtime(p)) for p in found]
        with self.guard:
            if stamp != self._local_stamp:
                self._local = {}
                for path in found:
                    with zipfile.ZipFile(path) as archive:
                        text = archive.read(packages.read_nuspec(archive)).decode("utf-8-sig")
                    name = re.search(r"<id>\s*([^<\s]+)", text).group(1).lower()
                    version = re.search(r"<version>\s*([^<\s]+)", text).group(1).lower().split("+")[0]
                    self._local.setdefault(name, {})[version] = path
                self._local_stamp = stamp
            return self._local

    def versions(self, name):
        local = self.local().get(name, {})
        try:
            with open(self.fetch("/v3-flatcontainer/%s/index.json" % name)) as source:
                public = json.load(source)["versions"]
        except NotFound:
            if not local:
                raise
            public = []
        return json.dumps({"versions": public + sorted(v for v in local if v not in public)}).encode()

    def package(self, name, version):
        local = self.local().get(name, {}).get(version)
        if local:
            return local
        fetched = self.fetch("/v3-flatcontainer/%s/%s/%s.%s.nupkg" % (name, version, name, version))
        self.unpacker.submit(self._share, fetched, name, version)
        return fetched

    def _share(self, nupkg, name, version):
        try:
            packages.unpack(nupkg, name, version, self.shared)
        except Exception as error:
            print("mirror: could not unpack %s %s: %s" % (name, version, error), file=sys.stderr)

    def settle(self):
        """Waits until every package served so far is in the shared folder."""
        self.unpacker.submit(lambda: None).result()

    def drop_downloads(self, older_than=1800):
        """A package that is in the shared folder does not need its download kept too."""
        self.settle()
        for entry in list(os.scandir(self.files)):
            try:
                if entry.stat().st_mtime > time.time() - older_than:
                    continue
                with open(entry.path, "rb") as source:
                    if source.read(2) != b"PK":
                        continue
                os.unlink(entry.path)
            except OSError:
                pass


class Handler(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    server_version = "compat-lab-mirror"
    sys_version = ""
    timeout = 300

    def do_GET(self):
        store = self.server.store
        store.requests += 1
        path = self.path.split("?")[0].lower()
        try:
            if path == "/v3/index.json":
                return self._send(INDEX, "application/json")
            match = VERSIONS.fullmatch(path)
            if match:
                return self._send(store.versions(match.group(1)), "application/json")
            match = PACKAGE.fullmatch(path)
            if match:
                return self._send_file(store.package(*match.groups()))
            match = NUSPEC.fullmatch(path)
            if match:
                with zipfile.ZipFile(store.package(*match.groups())) as archive:
                    return self._send(archive.read(packages.read_nuspec(archive)), "application/xml")
            if REGISTRATION.fullmatch(path):
                return self._send(self._registration(store, path), "application/json")
            self._send(b"not served here", "text/plain", 404)
        except NotFound:
            self._send(b"not found", "text/plain", 404)
        except (BrokenPipeError, ConnectionResetError):
            self.close_connection = True
        except Exception as error:
            print("mirror: %s: %s" % (path, error), file=sys.stderr)
            self._send(b"mirror error", "text/plain", 502)

    do_HEAD = do_GET

    @staticmethod
    def _registration(store, path):
        with open(store.fetch(path), "rb") as source:
            data = source.read()
        if data[:2] == b"\x1f\x8b":
            data = gzip.decompress(data)
        return data.replace(UPSTREAM.encode(), BASE.encode())

    def _send(self, body, kind, status=200):
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def _send_file(self, path):
        with open(path, "rb") as source:
            self.send_response(200)
            self.send_header("Content-Type", "application/octet-stream")
            self.send_header("Content-Length", str(os.fstat(source.fileno()).st_size))
            self.end_headers()
            if self.command != "HEAD":
                shutil.copyfileobj(source, self.wfile, 1024 * 1024)

    def address_string(self):
        return "sandbox"

    def log_message(self, *_):
        pass


class Server(socketserver.ThreadingMixIn, socketserver.UnixStreamServer):
    daemon_threads = True
    request_queue_size = 256

    def __init__(self, path, store):
        if os.path.exists(path):
            os.unlink(path)
        self.store = store
        super().__init__(path, Handler)
        os.chmod(path, 0o666)

    def handle_error(self, *_):
        pass


def start(path, store):
    server = Server(path, store)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    return server
