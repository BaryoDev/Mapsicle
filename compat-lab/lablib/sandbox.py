"""Runs one command of a stranger's project with nothing worth stealing in reach.

Everything a project can execute (restore, build, test, and the migration command, which may load the
project) goes through run(). Three layers have to fail together before it matters:

- bubblewrap gives it its own user, pid, ipc, mount, cgroup and network namespace, a cleared
  environment, and a file system made of the few folders listed in run();
- the process belongs to an account that owns nothing on this machine except the work folder;
- a system call filter closes what namespaces leave open (see seccomp.py).
"""
import os
import re
import resource
import shutil
import signal
import stat
import subprocess
import tempfile
import threading
import time
from dataclasses import dataclass, field

from . import seccomp

UID = 64001
PYTHON = "/usr/bin/python3.12"
FORWARD = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "inside", "forward.py")
CGROUPS = "/sys/fs/cgroup"
LOG_LIMIT = 40 * 1024 ** 2
GB = 1024 ** 3
IDLE_SHARE = 0.02   # of one processor, about twice what a waiting test host uses


@dataclass
class Limits:
    seconds: int = 900
    memory: int = 5 * GB
    tasks: int = 3000
    file_size: int = 4 * GB
    disk: int = 10 * GB
    free_floor: int = 4 * GB
    processors: int = 2
    idle: int = 0   # seconds without real work after which it is waiting for something that will not come


@dataclass
class Result:
    exit: int
    seconds: float
    killed: str = ""
    log: str = ""
    peak_memory: int = 0


@dataclass
class Mounts:
    work: str
    lab: str
    results: str = ""
    dotnet: str = ""
    shared: str = ""
    socket: str = ""
    extra: list = field(default_factory=list)   # (host path, path inside), always read only


class Cgroup:
    """Memory and task limits for the whole tree. Refuses to run without them."""

    def __init__(self, limits):
        self.paths = {}
        name = "compat-lab-" + os.path.basename(tempfile.mktemp())
        with open("/proc/self/cgroup") as source:
            own = {line.split(":")[1]: line.strip().split(":", 2)[2] for line in source}
        for controller, settings in (
            ("memory", (("memory.limit_in_bytes", limits.memory),)),
            ("pids", (("pids.max", limits.tasks),)),
            ("cpuacct", ()),
        ):
            path = os.path.join(CGROUPS, controller, own[controller].lstrip("/"), name)
            os.mkdir(path)
            self.paths[controller] = path
            for key, value in settings:
                with open(os.path.join(path, key), "w") as sink:
                    sink.write(str(value))

    def _read(self, controller, key):
        try:
            with open(os.path.join(self.paths[controller], key)) as source:
                return source.read()
        except OSError:
            return ""

    def members(self):
        return [int(p) for p in self._read("pids", "cgroup.procs").split()]

    def out_of_memory(self):
        match = re.search(r"oom_kill (\d+)", self._read("memory", "memory.oom_control"))
        return bool(match and int(match.group(1)))

    def peak(self):
        return int(self._read("memory", "memory.max_usage_in_bytes") or 0)

    def processor_seconds(self):
        return int(self._read("cpuacct", "cpuacct.usage") or 0) / 1e9

    def kill(self):
        for _ in range(200):
            members = self.members()
            if not members:
                return
            for pid in members:
                try:
                    os.kill(pid, signal.SIGKILL)
                except ProcessLookupError:
                    pass
            time.sleep(0.05)
        raise RuntimeError("a sandboxed process survived SIGKILL")

    def close(self):
        for path in self.paths.values():
            for _ in range(100):
                try:
                    os.rmdir(path)
                    break
                except OSError:
                    time.sleep(0.05)


def environment(processors):
    return {
        "PATH": "/dotnet:/usr/bin",
        "HOME": "/home/lab",
        "USER": "lab",
        "LANG": "en_US.UTF-8",
        "TZ": "UTC",
        "TMPDIR": "/tmp",
        "DOTNET_ROOT": "/dotnet",
        "DOTNET_CLI_HOME": "/home/lab",
        "DOTNET_CLI_TELEMETRY_OPTOUT": "1",
        "DOTNET_NOLOGO": "1",
        "DOTNET_SKIP_FIRST_TIME_EXPERIENCE": "1",
        "DOTNET_GENERATE_ASPNET_CERTIFICATE": "false",
        "DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE": "1",
        "DOTNET_SKIP_WORKLOAD_INTEGRITY_CHECK": "1",
        "DOTNET_NUGET_SIGNATURE_VERIFICATION": "false",
        "DOTNET_ROLL_FORWARD": "Major",
        "DOTNET_PROCESSOR_COUNT": str(processors),
        # .NET backs executable memory with a sparse 2 GB file, which the file size limit would refuse.
        "DOTNET_EnableWriteXorExecute": "0",
        "DOTNET_DbgEnableMiniDump": "0",
        "MSBUILDDISABLENODEREUSE": "1",
        "NUGET_PACKAGES": "/work/pkgs",
        "NUGET_FALLBACK_PACKAGES": "/shared",
        "NUGET_HTTP_CACHE_PATH": "/tmp/nuget-http",
        "NUGET_XMLDOC_MODE": "skip",
        "HUSKY": "0",
        "NBGV_GitEngine": "Disabled",
    }


def etc_folder(target):
    """The /etc the sandbox sees. The host's holds the proxy's certificate and account names."""
    os.makedirs(target, exist_ok=True)
    for name, text in {
        "passwd": "root:x:0:0:root:/nowhere:/bin/false\nlab:x:1000:1000:lab:/home/lab:/bin/bash\n",
        "group": "root:x:0:\nlab:x:1000:\n",
        "hosts": "127.0.0.1 localhost\n::1 localhost\n",
        "hostname": "sandbox\n",
        "nsswitch.conf": "passwd: files\ngroup: files\nhosts: files\n",
        "resolv.conf": "",
        "machine-id": "0" * 32 + "\n",
        "os-release": 'NAME="Ubuntu"\nID=ubuntu\nID_LIKE=debian\nVERSION_ID="24.04"\nPRETTY_NAME="Ubuntu 24.04"\n',
    }.items():
        with open(os.path.join(target, name), "w") as sink:
            sink.write(text)
    return target


def arguments(mounts, limits, network, etc, filter_fd, cwd, variables, command):
    """network is "mirror" or "none". The mirror's socket is only mounted for the first."""
    args = [
        "/usr/bin/bwrap",
        "--unshare-user", "--unshare-pid", "--unshare-ipc", "--unshare-uts", "--unshare-net",
        "--unshare-cgroup", "--disable-userns",
        "--uid", "1000", "--gid", "1000", "--hostname", "sandbox",
        "--cap-drop", "ALL", "--new-session", "--die-with-parent",
        "--seccomp", str(filter_fd), "--clearenv",
        "--ro-bind", "/usr", "/usr",
        # The host keeps its proxy certificates and its own tools here.
        "--tmpfs", "/usr/local",
        "--symlink", "usr/bin", "/bin", "--symlink", "usr/sbin", "/sbin",
        "--symlink", "usr/lib", "/lib", "--symlink", "usr/lib64", "/lib64",
        "--ro-bind", etc, "/etc",
        "--ro-bind", "/etc/ld.so.cache", "/etc/ld.so.cache",
        "--ro-bind", "/etc/ssl/openssl.cnf", "/etc/ssl/openssl.cnf",
        "--ro-bind", "/usr/share/ca-certificates/mozilla", "/etc/ssl/certs",
        "--ro-bind", "/usr/share/zoneinfo/Etc/UTC", "/etc/localtime",
        "--proc", "/proc", "--dev", "/dev",
        "--size", str(512 * 1024 ** 2), "--tmpfs", "/dev/shm",
        "--size", str(512 * 1024 ** 2), "--tmpfs", "/home/lab",
        "--bind", mounts.work, "/work",
        "--bind", os.path.join(mounts.work, ".tmp"), "/tmp",
        "--ro-bind", mounts.lab, "/lab",
    ]
    if mounts.dotnet:
        args += ["--ro-bind", mounts.dotnet, "/dotnet"]
    if mounts.shared:
        args += ["--ro-bind", mounts.shared, "/shared"]
    if mounts.results:
        args += ["--bind", mounts.results, "/results"]
    for host, inside in mounts.extra:
        args += ["--ro-bind", host, inside]
    if network == "mirror":
        args += ["--ro-bind", mounts.socket, "/mirror.sock"]
        command = [PYTHON, "-I", "/lab/forward.py"] + command
    elif network != "none":
        raise ValueError(network)
    args += ["--remount-ro", "/dev", "--remount-ro", "/usr/local", "--remount-ro", "/"]
    for name, value in {**environment(limits.processors), **(variables or {})}.items():
        args += ["--setenv", name, value]
    return args + ["--chdir", cwd, "--"] + command


def run(command, mounts, log, network="none", limits=None, cwd="/work", variables=None):
    limits = limits or Limits()
    temporary = os.path.join(mounts.work, ".tmp")
    if os.path.islink(temporary):
        os.unlink(temporary)
    shutil.rmtree(temporary, ignore_errors=True)
    os.mkdir(temporary)
    os.chown(temporary, UID, UID)

    etc = etc_folder(mounts.lab + ".etc")
    os.makedirs(os.path.join(etc, "ssl/certs"), exist_ok=True)
    for name in ("ld.so.cache", "ssl/openssl.cnf", "localtime"):
        open(os.path.join(etc, name), "a").close()

    # Copied, so that the checkout of this repository may sit in a folder the sandbox account cannot enter.
    shutil.copyfile(FORWARD, os.path.join(mounts.lab, "forward.py"))

    group = Cgroup(limits)
    reader, writer = os.pipe()
    os.write(writer, seccomp.program())
    os.close(writer)
    # The shell joins the limits while it is still root, then gives up the account for good.
    # Nothing is placed in this process between fork and exec, because the caller is threaded.
    joined = " && ".join("echo $$ > %s/cgroup.procs" % path for path in group.paths.values())
    outer = [
        "/bin/sh", "-c", joined + ' && exec "$@"', "sandbox",
        "/usr/bin/nice", "-n", "5",
        "/usr/bin/prlimit", "--core=0", "--nofile=%d" % _open_files(), "--fsize=%d" % limits.file_size,
        "/usr/bin/setpriv", "--reuid", str(UID), "--regid", str(UID), "--clear-groups",
        "--no-new-privs", "--inh-caps=-all", "--bounding-set=-all",
    ] + arguments(mounts, limits, network, etc, reader, cwd, variables, command)

    started = time.monotonic()
    killed = []
    process = None
    try:
        process = subprocess.Popen(outer, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                                   stderr=subprocess.STDOUT, env={}, cwd="/", pass_fds=(reader,),
                                   start_new_session=True)
        os.close(reader)
        reader = None
        copier = threading.Thread(target=_copy, args=(process.stdout, log), daemon=True)
        copier.start()
        last_size = last_busy = started
        used = 0.0
        while True:
            try:
                process.wait(timeout=1)
                break
            except subprocess.TimeoutExpired:
                now = time.monotonic()
                spent = group.processor_seconds()
                if spent - used > (now - last_busy) * IDLE_SHARE:
                    used, last_busy = spent, now
                if now - started > limits.seconds:
                    killed.append("time limit")
                elif limits.idle and now - last_busy > limits.idle:
                    killed.append("idle limit")
                elif shutil.disk_usage(mounts.work).free < limits.free_floor:
                    killed.append("disk floor")
                elif now - last_size > 15:
                    last_size = now
                    if folder_size(mounts.work) > limits.disk:
                        killed.append("disk limit")
                if killed:
                    group.kill()
                    process.wait(timeout=60)
                    break
        if group.out_of_memory():
            killed.append("memory limit")
        group.kill()
        copier.join(timeout=30)
        return Result(process.returncode, round(time.monotonic() - started, 2),
                      ", ".join(killed), log, group.peak())
    finally:
        if reader is not None:
            os.close(reader)
        group.kill()
        if process is not None:
            process.wait(timeout=60)
        group.close()


def _open_files():
    hard = resource.getrlimit(resource.RLIMIT_NOFILE)[1]
    return 65536 if hard == resource.RLIM_INFINITY else min(hard, 65536)


def _copy(stream, log):
    written = 0
    with stream, open(log, "ab") as sink:
        while block := stream.read1(65536):
            if written < LOG_LIMIT:
                sink.write(block[:LOG_LIMIT - written])
                sink.flush()
            written += len(block)


def folder_size(path):
    total = 0
    pending = [path]
    while pending:
        try:
            for entry in os.scandir(pending.pop()):
                info = entry.stat(follow_symlinks=False)
                total += info.st_blocks * 512
                if stat.S_ISDIR(info.st_mode):
                    pending.append(entry.path)
        except OSError:
            continue
    return total


def read_untrusted(root, relative, limit):
    """Reads a file a project may have written. A link anywhere on the way out of root is refused."""
    descriptor = os.open(root, os.O_RDONLY | os.O_DIRECTORY)
    try:
        parts = [p for p in relative.split("/") if p not in ("", ".")]
        if not parts or ".." in parts:
            raise ValueError("bad path")
        for part in parts[:-1]:
            following = os.open(part, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=descriptor)
            os.close(descriptor)
            descriptor = following
        handle = os.open(parts[-1], os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=descriptor)
        try:
            info = os.fstat(handle)
            if not stat.S_ISREG(info.st_mode):
                raise ValueError("not a regular file")
            if info.st_size > limit:
                raise ValueError("over the size limit")
            with os.fdopen(os.dup(handle), "rb") as source:
                return source.read(limit)
        finally:
            os.close(handle)
    finally:
        os.close(descriptor)
