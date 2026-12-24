"""Keeps the built output of projects, each file once, so that a new drop-in or a new runner needs no new build."""
import hashlib
import json
import os
import shutil
import stat
import threading
import time

LEFT_OUT = (".pdb", ".xml", ".cache")


class Kept:
    def __init__(self, root):
        self.root = root
        self.objects = os.path.join(root, "objects")
        os.makedirs(self.objects, exist_ok=True)
        os.chmod(root, 0o711)

    def _object(self, digest):
        return os.path.join(self.objects, digest[:2], digest)

    def add_bytes(self, data):
        digest = hashlib.sha256(data).hexdigest()
        path = self._object(digest)
        if os.path.exists(path):
            os.utime(path)
        else:
            os.makedirs(os.path.dirname(path), exist_ok=True)
            part = "%s.%d-%d.part" % (path, os.getpid(), threading.get_ident())
            with open(part, "wb") as sink:
                sink.write(data)
            os.chmod(part, 0o644)
            os.rename(part, path)
        return digest

    def add_folder(self, folder):
        """A project wrote this folder, so links are left out and nothing outside it is read."""
        files = {}
        for at, folders, names in os.walk(folder):
            for name in names:
                path = os.path.join(at, name)
                if name.lower().endswith(LEFT_OUT) or not stat.S_ISREG(os.lstat(path).st_mode):
                    continue
                handle = os.open(path, os.O_RDONLY | os.O_NOFOLLOW)
                with os.fdopen(handle, "rb") as source:
                    files[os.path.relpath(path, folder)] = self.add_bytes(source.read())
        return files

    def read(self, digest):
        with open(self._object(digest), "rb") as source:
            return source.read()

    def lay_out(self, files, target, uid):
        """Hard links to files that belong to root, so the sandbox account can read them and not change them."""
        os.makedirs(target)
        os.chown(target, uid, uid)
        for name, digest in files.items():
            path = os.path.join(target, name)
            folder = os.path.dirname(path)
            if not os.path.isdir(folder):
                os.makedirs(folder)
            os.link(self._object(digest), path)

    def record(self, repo):
        return os.path.join(self.root, repo.replace("/", "__") + ".json")

    def save(self, repo, record):
        with open(self.record(repo) + ".part", "w") as sink:
            json.dump(record, sink)
        os.rename(self.record(repo) + ".part", self.record(repo))

    def load(self, repo):
        try:
            with open(self.record(repo)) as source:
                return json.load(source)
        except FileNotFoundError:
            return None

    def forget(self, repo):
        if os.path.exists(self.record(repo)):
            os.unlink(self.record(repo))

    def clean(self):
        """Removes files no project uses any more. Another worker may still be adding recent ones."""
        recent = time.time() - 2 * 3600
        used = set()
        for name in os.listdir(self.root):
            if name.endswith(".json"):
                with open(os.path.join(self.root, name)) as source:
                    for lane in json.load(source)["lanes"].values():
                        for output in lane.get("outputs", []):
                            used.update(output["files"].values())
        for folder in os.scandir(self.objects):
            for entry in os.scandir(folder.path):
                if entry.name not in used and entry.stat().st_mtime < recent:
                    os.unlink(entry.path)

    def remove(self):
        shutil.rmtree(self.root, ignore_errors=True)
