"""The system call filter for the sandbox, as raw classic BPF (x86-64 only).

A network namespace does not cover AF_VSOCK, so without this filter a project could open a socket to
the hypervisor that runs this machine. That was observed here, not assumed. Sockets are limited to the
four families a .NET test needs. io_uring is refused because it opens sockets without going through
the socket call.
"""
import struct

LD_W_ABS, JEQ, JGE, JSET, RET = 0x20, 0x15, 0x35, 0x45, 0x06
ALLOW, KILL = 0x7FFF0000, 0x80000000
EPERM, ENOSYS, EAFNOSUPPORT = 1, 38, 97
AUDIT_ARCH_X86_64 = 0xC000003E
X32_BIT = 0x40000000
CLONE_NEWUSER = 0x10000000

SOCKET, SOCKETPAIR, CLONE, CLONE3 = 41, 53, 56, 435
FAMILIES = (1, 2, 10, 16)  # unix, inet, inet6, netlink

REFUSED = (
    425, 426, 427,                      # io_uring
    248, 249, 250,                      # kernel keyrings
    321, 298, 323,                      # bpf, perf_event_open, userfaultfd
    101, 310, 311,                      # ptrace, process_vm_readv, process_vm_writev
    165, 166, 155, 161,                 # mount, umount2, pivot_root, chroot
    428, 429, 430, 431, 432, 433, 442,  # the newer mount calls
    272, 308,                           # unshare, setns
    175, 313, 176, 246, 320,            # kernel modules, kexec
    303, 304,                           # file handles
)


def _errno(code):
    return 0x00050000 | code


def program():
    out = []

    def op(code, k, jt=0, jf=0):
        out.append(struct.pack("=HBBI", code, jt, jf, k))

    op(LD_W_ABS, 4)
    op(JEQ, AUDIT_ARCH_X86_64, 1, 0)
    op(RET, KILL)
    op(LD_W_ABS, 0)
    op(JGE, X32_BIT, 0, 1)
    op(RET, _errno(ENOSYS))

    for number in REFUSED:
        op(JEQ, number, 0, 1)
        op(RET, _errno(EPERM))

    # glibc falls back to clone, whose flags this filter can read. clone3 hides them behind a pointer.
    op(JEQ, CLONE3, 0, 1)
    op(RET, _errno(ENOSYS))

    op(JEQ, CLONE, 0, 4)
    op(LD_W_ABS, 16)
    op(JSET, CLONE_NEWUSER, 0, 1)
    op(RET, _errno(EPERM))
    op(RET, ALLOW)

    op(JEQ, SOCKET, 1, 0)
    op(JEQ, SOCKETPAIR, 0, len(FAMILIES) + 2)
    op(LD_W_ABS, 16)
    for index, family in enumerate(FAMILIES):
        op(JEQ, family, len(FAMILIES) - index, 0)
    op(RET, _errno(EAFNOSUPPORT))
    op(RET, ALLOW)
    return b"".join(out)
