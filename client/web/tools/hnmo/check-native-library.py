#!/usr/bin/env python3
"""Checks an HNMO.Security.Native library before and after it goes into a package.

  check-native-library.py <library> --key <pem>      it has the checks of this version and the package's key (any system's library)
  check-native-library.py --package <folder> <rid>   the library of this computer checks the finished, signed package itself

A library of an earlier build or with another key would put every server of that release on the free limit.
"""
import ctypes
import json
import os
import platform
import sys

CHECKS = (b"hnmo_package_check_v2", b"hnmo_entitlement_v2", b"hnmo_admit_v2")
NAMES = {"win": "HNMO.Security.Native.dll", "osx": "libHNMO.Security.Native.dylib", "linux": "libHNMO.Security.Native.so"}


def fail(text):
    sys.exit(f"ERROR: {text}")


def this_rid():
    system = {"Windows": "win", "Darwin": "osx", "Linux": "linux"}.get(platform.system(), "other")
    return f"{system}-{'arm64' if platform.machine().lower() in ('arm64', 'aarch64') else 'x64'}"


def check_library(path, key_path):
    with open(path, "rb") as file:
        library = file.read()
    with open(key_path, "rb") as file:
        key = b"".join(line.strip() for line in file.read().splitlines() if line.strip() and not line.startswith(b"-----"))
    missing = [name.decode() for name in CHECKS if name not in library]
    if missing:
        fail(f"{path} is of an earlier build (no {', '.join(missing)}): delete it and build it again")
    if not key or key not in library:
        fail(f"{path} was built with another key than this package: delete it and build it again")


def check_package(folder, runtime):
    rid = this_rid()
    if runtime not in (rid, "portable") and not (runtime == "macos" and rid.startswith("osx-")):
        print(f"The security library for {runtime} can't run on this computer ({rid}): not tried on the package")
        return
    server = os.path.abspath(os.path.join(folder, "server"))
    name = NAMES[rid.split("-")[0]]
    path = next((p for p in (os.path.join(server, name), os.path.join(server, "runtimes", rid, "native", name)) if os.path.isfile(p)), None)
    if path is None:
        fail(f"the package has no security library for {rid}")
    question = json.dumps({"listFolder": server, "contentRoot": os.path.abspath(folder)}).encode()
    check = ctypes.CDLL(path).hnmo_package_check_v2
    check.argtypes, check.restype = [ctypes.c_char_p, ctypes.c_int], ctypes.c_int
    result = check(question, len(question))
    if result != 0:
        fail(f"the security library doesn't accept the finished package (result {result}); its servers would stay on the free limit")
    print(f"The security library for {rid} accepts the finished package")


if __name__ == "__main__":
    if len(sys.argv) == 4 and sys.argv[2] == "--key":
        check_library(sys.argv[1], sys.argv[3])
    elif len(sys.argv) == 4 and sys.argv[1] == "--package":
        check_package(sys.argv[2], sys.argv[3])
    else:
        sys.exit(__doc__)
