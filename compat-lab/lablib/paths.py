"""Where the lab keeps what is not in the repository. Everything here can be deleted."""
import os
import re
import shutil

# The sandbox account has to be able to walk to its work folder, so this cannot sit under a private folder.
SCRATCH = os.environ.get("COMPAT_LAB_SCRATCH", "/var/tmp/compat-lab")


def scratch(*parts):
    return os.path.join(SCRATCH, *parts)


def prepare():
    os.makedirs(SCRATCH, exist_ok=True)
    os.chmod(SCRATCH, 0o711)
    for name in ("mirror", "work", "logs", "sources"):
        os.makedirs(scratch(name), exist_ok=True)


def sweep():
    """Removes what a run that was stopped left behind. Folders of a run that is still going are kept."""
    for folder, pattern in ((scratch("work"), r"p(\d+)-.*"), (SCRATCH, r"mirror-(\d+)\.sock")):
        for entry in os.scandir(folder):
            match = re.fullmatch(pattern, entry.name)
            if match and not os.path.exists("/proc/" + match.group(1)):
                # Two runs may start together and clean up the same folder.
                if entry.is_dir(follow_symlinks=False):
                    shutil.rmtree(entry.path, ignore_errors=True)
                elif os.path.lexists(entry.path):
                    os.unlink(entry.path)
