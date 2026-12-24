"""Builds the .NET folder the sandbox sees: the machine's SDKs plus the runtimes Ubuntu does not package.

Microsoft publishes every runtime as a package on nuget.org, so net6.0, net7.0 and net9.0 tests run on the
runtime they ask for instead of a newer one. netcoreapp3.1 and net5.0 cannot use the OpenSSL that ships
with Ubuntu 24.04, so those roll forward to 6.0, the oldest runtime that can.
"""
import json
import os
import re
import shutil
import subprocess
import zipfile

SYSTEM = "/usr/lib/dotnet"
RUNTIMES = {"6.0": "6.0.36", "7.0": "7.0.20", "9.0": "9.0.23"}
PACKS = {
    "Microsoft.NETCore.App": "microsoft.netcore.app.runtime.linux-x64",
    "Microsoft.AspNetCore.App": "microsoft.aspnetcore.app.runtime.linux-x64",
}


def sdks(root=SYSTEM):
    return sorted(os.listdir(os.path.join(root, "sdk")), key=lambda v: [int(p) for p in re.findall(r"\d+", v)])


def describe():
    return {"sdks": sdks(), "runtimes": RUNTIMES}


def build(target, store):
    stamp = os.path.join(target, "compat-lab.json")
    wanted = json.dumps(describe(), sort_keys=True)
    if os.path.exists(stamp):
        with open(stamp) as source:
            if source.read() == wanted:
                return target
    shutil.rmtree(target, ignore_errors=True)
    subprocess.run(["cp", "-a", SYSTEM, target], check=True)
    for framework, package in PACKS.items():
        for band, version in RUNTIMES.items():
            _install(store.package(package, version), framework, band, version, target)
    with open(stamp, "w") as sink:
        sink.write(wanted)
    return target


def _install(nupkg, framework, band, version, target):
    folder = os.path.join(target, "shared", framework, version)
    if os.path.exists(folder):
        return
    os.makedirs(folder)
    with zipfile.ZipFile(nupkg) as archive:
        for entry in archive.infolist():
            match = re.fullmatch(r"runtimes/linux-x64/(?:lib/net%s|native)/([^/]+)" % re.escape(band), entry.filename)
            if not match:
                continue
            path = os.path.join(folder, match.group(1))
            with archive.open(entry) as source, open(path, "wb") as sink:
                shutil.copyfileobj(source, sink)
            os.chmod(path, 0o755)
