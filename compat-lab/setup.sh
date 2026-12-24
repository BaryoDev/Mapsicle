#!/usr/bin/env bash
# Prepares a fresh Ubuntu 24.04 container for the lab. Run as root. Safe to run again.
set -euo pipefail

[ "$(id -u)" = 0 ] || { echo "run as root: the sandbox gives up root itself" >&2; exit 1; }
[ "$(uname -m)" = x86_64 ] || { echo "the system call filter is written for x86-64" >&2; exit 1; }

missing=()
for package in bubblewrap dotnet-sdk-8.0 dotnet-sdk-10.0 git python3.12 util-linux ca-certificates \
    libicu74 libfontconfig1; do
    dpkg-query -W -f='${Status}' "$package" 2>/dev/null | grep -q "install ok installed" || missing+=("$package")
done
if [ "${#missing[@]}" -gt 0 ]; then
    apt-get update -qq
    DEBIAN_FRONTEND=noninteractive apt-get install -y -qq "${missing[@]}"
fi

# Every ASP.NET Core test host watches its settings files. The default of 128 watchers per account runs out.
sysctl -qw fs.inotify.max_user_instances=8192 fs.inotify.max_user_watches=524288 ||
    echo "could not raise the file watcher limits, some web tests may fail" >&2

here="$(cd "$(dirname "$0")" && pwd)"
python3.12 "$here/tests/test_sandbox.py"
