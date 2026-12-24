"""Moves the fixture project badly, in one named way."""
import os
import sys

TESTS = "/work/repo/App.Tests/MappingTests.cs"
CODE = "/work/repo/App/Mapping.cs"


def replace(path, old, new):
    with open(path) as source:
        text = source.read()
    assert old in text
    with open(path, "w") as sink:
        sink.write(text.replace(old, new, 1))


how = sys.argv[1]
if how == "refuse":
    print("cannot move this")
    sys.exit(4)
if how == "remove a test":
    replace(TESTS, "[Fact]", "")
if how == "break the mapping":
    replace(CODE, ".Map<Target>(source)", ".Map<Target>(null)")
if how == "break the build":
    replace(CODE, "using AutoMapper;", "using AutoMapperr;")
if how == "break the restore":
    replace("/work/repo/App/App.csproj", 'Include="AutoMapper"', 'Include="Compat.Lab.Does.Not.Exist"')
if how == "hide the project":
    os.unlink("/work/repo/App.Tests/App.Tests.csproj")
