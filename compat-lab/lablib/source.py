"""Fetches a project's files. Git runs outside the sandbox, so it is told to run nothing else.

After a project has been in the sandbox its .git folder is hostile too: a config file there can name
programs for git to start. Nothing outside the sandbox runs git on a folder a project has written to.
"""
import os
import re
import subprocess

from . import sandbox

REPO = re.compile(r"[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9._-]{1,100}")
SHA = re.compile(r"[0-9a-f]{40}")
MODULE_URL = re.compile(r"https://github\.com/([A-Za-z0-9-]+)/[A-Za-z0-9._-]+?(?:\.git)?/?")

CACHE_LIMIT = 60 * 1024 ** 2

SAFE = [
    "-c", "core.hooksPath=/dev/null", "-c", "core.fsmonitor=false", "-c", "core.symlinks=false",
    "-c", "protocol.allow=never", "-c", "protocol.https.allow=always",
    "-c", "advice.detachedHead=false", "-c", "gc.auto=0", "-c", "maintenance.auto=false",
    "-c", "submodule.recurse=false", "-c", "filter.lfs.required=false",
    "-c", "filter.lfs.smudge=cat", "-c", "filter.lfs.process=",
]


class SourceError(Exception):
    pass


def valid(record):
    return bool(REPO.fullmatch(record["repo"]) and SHA.fullmatch(record["sha"]) and ".." not in record["repo"])


def _git(folder, *args, seconds=600, nothing_found=0):
    environment = {**os.environ, "GIT_TERMINAL_PROMPT": "0", "GIT_LFS_SKIP_SMUDGE": "1", "GIT_ASKPASS": "/bin/true"}
    try:
        done = subprocess.run(["git", *SAFE, *args], cwd=folder, env=environment, stdin=subprocess.DEVNULL,
                              capture_output=True, text=True, errors="replace", timeout=seconds)
    except subprocess.TimeoutExpired:
        raise SourceError("git %s took over %d seconds" % (args[0], seconds))
    if done.returncode not in (0, nothing_found):
        raise SourceError("git %s: %s" % (args[0], (done.stderr.strip().splitlines() or ["failed"])[-1]))
    return done.stdout


def _saved(record, cache):
    return os.path.join(cache, "%s-%s.tar" % (record["repo"].replace("/", "__"), record["sha"][:12]))


def forget(record, cache):
    try:
        os.unlink(_saved(record, cache))
    except FileNotFoundError:
        pass


def fetch(record, target, cache):
    """Fills target with the project as committed, from the cache when it was fetched before."""
    os.makedirs(target)
    saved = _saved(record, cache)
    if not os.path.exists(saved):
        _git(target, "init", "-q")
        _git(target, "remote", "add", "origin", "https://github.com/%s.git" % record["repo"])
        for attempt in range(3):
            try:
                _git(target, "fetch", "-q", "--depth", "1", "--no-tags", "origin", record["sha"])
                break
            except SourceError:
                if attempt == 2:
                    raise
        _git(target, "checkout", "-q", "--detach", "FETCH_HEAD")
        _submodules(target, record)
        # Saved before anything in the project has run, so a later fetch from here is as clean as git's.
        if sandbox.folder_size(target) < CACHE_LIMIT:
            subprocess.run(["tar", "-cf", saved + ".part", "-C", target, "."], check=True)
            os.rename(saved + ".part", saved)
    else:
        subprocess.run(["tar", "-xf", saved, "-C", target, "--no-same-owner"], check=True)
    give_away(target)


def _submodules(target, record):
    listing = os.path.join(target, ".gitmodules")
    if not os.path.isfile(listing):
        return
    # git config exits with 1 for a listing without a url, and an empty .gitmodules counted as a failed clone.
    urls = _git(target, "config", "-f", ".gitmodules", "--get-regexp", r"\.url$", nothing_found=1).splitlines()
    if not urls:
        return
    for line in urls:
        match = MODULE_URL.fullmatch(line.split(" ", 1)[-1])
        if not match or _ours(match.group(1)):
            return
    try:
        _git(target, "submodule", "update", "-q", "--init", "--depth", "1")
    except SourceError:
        pass


def _ours(owner):
    """Git reads through a proxy that signs in as this machine's owner, whose repositories are not for projects."""
    here = subprocess.run(["git", "-C", os.path.dirname(os.path.abspath(__file__)), "remote", "get-url", "origin"],
                          capture_output=True, text=True).stdout.strip()
    match = re.search(r"([^/:]+)/[^/]+$", here)
    return match is None or match.group(1).lower() == owner.lower()


def give_away(folder):
    subprocess.run(["chown", "-R", "-h", "%d:%d" % (sandbox.UID, sandbox.UID), folder], check=True)
