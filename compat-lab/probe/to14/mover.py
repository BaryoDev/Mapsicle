"""Puts the genuine AutoMapper 14.0.0 in a project, in place of any version from 9 to 13.

AutoMapper.Extensions.Microsoft.DependencyInjection became part of AutoMapper in 13, so a reference to it turns
into one to AutoMapper. Code that no longer compiles is not repaired: the project then has no second control.

Version 14 only runs on .NET 8. With "raise" as the third argument, every older target becomes net8.0 as well.

With "drop-in <version>" the drop-in goes in instead, for a project the migration command leaves alone. A package
that brings the genuine AutoMapper along keeps it, but the project's own code is compiled without it.
"""
import json
import os
import re
import sys

VERSION = "14.0.0"
FOLDED = "AutoMapper.Extensions.Microsoft.DependencyInjection"
ITEM = re.compile(r'<(PackageReference|PackageVersion|GlobalPackageReference)\b[^>]*?(?:/>|>.*?</\1\s*>)', re.S | re.I)
# The drop-in also contains these three.
WITHIN = ["AutoMapper.Collection", "AutoMapper.Extensions.ExpressionMapping", "AutoMapper.Extensions.EnumMapping"]


def reference(packages):
    return re.compile(r'\b(Include|Update)\s*=\s*"(%s)"' % "|".join(map(re.escape, packages)), re.I)


TARGETS = re.compile(r"(<TargetFrameworks?\b[^>]*>)([^<]*)(</TargetFrameworks?>)", re.I)
OLD_TARGET = re.compile(r"net(?:coreapp[23]\.\d|standard\d\.\d|[5-7]\.0)$", re.I)


def raise_targets(match):
    names = [("net8.0" if OLD_TARGET.match(n.strip()) else n.strip()) for n in match.group(2).split(";") if n.strip()]
    return match.group(1) + ";".join(dict.fromkeys(names)) + match.group(3)


HIDE = """  <Target Name="ProbeHidesAutoMapper" AfterTargets="ResolvePackageAssets">
    <ItemGroup><ResolvedCompileFileDefinitions Remove="@(ResolvedCompileFileDefinitions)" Condition="CONDITION" /></ItemGroup>
  </Target>
""".replace("CONDITION", " or ".join("'%%(Filename)' == '%s'" % name for name in ["AutoMapper", *WITHIN]))


def hide(data):
    end = data.rfind("</Project>")
    return data if end < 0 else data[:end] + HIDE + data[end:]


def newer(version):
    match = re.match(r"\D*(\d+)", version)
    return bool(match and int(match.group(1)) >= 15)


def rewrite(item, replaced, package, version):
    text = item.group(0)
    if not replaced.search(text):
        return text
    versions = re.findall(r'\bVersion(?:Override)?\s*=\s*"([^"]*)"|<Version>([^<]*)</Version>', text, re.I)
    if any(newer(a or b) for a, b in versions):
        return text
    text = replaced.sub(r'\1="%s"' % package, text)
    text = re.sub(r'(\bVersion(?:Override)?\s*=\s*")[^"]*"', r'\g<1>%s"' % version, text, flags=re.I)
    return re.sub(r"(<Version>)[^<]*(</Version>)", r"\g<1>%s\g<2>" % version, text, flags=re.I)


def main(root, report, raised=False, drop_in=None):
    package, version = ("Mapsicle.Compat", drop_in) if drop_in else ("AutoMapper", VERSION)
    replaced = reference(["AutoMapper", FOLDED, *(WITHIN if drop_in else [])])
    changed = []
    for folder, folders, files in os.walk(root):
        folders[:] = [f for f in folders if f not in (".git", "bin", "obj", "node_modules")]
        for name in files:
            if name.lower().endswith(("proj", ".props", ".targets")):
                path = os.path.join(folder, name)
                with open(path, "rb") as source:
                    data = source.read().decode("utf-8", "surrogateescape")
                rewritten = ITEM.sub(lambda item: rewrite(item, replaced, package, version), data)
                if raised:
                    rewritten = TARGETS.sub(raise_targets, rewritten)
                if drop_in and name.lower().endswith("proj"):
                    rewritten = hide(rewritten)
                if rewritten != data:
                    with open(path, "wb") as sink:
                        sink.write(rewritten.encode("utf-8", "surrogateescape"))
                    changed.append(os.path.relpath(path, root))
    with open(report, "w") as sink:
        json.dump({"changedFiles": changed, "findings": []}, sink)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2], sys.argv[3:] == ["raise"], sys.argv[4] if sys.argv[3:4] == ["drop-in"] else None)
