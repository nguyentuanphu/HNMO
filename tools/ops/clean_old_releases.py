"""Takes HNMO 1.0.7 (and anything older) off the download storage and keeps everything another version names.

Deleted: releases/<old version>/*, and files/<sha256> which a manifest of an old version names and no JSON file outside
of the old versions names. Everything else is only counted. Without the right EXPECTED checksum nothing is deleted.
"""
import collections, concurrent.futures, hashlib, json, os, re, subprocess, sys, tempfile

OLD = {"1.0.%d" % i for i in range(8)}
KEEP_VERSION = "1.0.8"
BUCKET = os.environ["R2_BUCKET"]
ENDPOINT = "https://%s.r2.cloudflarestorage.com" % os.environ["R2_ACCOUNT_ID"]
HASH = re.compile(r"(?<![0-9a-f])[0-9a-f]{64}(?![0-9a-f])")


def aws(*args):
    done = subprocess.run(["aws", "s3api", *args, "--bucket", BUCKET, "--endpoint-url", ENDPOINT, "--output", "json"],
                          capture_output=True, text=True)
    if done.returncode:
        sys.exit("The storage refused %s: %s" % (args[0], done.stderr.strip()[-400:]))
    return json.loads(done.stdout) if done.stdout.strip() else {}


def listing():
    return {o["Key"]: o["Size"] for o in aws("list-objects-v2").get("Contents") or []}


def read(key):
    with tempfile.TemporaryDirectory() as folder:
        path = os.path.join(folder, "o")
        subprocess.run(
            ["aws", "s3api", "get-object", "--bucket", BUCKET, "--endpoint-url", ENDPOINT, "--key", key, path],
            check=True, capture_output=True)
        with open(path, encoding="utf-8-sig") as f:
            return f.read()


def version_of(key):
    parts = key.split("/")
    return parts[1] if parts[0] == "releases" and len(parts) > 2 else None


def gb(keys, sizes):
    return "%.2f GB" % (sum(sizes[k] for k in keys) / 1e9)


def main():
    have = listing()
    texts = [k for k in have if k.endswith(".json") and not k.startswith("files/")]
    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        content = dict(zip(texts, pool.map(read, texts)))

    # A build's own copy of a manifest (builds/<run>/) belongs to the version it names.
    def is_old(key):
        if version_of(key):
            return version_of(key) in OLD
        if key.startswith("builds/"):
            return json.loads(content[key]).get("version") in OLD
        return False

    named_old, named_kept = set(), set()
    for key in texts:
        (named_old if is_old(key) else named_kept).update(HASH.findall(content[key]))
    kept_manifests = [k for k in texts if version_of(k) == KEEP_VERSION and "/manifest" in k]
    current = set(HASH.findall("".join(content[k] for k in kept_manifests)))
    if len(kept_manifests) != 4 or len(current) < 3232 or not current <= named_kept:
        sys.exit("The manifests of %s are not as expected (%d, %d files): nothing was deleted."
                 % (KEEP_VERSION, len(kept_manifests), len(current)))
    missing = [h for h in json_files(content, kept_manifests) if "files/" + h not in have]
    print("files of %s missing on the storage before the run: %d" % (KEEP_VERSION, len(missing)))

    archives = sorted(k for k in have if version_of(k) in OLD)
    files = sorted(k for k in have if k.startswith("files/") and k[6:] in named_old - named_kept)
    plan = archives + files
    kept = [k for k in have if k not in set(plan)]
    print("on the storage: %d objects, %s" % (len(have), gb(have, have)))
    for group, count in sorted(collections.Counter(
            "/".join(k.split("/")[:2]) if k.startswith("releases/") else k.split("/")[0] for k in have).items()):
        keys = [k for k in have if k == group or k.startswith(group + "/")]
        print("  %-20s %6d objects %s" % (group, count, gb(keys, have)))
    unnamed = [k for k in kept if k.startswith("files/") and k[6:] not in named_kept]
    print("files which no version names (kept, only counted): %d, %s" % (len(unnamed), gb(unnamed, have)))
    print("TO DELETE: %d from releases/ (%s), %d from files/ (%s)"
          % (len(archives), gb(archives, have), len(files), gb(files, have)))
    for key in archives:
        print("  %s %d" % (key, have[key]))
    print("STAYS: %d objects, %s" % (len(kept), gb(kept, have)))
    checksum = hashlib.sha256("\n".join("%s %d" % (k, have[k]) for k in plan).encode()).hexdigest()
    print("checksum of the list: " + checksum)

    expected = os.environ.get("EXPECTED", "")
    if not expected:
        print("Only a list: nothing was deleted.")
        return
    if expected != checksum:
        sys.exit("The list is not the approved one: nothing was deleted.")
    for start in range(0, len(plan), 1000):
        with tempfile.NamedTemporaryFile("w", suffix=".json", delete=False) as f:
            json.dump({"Objects": [{"Key": k} for k in plan[start:start + 1000]], "Quiet": True}, f)
        errors = aws("delete-objects", "--delete", "file://" + f.name).get("Errors")
        if errors:
            sys.exit("%d objects could not be deleted, first: %s" % (len(errors), errors[0].get("Key")))
    after = listing()
    lost = [k for k in kept if k not in after]
    print("after: %d objects, %s; still there of the list: %d; lost by mistake: %d"
          % (len(after), gb(after, after), sum(k in after for k in plan), len(lost)))
    if lost or any(k in after for k in plan):
        sys.exit(1)


def json_files(content, manifests):
    return {f["sha256"] for k in manifests for f in json.loads(content[k])["files"]}


if __name__ == "__main__":
    main()
