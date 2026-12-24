"""A mover that changes nothing: it writes every AutoMapper reference back with the version it had.

Every project whose tests passed twice must still pass after it. When one does not, the lab is at fault.
"""
import json
import os
import re
import sys

root, report = sys.argv[1], sys.argv[2]
reference = re.compile(r'(<Package(?:Reference|Version)[^>]*(?:Include|Update)="AutoMapper[^"]*"[^>]*Version=")([^"]+)(")')
changed, findings = [], []
for folder, folders, files in os.walk(root):
    folders[:] = [f for f in folders if f not in (".git", "bin", "obj")]
    for name in files:
        if name.endswith(("proj", ".props", ".targets")):
            path = os.path.join(folder, name)
            data = open(path, "rb").read().decode("utf-8", "surrogateescape")
            rewritten, count = reference.subn(r"\g<1>\g<2>\g<3>", data)
            if count:
                with open(path, "wb") as sink:
                    sink.write(rewritten.encode("utf-8", "surrogateescape"))
                changed.append(os.path.relpath(path, root))
                findings.append({"kind": "Moved", "where": changed[-1], "what": "same version"})
json.dump({"changedFiles": changed, "findings": findings}, open(report, "w"))
