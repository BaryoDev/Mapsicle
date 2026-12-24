"""Runs inside the sandbox. Listens on loopback, relays to the mirror's unix socket, then runs the command.

The sandbox has its own network namespace, so this loopback is not the host's.
"""
import socket
import subprocess
import sys
import threading

SOCKET_PATH, PORT = "/mirror.sock", 5555


def pump(source, target):
    try:
        while True:
            data = source.recv(262144)
            if not data:
                break
            target.sendall(data)
    except OSError:
        pass
    finally:
        for end, how in ((target, socket.SHUT_WR), (source, socket.SHUT_RD)):
            try:
                end.shutdown(how)
            except OSError:
                pass


def serve(client):
    upstream = socket.socket(socket.AF_UNIX)
    try:
        upstream.connect(SOCKET_PATH)
        back = threading.Thread(target=pump, args=(upstream, client), daemon=True)
        back.start()
        pump(client, upstream)
        back.join()
    except OSError:
        pass
    finally:
        upstream.close()
        client.close()


def accept(listener):
    while True:
        client, _ = listener.accept()
        threading.Thread(target=serve, args=(client,), daemon=True).start()


listener = socket.socket()
listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
listener.bind(("127.0.0.1", PORT))
listener.listen(128)
threading.Thread(target=accept, args=(listener,), daemon=True).start()
sys.exit(subprocess.call(sys.argv[1:]))
