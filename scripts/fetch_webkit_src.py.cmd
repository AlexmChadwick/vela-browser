1>2# : vim: set ft=python: ^
'''
@echo off & cd %~dp0.. & bin\\uv.exe run python "%~dpf0" %* & exit /b ::'''

# Puts a pruned upstream WebKit source tarball in vcpkg's downloads directory,
# where ports/webkit-win/portfile.cmake picks it up (and applies
# ports/webkit-win/patches/). It cannot be made from the portfile itself:
# vcpkg builds its own PATH for portfiles.
#
# The tarball is made from a shallow, sparse checkout of
# https://github.com/WebKit/WebKit at the commit in ports/webkit-win/WEBKIT_REF,
# leaving out the test suites and website content the build never reads.
# Kagi's original build fetched a pre-made tarball of its private WebKit fork
# from a private bucket; that source is not available.

import os
import shutil
import subprocess
import sys
import tarfile
from pathlib import Path

UPSTREAM = "https://github.com/WebKit/WebKit.git"
DOWNLOADS = Path("external/vcpkg/downloads")

# Non-cone sparse-checkout patterns: everything except tests and websites.
SPARSE_PATTERNS = [
    "/*",
    "!/LayoutTests/",
    "!/JSTests/",
    "!/PerformanceTests/",
    "!/ManualTests/",
    "!/Websites/",
    "!/WebDriverTests/",
]


def git(*args: str, cwd: Path) -> None:
    subprocess.run(["git", *args], cwd=cwd, check=True)


def main() -> int:
    ref = Path("ports/webkit-win/WEBKIT_REF").read_text().strip()
    name = f"webkit-src-{ref}.tar.zst"
    if (DOWNLOADS / name).exists():
        return 0

    if not shutil.which("git"):
        print("git not found.", file=sys.stderr)
        return 1

    temp = DOWNLOADS / "temp"
    checkout = temp / f"WebKit-{ref}"
    if checkout.exists():
        shutil.rmtree(checkout, onexc=lambda f, p, _: (os.chmod(p, 0o700), f(p)))
    checkout.mkdir(parents=True)

    print(f"Fetching upstream WebKit {ref} (sparse, shallow)...", flush=True)
    try:
        git("init", "-q", cwd=checkout)
        git("config", "core.longpaths", "true", cwd=checkout)
        git("config", "core.autocrlf", "false", cwd=checkout)
        git("remote", "add", "origin", UPSTREAM, cwd=checkout)
        git("sparse-checkout", "set", "--no-cone", *SPARSE_PATTERNS, cwd=checkout)
        git("fetch", "-q", "--depth", "1", "--filter=blob:none", "origin", ref, cwd=checkout)
        git("checkout", "-q", "FETCH_HEAD", cwd=checkout)
    except subprocess.CalledProcessError as e:
        print(f"Could not fetch WebKit {ref}: {e}", file=sys.stderr)
        return 1

    print(f"Packing {name}...", flush=True)
    partial = temp / f"{name}.partial"

    def skip_git(info: tarfile.TarInfo) -> tarfile.TarInfo | None:
        parts = Path(info.name).parts
        return None if len(parts) > 1 and parts[1] == ".git" else info

    with tarfile.open(partial, "w:zst") as tar:
        tar.add(checkout, arcname=checkout.name, filter=skip_git)

    partial.replace(DOWNLOADS / name)
    shutil.rmtree(checkout, onexc=lambda f, p, _: (os.chmod(p, 0o700), f(p)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
