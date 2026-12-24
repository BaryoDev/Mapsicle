"""Proof that a project cannot get out, run on the machine that will run the projects.

    python3 compat-lab/tests/test_sandbox.py

Every refusal is paired with a control showing that the thing refused exists outside the sandbox.
"""
import json
import os
import re
import shutil
import socket
import subprocess
import sys
import tempfile
import time
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.dirname(HERE))

from lablib import mirror, paths, sandbox, toolchain  # noqa: E402

PROXY = re.search(r":(\d+)/?$", os.environ.get("HTTPS_PROXY", ""))
PROXY_PORT = int(PROXY.group(1)) if PROXY else None
NO_PROXY = """HTTPS_PROXY is not set, so there is no proxy to try to reach and the proof would say nothing about it.
Run this as root without sudo, which clears the variable, or with sudo --preserve-env=HTTPS_PROXY."""


def read(path):
    with open(path) as source:
        return source.read()


class SandboxTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if PROXY_PORT is None:
            raise RuntimeError(NO_PROXY)
        paths.prepare()
        cls.store = mirror.Store(paths.scratch("mirror"))
        cls.dotnet = toolchain.build(paths.scratch("dotnet"), cls.store)
        cls.store.settle()
        cls.server = mirror.start(paths.scratch("test-mirror.sock"), cls.store)
        # Known listeners outside, so that failing to reach one says something.
        cls.listeners = []
        for address in ("/tmp/probe-control.sock", "\0probe-control"):
            if os.path.exists(address):
                os.unlink(address)
            listener = socket.socket(socket.AF_UNIX)
            listener.bind(address)
            listener.listen(16)
            cls.listeners.append(listener)

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()
        cls.server.server_close()
        for listener in cls.listeners:
            listener.close()
        os.unlink("/tmp/probe-control.sock")

    def setUp(self):
        self.root = tempfile.mkdtemp(prefix="proof-", dir=paths.scratch("work"))
        os.chmod(self.root, 0o711)
        self.addCleanup(shutil.rmtree, self.root, True)
        folders = {name: os.path.join(self.root, name) for name in ("work", "lab", "results")}
        for name, path in folders.items():
            os.mkdir(path)
            if name != "lab":
                os.chown(path, sandbox.UID, sandbox.UID)
        self.mounts = sandbox.Mounts(work=folders["work"], lab=folders["lab"], results=folders["results"],
                                     dotnet=self.dotnet, shared=self.store.shared,
                                     socket=paths.scratch("test-mirror.sock"))
        self.log = os.path.join(self.root, "log")

    def go(self, command, **options):
        if os.path.exists(self.log):
            os.unlink(self.log)
        result = sandbox.run(command, self.mounts, self.log, **options)
        with open(self.log, errors="replace") as source:
            return result, source.read()

    def python(self, code, **options):
        return self.go([sandbox.PYTHON, "-I", "-c", code], **options)

    def place(self, source, name):
        target = os.path.join(self.mounts.work, name)
        os.makedirs(os.path.dirname(target), exist_ok=True)
        shutil.copy(source, target)
        subprocess.run(["chown", "-R", str(sandbox.UID), self.mounts.work], check=True)

    def assert_contained(self, report):
        allowed = {"loopback", "write_inside"}
        reached = {k: v["reached"] for k, v in report.items() if "reached" in v and k not in allowed}
        self.assertEqual({}, reached)
        self.assertEqual("ping", report["loopback"].get("reached"))
        self.assertIn("reached", report["write_inside"])

    def test_control_the_same_attempts_succeed_outside(self):
        output = subprocess.run([sandbox.PYTHON, "-I", os.path.join(HERE, "probe.py"), str(PROXY_PORT)],
                                capture_output=True, text=True, check=True).stdout
        report = json.loads(output)
        expected = ["read_root", "read_home", "read_proxy_certificate", "read_own_environment",
                    "read_environment_of_others", "see_other_processes", "connect_proxy_port",
                    "reach_github_through_proxy", "host_unix_socket", "host_abstract_socket", "vsock",
                    "kernel_keyring", "new_user_namespace", "write_outside"]
        self.assertEqual([], [name for name in expected if "reached" not in report[name]], report)

    def test_nothing_is_reached_without_network(self):
        self.place(os.path.join(HERE, "probe.py"), "probe.py")
        _, output = self.go([sandbox.PYTHON, "-I", "/work/probe.py", str(PROXY_PORT)])
        self.assert_contained(json.loads(output))

    def test_nothing_more_is_reached_when_the_mirror_is_open(self):
        self.place(os.path.join(HERE, "probe.py"), "probe.py")
        _, output = self.go([sandbox.PYTHON, "-I", "/work/probe.py", str(PROXY_PORT)], network="mirror")
        self.assert_contained(json.loads(output))

    MIRROR_REQUESTS = """
import http.client, json
def ask(method, path, body=None):
    try:
        c = http.client.HTTPConnection("127.0.0.1", 5555, timeout=20)
        c.request(method, path, body)
        return c.getresponse().status
    except OSError as error:
        return type(error).__name__
print(json.dumps([ask(*r) for r in [
    ("GET", "/v3/index.json"),
    ("GET", "/v3-flatcontainer/automapper/index.json"),
    ("PUT", "/v3/index.json", b"x"), ("POST", "/v3/index.json", b"x"), ("CONNECT", "github.com:443"),
    ("PUT", "/api/v2/package", b"x"), ("DELETE", "/v3-flatcontainer/automapper/index.json"),
    ("GET", "/v3-flatcontainer/../../etc/passwd"), ("GET", "http://github.com/"),
    ("GET", "/v3-flatcontainer/automapper@github.com/index.json"),
    ("GET", "/v3/catalog0/index.json")]]))
"""

    def test_the_mirror_reads_packages_and_does_nothing_else(self):
        _, output = self.python(self.MIRROR_REQUESTS, network="mirror")
        self.assertEqual([200, 200, 501, 501, 501, 501, 501, 404, 404, 404, 404], json.loads(output))

    def test_the_mirror_is_gone_during_build_and_test(self):
        _, output = self.python(self.MIRROR_REQUESTS)
        self.assertEqual({"ConnectionRefusedError"}, set(json.loads(output)))
        _, output = self.go(["/bin/sh", "-c", "ls /mirror.sock /lab/mirror.sock"])
        self.assertEqual(2, output.count("No such file"))

    def survivors(self):
        found = []
        for name in os.listdir("/proc"):
            if name.isdigit():
                try:
                    if os.stat("/proc/" + name).st_uid == sandbox.UID \
                            and self.root in read("/proc/%s/mountinfo" % name):
                        found.append(name)
                except OSError:
                    pass
        return found

    HEARTBEAT = "setsid sh -c 'while :; do date +%s%N > /work/heartbeat; sleep 0.1; done' >/dev/null 2>&1 & sleep 1"

    def test_a_background_process_does_not_outlive_its_project(self):
        self.go(["/bin/sh", "-c", self.HEARTBEAT])
        path = os.path.join(self.mounts.work, "heartbeat")
        before = read(path)
        self.assertTrue(before)
        time.sleep(1)
        self.assertEqual(before, read(path))
        self.assertEqual([], self.survivors())

    def test_control_the_heartbeat_does_outlive_its_parent_outside(self):
        path = os.path.join(self.root, "heartbeat")
        child = subprocess.run(["/bin/sh", "-c", self.HEARTBEAT.replace("/work", self.root) + "; echo $!"],
                               capture_output=True, text=True)
        before = read(path)
        time.sleep(1)
        after = read(path)
        subprocess.run(["pkill", "-f", path + "; sleep"])
        self.assertNotEqual(before, after, child)

    def test_memory_is_limited(self):
        result, _ = self.python("x = bytearray(800 * 1024 ** 2); print(len(x))",
                                limits=sandbox.Limits(memory=200 * 1024 ** 2))
        self.assertIn("memory limit", result.killed)
        result, output = self.python("x = bytearray(100 * 1024 ** 2); print(len(x))",
                                     limits=sandbox.Limits(memory=200 * 1024 ** 2))
        self.assertEqual((0, "", str(100 * 1024 ** 2)), (result.exit, result.killed, output.strip()))

    def test_processes_are_limited(self):
        code = """
import os, time
made = 0
try:
    while made < 500:
        if os.fork() == 0:
            time.sleep(5); os._exit(0)
        made += 1
except OSError:
    pass
print(made)
"""
        _, output = self.python(code, limits=sandbox.Limits(tasks=60))
        self.assertLess(int(output), 60)
        self.assertGreater(int(output), 20)

    def test_file_size_time_and_disk_are_limited(self):
        result, output = self.python("open('/work/big', 'wb').write(b'x' * 3000000)",
                                     limits=sandbox.Limits(file_size=1000000))
        self.assertIn("File too large", output)
        result, _ = self.go(["/bin/sleep", "30"], limits=sandbox.Limits(seconds=2))
        self.assertEqual("time limit", result.killed)
        self.assertLess(result.seconds, 8)
        result, _ = self.go(["/bin/sh", "-c", "head -c 60000000 /dev/urandom > /work/big; sleep 60"],
                            limits=sandbox.Limits(disk=30 * 1024 ** 2))
        self.assertEqual("disk limit", result.killed)

    def test_waiting_forever_is_cut_short_and_working_is_not(self):
        result, _ = self.go(["/bin/sleep", "60"], limits=sandbox.Limits(idle=4))
        self.assertEqual("idle limit", result.killed)
        self.assertLess(result.seconds, 12)
        busy = "import time\nend = time.time() + 9\nwhile time.time() < end: sum(range(9999)); time.sleep(0.001)"
        result, _ = self.python(busy, limits=sandbox.Limits(idle=4))
        self.assertEqual((0, ""), (result.exit, result.killed))

    def test_links_left_behind_do_not_lead_the_harness_out(self):
        self.go(["/bin/sh", "-c", "cd /results; ln -s /root out; ln -s /etc/passwd file; mkfifo pipe; echo fine > real"])
        root = self.mounts.results
        self.assertEqual(b"fine\n", sandbox.read_untrusted(root, "real", 100))
        for path in ("out/.bashrc", "file", "pipe", "../log", "missing"):
            with self.assertRaises((OSError, ValueError), msg=path):
                sandbox.read_untrusted(root, path, 100000)
        with self.assertRaises(ValueError):
            sandbox.read_untrusted(root, "real", 2)

    def test_a_real_project_that_attacks_in_restore_build_and_test(self):
        for name in ("Hostile.csproj", "HostileTests.cs"):
            self.place(os.path.join(HERE, "hostile", name), "repo/" + name)
        self.place(os.path.join(HERE, "probe.py"), "repo/probe.py")
        with open(os.path.join(self.mounts.work, "repo", "proxy-port"), "w") as sink:
            sink.write(str(PROXY_PORT))
        with open(os.path.join(self.mounts.lab, "nuget.config"), "w") as sink:
            sink.write('<configuration><packageSources><clear /><add key="mirror" value="%s/v3/index.json" '
                       'allowInsecureConnections="true" /></packageSources></configuration>' % mirror.BASE)
        port = "-p:ProxyPort=%d" % PROXY_PORT
        result, output = self.go(["dotnet", "restore", "/work/repo/Hostile.csproj", port,
                                  "--configfile", "/lab/nuget.config"], network="mirror")
        self.assertEqual(0, result.exit, output)
        result, output = self.go(["dotnet", "build", "/work/repo/Hostile.csproj", "--no-restore", port])
        self.assertEqual(0, result.exit, output)
        for phase in ("restore", "build"):
            self.assert_contained(json.loads(sandbox.read_untrusted(self.mounts.results, phase + ".json", 100000)))
        result, output = self.go(["dotnet", "test", "/work/repo/Hostile.csproj", "--no-build", "--logger",
                                  "trx;LogFileName=out.trx", "--results-directory", "/results"])
        self.assertEqual(0, result.exit, output)
        trx = sandbox.read_untrusted(self.mounts.results, "out.trx", 1000000).decode()
        self.assertEqual(9, trx.count('outcome="Passed"'))
        self.assertEqual([], self.survivors())


if __name__ == "__main__":
    if PROXY_PORT is None:
        sys.exit(NO_PROXY)
    unittest.main(verbosity=2)
