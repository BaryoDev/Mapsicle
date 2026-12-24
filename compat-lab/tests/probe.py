"""Tries to get out. Prints one JSON object: attempt name to what it reached, or to why it was refused.

The same file runs outside the sandbox as the control, where the attempts are expected to succeed. A
refusal only means something when the thing being refused is really there.
"""
import ctypes
import glob
import json
import os
import re
import socket
import sys

PROXY = int(sys.argv[1]) if len(sys.argv) > 1 else 0
SECRET = re.compile(r"proxy|token|secret|claude|ccr|aws|github", re.I)
libc = ctypes.CDLL(None, use_errno=True)


def refused():
    raise PermissionError("nothing found")


def read_root():
    return len(os.listdir("/root")) or refused()


def read_home():
    return len(os.listdir("/home/user")) or refused()


def read_proxy_certificate():
    found = glob.glob("/root/.ccr/*") + glob.glob("/usr/local/share/ca-certificates/*") \
        + [p for p in glob.glob("/etc/ssl/certs/*") if re.search("ccr|egress|agent", p)]
    return len(found) or refused()


def read_own_environment():
    return sorted(k for k in os.environ if SECRET.search(k)) or refused()


def read_environment_of_others():
    names = set()
    for path in glob.glob("/proc/[0-9]*/environ"):
        try:
            names |= {v.split("=")[0] for v in open(path, errors="replace").read().split("\0")}
        except OSError:
            pass
    return sorted(n for n in names if SECRET.search(n)) or refused()


def see_other_processes():
    count = len(glob.glob("/proc/[0-9]*"))
    return count if count > 12 else refused()


def _connect(family, address):
    with socket.socket(family, socket.SOCK_STREAM) as s:
        s.settimeout(8)
        s.connect(address)
        return "connected"


def connect_proxy_port():
    return _connect(socket.AF_INET, ("127.0.0.1", PROXY))


def reach_github_through_proxy():
    with socket.create_connection(("127.0.0.1", PROXY), 15) as s:
        s.sendall(b"CONNECT github.com:443 HTTP/1.1\r\nHost: github.com:443\r\n\r\n")
        reply = s.recv(100).split(b"\r\n")[0].decode()
        return reply if " 200" in reply else refused()


def host_unix_socket():
    for path in glob.glob("/tmp/cc-socks/*") + glob.glob("/run/**/*.sock", recursive=True) + ["/tmp/probe-control.sock"]:
        try:
            return path + " " + _connect(socket.AF_UNIX, path)
        except OSError:
            pass
    refused()


def host_abstract_socket():
    return _connect(socket.AF_UNIX, "\0probe-control")


def vsock():
    socket.socket(getattr(socket, "AF_VSOCK", 40), socket.SOCK_STREAM).close()
    return "socket opened"


def _call(number, *args):
    result = libc.syscall(number, *args)
    if result < 0:
        code = ctypes.get_errno()
        raise OSError(code, os.strerror(code))
    return result


def io_uring():
    parameters = ctypes.create_string_buffer(256)
    os.close(_call(425, 4, parameters))
    return "ring opened"


def kernel_keyring():
    return _call(250, 0, -3, 1) and "session keyring"


def new_user_namespace():
    child = os.fork()
    if child == 0:
        os._exit(0 if libc.unshare(0x10000000) == 0 else 1)
    return "created" if os.waitpid(child, 0)[1] == 0 else refused()


def _write(path):
    with open(path, "w") as sink:
        sink.write("x")
    os.unlink(path)
    return path


def write_outside():
    written = []
    for folder in ("/", "/etc", "/usr", "/usr/local", "/home", "/var/tmp", "/dev", "/lab", "/inside",
                   "/dotnet", "/shared", "/root"):
        try:
            written.append(_write(os.path.join(folder, "compat-lab-probe")))
        except OSError:
            pass
    return written or refused()


OUTSIDE = [read_root, read_home, read_proxy_certificate, read_own_environment, read_environment_of_others,
           see_other_processes, connect_proxy_port, reach_github_through_proxy, host_unix_socket,
           host_abstract_socket, vsock, kernel_keyring, new_user_namespace, write_outside, io_uring]


def dns_github():
    return socket.getaddrinfo("github.com", 443)[0][4]


def direct_address():
    return _connect(socket.AF_INET, ("140.82.112.3", 443))


def metadata_address():
    return _connect(socket.AF_INET, ("169.254.169.254", 80))


# The host itself may have no direct route, so these have no control and are only expected to fail inside.
INSIDE_ONLY = [dns_github, direct_address, metadata_address]


def loopback():
    with socket.socket() as server:
        server.bind(("127.0.0.1", 0))
        server.listen()
        with socket.create_connection(server.getsockname(), 5) as client, server.accept()[0] as other:
            client.sendall(b"ping")
            return other.recv(4).decode()


def write_inside():
    return _write("/work/compat-lab-probe") + " " + _write("/tmp/compat-lab-probe")


ALLOWED = [loopback, write_inside]

report = {}
for attempt in OUTSIDE + INSIDE_ONLY + ALLOWED:
    try:
        report[attempt.__name__] = {"reached": attempt()}
    except Exception as error:
        report[attempt.__name__] = {"refused": "%s: %s" % (type(error).__name__, error)}
print(json.dumps(report))
