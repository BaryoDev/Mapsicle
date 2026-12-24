"""Unpacks a downloaded package into the shared read-only folder, in the layout NuGet itself writes.

Only this code writes there, never a project. Projects see it as a NuGet fallback folder, so a package
is downloaded and unpacked once for the whole run instead of once per project.
"""
import base64
import hashlib
import json
import os
import shutil
import struct
import tempfile
import zipfile
from urllib.parse import unquote

SIGNATURE = ".signature.p7s"
MAX_UNPACKED = 3 * 1024 ** 3


def content_hash(path):
    """SHA-512 of the package as it was before nuget.org signed it.

    Lock files record this value. Hashing the signed file instead makes every project with a
    packages.lock.json fail with NU1403.
    """
    with open(path, "rb") as source:
        data = source.read()
    end = data.rfind(b"PK\x05\x06")
    if end < 0:
        raise ValueError("no end of central directory")
    count, size, start = struct.unpack("<HII", data[end + 10:end + 20])
    records, position = [], start
    for _ in range(count):
        if data[position:position + 4] != b"PK\x01\x02":
            raise ValueError("bad central directory")
        name, extra, comment = struct.unpack("<HHH", data[position + 28:position + 34])
        length = 46 + name + extra + comment
        records.append((data[position + 46:position + 46 + name],
                        struct.unpack("<I", data[position + 42:position + 46])[0],
                        data[position:position + length]))
        position += length
    signature = next((r for r in records if r[0] == SIGNATURE.encode()), None)
    if signature is None:
        return base64.b64encode(hashlib.sha512(data).digest()).decode()

    offsets = sorted(r[1] for r in records) + [start]
    begin = signature[1]
    finish = offsets[offsets.index(begin) + 1]
    removed = finish - begin
    digest = hashlib.sha512()
    digest.update(data[:begin])
    digest.update(data[finish:start])
    for name, offset, raw in records:
        if name == SIGNATURE.encode():
            continue
        moved = offset - removed if offset > begin else offset
        digest.update(raw[:42] + struct.pack("<I", moved) + raw[46:])
    digest.update(data[start + size:end + 8])
    digest.update(struct.pack("<HHII", count - 1, count - 1, size - len(signature[2]), start - removed))
    digest.update(data[end + 20:])
    return base64.b64encode(digest.digest()).decode()


def read_nuspec(archive):
    for entry in archive.infolist():
        if "/" not in entry.filename and entry.filename.lower().endswith(".nuspec"):
            return entry
    raise ValueError("no nuspec")


def _wanted(name):
    lowered = name.lower()
    if lowered.endswith("/") or lowered in ("[content_types].xml", SIGNATURE):
        return False
    return not (lowered.startswith("_rels/") or lowered.startswith("package/services/"))


def unpack(nupkg, package_id, version, root):
    """Returns the bytes written, or 0 when the package was already there."""
    final = os.path.join(root, package_id, version)
    if os.path.exists(final):
        return 0
    staging = tempfile.mkdtemp(prefix=".staging-", dir=root)
    written = 0
    try:
        with zipfile.ZipFile(nupkg) as archive:
            entries = archive.infolist()
            if sum(e.file_size for e in entries) > MAX_UNPACKED:
                raise ValueError("package unpacks to more than the limit")
            names = {e.filename.lower() for e in entries}
            nuspec = read_nuspec(archive)
            for entry in entries:
                name = archive_name(entry.filename)
                if not _wanted(name) or _is_doc(name, names):
                    continue
                target = os.path.normpath(os.path.join(staging, name))
                if entry is nuspec:
                    target = os.path.join(staging, package_id + ".nuspec")
                if not target.startswith(staging + os.sep):
                    raise ValueError("path leaves the package: " + name)
                os.makedirs(os.path.dirname(target), exist_ok=True)
                with archive.open(entry) as source, open(target, "wb") as sink:
                    shutil.copyfileobj(source, sink, 1024 * 1024)
                os.chmod(target, 0o755)
                written += entry.file_size
        with open(nupkg, "rb") as source:
            whole = base64.b64encode(hashlib.file_digest(source, "sha512").digest()).decode()
        with open(os.path.join(staging, "%s.%s.nupkg.sha512" % (package_id, version)), "w") as f:
            f.write(whole)
        with open(os.path.join(staging, ".nupkg.metadata"), "w") as f:
            json.dump({"version": 2, "contentHash": content_hash(nupkg),
                       "source": "http://127.0.0.1:5555/v3/index.json"}, f)
        os.chmod(staging, 0o755)
        os.makedirs(os.path.dirname(final), exist_ok=True)
        try:
            os.rename(staging, final)
        except OSError:
            return 0
        return written
    finally:
        shutil.rmtree(staging, ignore_errors=True)


def archive_name(name):
    return unquote(name.replace("\\", "/"))


def _is_doc(name, names):
    # Same files NuGet leaves out under NUGET_XMLDOC_MODE=skip, which the sandbox also sets.
    lowered = name.lower()
    if not lowered.endswith(".xml") or not lowered.startswith(("lib/", "ref/")):
        return False
    return lowered[:-4] + ".dll" in names
