"""Restore, build and test of one project, inside the sandbox, with settings that never differ before and after."""
import json
import os
import re
import uuid
from xml.sax.saxutils import escape, quoteattr

from . import mirror, sandbox, toolchain, verdict
from .sandbox import GB, Limits

REPO = "/work/repo"
PROJECT_FILE = re.compile(r".*\.(cs|fs|vb)proj$", re.I)
TARGET = re.compile(r"(?:net|netcoreapp)(\d+)\.(\d+)(-windows[\d.]*)?")
NEWEST_RUNTIME = 10
DROP_IN = "mapsicle.compat"

RESTORE = Limits(seconds=900, disk=12 * GB)
BUILD = Limits(seconds=900, disk=12 * GB)
TEST = Limits(seconds=600, disk=12 * GB, idle=150)

# Passed on every restore, build and test, before and after the move alike. None of them changes what the
# code does. They stop a newer SDK, an advisory list or a missing tool from failing a project that is fine.
SETTINGS = {
    "TreatWarningsAsErrors": "false",
    "MSBuildTreatWarningsAsErrors": "false",
    "CodeAnalysisTreatWarningsAsErrors": "false",
    "NuGetAudit": "false",
    "RestoreLockedMode": "false",
    "RestoreAdditionalProjectSources": "",
    "EnableWindowsTargeting": "true",
    "DisableGitVersionTask": "true",
    # Runs MSTest and xunit through the classic runner, which is the one that writes a result file.
    "TestingPlatformDotnetTestSupport": "false",
    "ShouldRunNpmInstall": "false",
    "ShouldRunBuildScript": "false",
}


class Unusable(Exception):
    def __init__(self, phase, reason, error=""):
        super().__init__(reason)
        self.phase, self.reason, self.error = phase, reason, error


class Project:
    def __init__(self, root, shared):
        """root is an empty folder on the host for this project alone."""
        self.root = root
        self.host = {name: os.path.join(root, name) for name in ("work", "lab", "results", "logs")}
        for name, path in self.host.items():
            os.makedirs(path, exist_ok=True)
            if name in ("work", "results"):
                os.chown(path, sandbox.UID, sandbox.UID)
        os.chmod(root, 0o711)
        self.repo = os.path.join(self.host["work"], "repo")
        self.mounts = sandbox.Mounts(work=self.host["work"], lab=self.host["lab"], results=self.host["results"],
                                     dotnet=shared.dotnet, shared=shared.store.shared, socket=shared.socket)
        self.shared = shared
        self.seconds = {}
        self.steps = 0
        self.settings = dict(SETTINGS)

    # Reading the project's files as data

    def read(self, relative, limit=5_000_000):
        return sandbox.read_untrusted(self.repo, relative, limit).decode("utf-8-sig", errors="replace")

    def find(self, wanted):
        """Paths inside the repository whose file name satisfies wanted. Links are not followed."""
        found = []
        for folder, folders, files in os.walk(self.repo):
            folders[:] = sorted(f for f in folders if f not in (".git", "node_modules"))
            for name in sorted(files):
                path = os.path.join(folder, name)
                if wanted(name) and not os.path.islink(path):
                    found.append(os.path.relpath(path, self.repo))
        return found

    def test_projects(self, listed):
        """The projects the draw recorded, and any other that names the test SDK itself."""
        files = self.find(PROJECT_FILE.match)
        found = [p for p in listed if p in files]
        for path in files:
            if path not in found:
                try:
                    if re.search(r"Microsoft\.NET\.Test\.Sdk", self.read(path)):
                        found.append(path)
                except (OSError, ValueError):
                    pass
        return found

    def closure(self, starts):
        """Follows project references as text. Good enough to pick an SDK, and used for nothing else."""
        seen, pending = {}, list(starts)
        while pending:
            path = pending.pop()
            if path in seen:
                continue
            try:
                text = self.read(path)
            except (OSError, ValueError):
                continue
            seen[path] = text
            for include in re.findall(r"<ProjectReference[^>]*Include\s*=\s*\"([^\"]+)\"", text):
                pending.append(os.path.normpath(os.path.join(os.path.dirname(path), include.replace("\\", "/"))))
        return seen

    def choose_sdks(self, tests):
        """The SDK to try first, then the other one. 8 is closest to what older projects were written with."""
        texts = list(self.closure(tests).values())
        for path in self.find(lambda n: n.lower() in ("directory.build.props", "directory.build.targets")):
            texts.append(self.read(path))
        newest = max((int(m) for t in texts for m in re.findall(r"\bnet(\d+)\.\d", t) if int(m) < 40), default=0)
        for path in self.find(lambda n: n.lower() == "global.json"):
            match = re.search(r'"version"\s*:\s*"(\d+)\.', self.read(path))
            newest = max(newest, int(match.group(1)) if match else 0)
        eight, ten = toolchain.sdks()[0], toolchain.sdks()[-1]
        return [ten] if newest > 8 else [eight, ten]

    # Files the sandbox shows instead of the project's own

    def prepare(self, tests, sdk):
        """Overrides are mounted over the project's files, which stay as they were committed."""
        lab, overrides = self.host["lab"], []
        pins = self.find(lambda n: n.lower() == "global.json")
        for index, path in enumerate(pins):
            self._write("global-%d.json" % index, self._global_json(self.read(path), sdk))
            overrides.append((os.path.join(lab, "global-%d.json" % index), "%s/%s" % (REPO, path)))
        self._write("global.json", self._global_json("{}", sdk))
        overrides.append((os.path.join(lab, "global.json"), "/work/global.json"))

        configs = self.find(lambda n: n.lower() == "nuget.config")
        sources = [("mirror", mirror.BASE + "/v3/index.json")]
        for path in configs:
            for value in re.findall(r"<add\s[^>]*value\s*=\s*\"([^\"]+)\"", self.read(path)):
                folder = os.path.normpath(os.path.join(os.path.dirname(path), value.replace("\\", "/")))
                if not re.match(r"[a-z]+:|/|\.\.", folder, re.I) and os.path.isdir(os.path.join(self.repo, folder)):
                    sources.append(("local%d" % len(sources), "%s/%s" % (REPO, folder)))
        self._write("nuget.config", "<configuration><packageSources><clear />%s</packageSources>"
                    "<packageSourceMapping><clear /></packageSourceMapping></configuration>\n"
                    % "".join('<add key="%s" value=%s allowInsecureConnections="true" />' % (k, quoteattr(v))
                              for k, v in sources))
        for path in configs:
            overrides.append((os.path.join(lab, "nuget.config"), "%s/%s" % (REPO, path)))
        overrides.append((os.path.join(lab, "nuget.config"), "/home/lab/.nuget/NuGet/NuGet.Config"))
        self.mounts.extra = overrides
        self.sdk = sdk
        self.settings["SolutionDir"] = self._solution_folder(tests)
        self._solution(tests)

    def _write(self, name, text):
        with open(os.path.join(self.host["lab"], name), "w") as sink:
            sink.write(text)

    @staticmethod
    def _global_json(text, sdk):
        """Keeps the versions of build SDKs the project pins. Replaces the .NET SDK pin."""
        text = re.sub(r"^\s*//.*$|/\*.*?\*/", "", text, flags=re.M | re.S)
        try:
            pins = json.loads(text).get("msbuild-sdks")
        except (ValueError, AttributeError):
            pins = None
        content = {"sdk": {"version": sdk, "rollForward": "disable"}}
        if isinstance(pins, dict):
            content["msbuild-sdks"] = pins
        return json.dumps(content)

    def _solution_folder(self, tests):
        """Builds inside a solution know its folder, and some projects rely on it."""
        solutions = self.find(lambda n: n.lower().endswith((".sln", ".slnx")))
        folder = os.path.dirname(tests[0])
        while True:
            if any(os.path.dirname(s) == folder for s in solutions):
                return "%s/%s/" % (REPO, folder) if folder else REPO + "/"
            if not folder:
                break
            folder = os.path.dirname(folder)
        first = os.path.dirname(min(solutions, key=lambda s: s.count("/"))) if solutions else ""
        return "%s/%s/" % (REPO, first) if first else REPO + "/"

    def _solution(self, tests):
        lines = ["Microsoft Visual Studio Solution File, Format Version 12.00"]
        settings = []
        for index, path in enumerate(tests):
            identity = "{%s}" % str(uuid.uuid5(uuid.NAMESPACE_URL, path)).upper()
            lines += ['Project("{9A19103F-16F7-4668-BE54-9A1E7A4F7556}") = "p%d", "%s/%s", "%s"'
                      % (index, REPO, path, identity), "EndProject"]
            settings += ["%s.Debug|Any CPU.%s = Debug|Any CPU" % (identity, part) for part in ("ActiveCfg", "Build.0")]
        lines += ["Global", "GlobalSection(SolutionConfigurationPlatforms) = preSolution",
                  "Debug|Any CPU = Debug|Any CPU", "EndGlobalSection",
                  "GlobalSection(ProjectConfigurationPlatforms) = postSolution", *settings, "EndGlobalSection", "EndGlobal"]
        self._write("lab.sln", "\r\n".join(lines) + "\r\n")

    # Steps

    def _step(self, name, command, limits, network="none", tag=None):
        self.steps += 1
        log = os.path.join(self.host["logs"], "%02d-%s.log" % (self.steps, tag or name))
        result = sandbox.run(command, self.mounts, log, network=network, limits=limits, cwd=REPO)
        self.seconds[name] = round(self.seconds.get(name, 0) + result.seconds, 1)
        with open(log, errors="replace") as source:
            return result, source.read()

    def _properties(self):
        return ["-p:%s=%s" % pair for pair in self.settings.items()]

    def restore(self, tests):
        """Returns the test projects that restored, each with the framework to run and AutoMapper's version."""
        # A restore that fails early leaves the last answer in place, which would then be read as its own.
        for path in self.find(lambda n: n == "project.assets.json"):
            os.unlink(os.path.join(self.repo, path))
        result, output = self._step("restore", ["dotnet", "restore", "/lab/lab.sln", "--configfile", "/lab/nuget.config",
                                                "-v:m", "-m:2", *self._properties()], RESTORE, network="mirror")
        assets = self._assets()
        ready, reason = [], None
        for path in tests:
            found = assets.get(path)
            if found is None or found["errors"]:
                continue
            framework = self._framework(found["frameworks"])
            if framework is None:
                reason = Unusable("restore", "restore: no test framework that runs on Linux", ", ".join(found["frameworks"]))
                continue
            ready.append({"project": path, "framework": framework, "several": len(found["frameworks"]) > 1,
                          "autoMapper": found["autoMapper"], "dropIn": found["dropIn"]})
        if not ready:
            if reason and not result.killed:
                raise reason
            raise Unusable("restore", *verdict.classify("restore", output, result.killed))
        return ready

    def _assets(self):
        """What restore resolved, by project path. Only files written by a restore in this folder exist here."""
        found = {}
        for path in self.find(lambda n: n == "project.assets.json"):
            try:
                data = json.loads(self.read(path, 80_000_000))
                project = data["project"]["restore"]
                relative = os.path.relpath(project["projectPath"], REPO)
                libraries = data.get("libraries", {})
                found[relative] = {
                    "frameworks": project.get("originalTargetFrameworks") or list(project.get("frameworks", {})),
                    "errors": [e.get("message", "") for e in data.get("logs", []) if e.get("level") == "Error"],
                    "autoMapper": self._version(libraries, "automapper"),
                    "dropIn": self._version(libraries, DROP_IN),
                    "libraries": list(libraries),
                }
            except (OSError, ValueError, KeyError, TypeError, AttributeError):
                continue
        self.libraries = sorted({library.lower() for a in found.values() for library in a["libraries"]})
        return found

    @staticmethod
    def _version(libraries, package):
        return next((k.split("/")[1] for k in libraries if k.lower().split("/")[0] == package), None)

    @staticmethod
    def _framework(names):
        best = None
        for name in names:
            match = TARGET.fullmatch(name.lower())
            if match and int(match.group(1)) <= NEWEST_RUNTIME and (int(match.group(1)) >= 3):
                rank = (int(match.group(1)), int(match.group(2)), not match.group(3))
                if best is None or rank > best[0]:
                    best = (rank, name)
        return best[1] if best else None

    def build(self, ready, configuration):
        """Builds every test project in one go. Returns those that built, and the log."""
        self.configuration = configuration
        items = "".join(
            "<Test Include=%s>%s</Test>" % (
                quoteattr("%s/%s" % (REPO, t["project"])),
                "<AdditionalProperties>TargetFramework=%s</AdditionalProperties>" % escape(t["framework"]) if t["several"] else "")
            for t in ready)
        # The second target asks again, one at a time. MSBuild answers from memory, which gives a result per project.
        self._write("build.proj", """<Project DefaultTargets="Build">
  <ItemGroup>%s</ItemGroup>
  <Target Name="All"><MSBuild Projects="@(Test)" Targets="Build" BuildInParallel="true" ContinueOnError="ErrorAndContinue" /></Target>
  <Target Name="Build" DependsOnTargets="All" Outputs="%%(Test.Identity)">
    <MSBuild Projects="@(Test)" Targets="Build" ContinueOnError="ErrorAndContinue"><Output TaskParameter="TargetOutputs" ItemName="Built" /></MSBuild>
    <WriteLinesToFile File="/results/built.txt" Lines="@(Test)" Condition="'$(MSBuildLastTaskResult)' == 'true'" />
  </Target>
</Project>
""" % items)
        built = os.path.join(self.host["results"], "built.txt")
        if os.path.lexists(built):
            os.unlink(built)
        result, output = self._step("build", ["dotnet", "build", "/lab/build.proj", "--no-restore", "-c", configuration,
                                              "-v:m", "-m:2", "-nodeReuse:false", *self._properties()], BUILD)
        try:
            names = sandbox.read_untrusted(self.host["results"], "built.txt", 1_000_000).decode().split("\n")
        except (OSError, ValueError):
            names = []
        done = [t for t in ready if "%s/%s" % (REPO, t["project"]) in names]
        return done, output, result.killed

    def test(self, built, label):
        """Runs every built test project once. A project without a result file has not passed anything."""
        tests, runs = verdict.Tests(), {}
        for index, item in enumerate(built):
            folder = "%s-%d" % (label, index)
            os.mkdir(os.path.join(self.host["results"], folder))
            os.chown(os.path.join(self.host["results"], folder), sandbox.UID, sandbox.UID)
            command = ["dotnet", "test", "%s/%s" % (REPO, item["project"]), "--no-build", "--no-restore",
                       "-c", self.configuration, "--logger", "trx;LogFileName=results.trx",
                       "--results-directory", "/results/" + folder, *self._properties()]
            if item["several"]:
                command += ["-f", item["framework"]]
            result, output = self._step("test-" + label, command, TEST, tag="test-%s-%d" % (label, index))
            summary = "no result file"
            try:
                summary = tests.add_file(item["project"], sandbox.read_untrusted(
                    self.host["results"], folder + "/results.trx", 300_000_000))
            except FileNotFoundError:
                pass
            except Exception as error:
                summary = "unreadable result file: %s" % type(error).__name__
            runs[item["project"]] = {
                "exit": result.exit, "killed": result.killed, "summary": summary,
                "passed": tests.count(verdict.PASSED, item["project"]),
                "failed": tests.count(verdict.FAILED, item["project"]),
                "skipped": tests.count(verdict.SKIPPED, item["project"]),
                "line": self._interesting(output),
            }
        return tests, runs

    @staticmethod
    def _interesting(output):
        if "'Microsoft.WindowsDesktop.App'" in output:
            return "needs the Windows desktop runtime"
        for pattern in (r"The active test run was aborted.*", r"Testhost process.*", r"No test is available.*",
                        r"You must install or update \.NET.*", r"Catastrophic.*"):
            match = re.search(pattern, output, re.I)
            if match:
                return verdict.shorten(match.group(0))
        match = re.search(r"Error Message:\s*(.*)", output)
        return verdict.shorten(match.group(1)) if match else ""
