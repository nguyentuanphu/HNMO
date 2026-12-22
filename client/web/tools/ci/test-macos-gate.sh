#!/usr/bin/env bash
# Self-tests for client/web/tools/ci/macos-gate.sh (including >200 KB SIGPIPE regression cases and sparse-checkout diff).
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
gate="$here/macos-gate.sh"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

pass=0
failed=0
ok() { pass=$((pass + 1)); echo "ok - $1"; }
bad() { failed=$((failed + 1)); echo "NOT OK - $1" >&2; }

run_gate_file() {
  local name="$1" file="$2" want="$3"
  local out_file="$tmp/out-$name"
  : > "$out_file"
  if ! EVENT_NAME=pull_request HNMO_CHANGED_FILES_FILE="$file" GITHUB_OUTPUT="$out_file" bash "$gate" >"$tmp/log-$name" 2>&1; then
    bad "$name (gate exited non-zero)"
    cat "$tmp/log-$name" >&2
    return
  fi
  local got
  got="$(grep '^needs_macos=' "$out_file" | tail -n 1 | cut -d= -f2 || true)"
  if [ "$got" = "$want" ]; then
    ok "$name (needs_macos=$got)"
  else
    bad "$name (got '$got', wanted '$want')"
    cat "$tmp/log-$name" >&2
  fi
}

# Build >200 KB filler paths that do not trigger macOS.
filler="$tmp/filler.txt"
: > "$filler"
block=""
for i in $(seq 1 100); do
  block+="client/web/src/generated/module_${i}_with_padding_name.ts"$'\n'
done
for _ in $(seq 1 45); do
  printf '%s' "$block" >> "$filler"
done
filler_bytes="$(wc -c < "$filler" | tr -d ' ')"
if [ "$filler_bytes" -le 204800 ]; then
  bad "fixture size ($filler_bytes <= 204800)"
  exit 1
fi
ok "large diff fixture built ($filler_bytes bytes > 200 KB)"

# 1. >200 KB list with match at very start (SIGPIPE regression test).
printf 'client/src/source/Main.cpp\n' > "$tmp/start.txt"
cat "$filler" >> "$tmp/start.txt"
run_gate_file "large list (>200 KB) with match at start" "$tmp/start.txt" "true"

# 2. >200 KB list with match at very end.
cat "$filler" > "$tmp/end.txt"
printf 'server/src/ClientLauncher/Program.cs\n' >> "$tmp/end.txt"
run_gate_file "large list (>200 KB) with match at end" "$tmp/end.txt" "true"

# 2b. What the macOS game client is built from besides client/src (its .NET library lives inside the game bundle).
for path in client/ClientLibrary/ConnectionManager.cs client/ConstantsReplacer/Program.cs client/tools/ResxGen/Program.cs \
  server/src/Network/Connection.cs server/src/PlugIns/PlugInManager.cs server/src/Directory.Packages.props .gitmodules; do
  printf 'README.md\n%s\n' "$path" > "$tmp/one.txt"
  run_gate_file "${path//\//_}" "$tmp/one.txt" "true"
done
printf 'server/src/GameLogic/Player.cs\nclient/docs/item-data.md\n' > "$tmp/other.txt"
run_gate_file "server game logic and docs only" "$tmp/other.txt" "false"

# 3. Non-empty list with no match -> false.
run_gate_file "large list (>200 KB) with no match" "$filler" "false"

# 4. Empty diff -> fail-safe true.
: > "$tmp/empty.txt"
run_gate_file "empty diff fails safe to true" "$tmp/empty.txt" "true"

# 5. Failed changed-files read / failed git diff -> fail-safe true.
out_fail="$tmp/out-fail"
: > "$out_fail"
EVENT_NAME=pull_request HNMO_CHANGED_FILES_FILE="$tmp/does-not-exist.txt" GITHUB_OUTPUT="$out_fail" bash "$gate" >"$tmp/log-fail" 2>&1
got_fail="$(grep '^needs_macos=' "$out_fail" | tail -n 1 | cut -d= -f2 || true)"
if [ "$got_fail" = "true" ]; then ok "missing changed-files input fails safe to true"; else bad "missing changed-files input (got '$got_fail')"; fi

# 6. Non-PR event -> true.
out_push="$tmp/out-push"
: > "$out_push"
EVENT_NAME=push GITHUB_OUTPUT="$out_push" bash "$gate" >"$tmp/log-push" 2>&1
got_push="$(grep '^needs_macos=' "$out_push" | tail -n 1 | cut -d= -f2 || true)"
if [ "$got_push" = "true" ]; then ok "non-PR event always outputs true"; else bad "non-PR event (got '$got_push')"; fi

# 7. Real git sparse-checkout simulation matching hnmo-package.yml (.github + client/web/tools/ci).
git init "$tmp/origin" -b main >/dev/null
(
  cd "$tmp/origin"
  git config user.email test@example.com
  git config user.name Test
  mkdir -p .github/workflows client/web/tools/ci client/web/src server/src/Security
  cp "$gate" client/web/tools/ci/macos-gate.sh
  echo "name: test" > .github/workflows/hnmo-package.yml
  echo "export const x = 1;" > client/web/src/a.ts
  git add -A && git commit -m base >/dev/null

  git checkout -b pr-web >/dev/null
  echo "export const x = 2;" > client/web/src/a.ts
  git add -A && git commit -m web >/dev/null

  git checkout main >/dev/null
  git checkout -b pr-sec >/dev/null
  echo "class S {}" > server/src/Security/S.cs
  git add -A && git commit -m sec >/dev/null

  git checkout main >/dev/null
  git checkout -b merge-web main >/dev/null
  git merge --no-ff pr-web -m "Merge web PR" >/dev/null

  git checkout main >/dev/null
  git checkout -b merge-sec main >/dev/null
  git merge --no-ff pr-sec -m "Merge sec PR" >/dev/null
)

for case_spec in "merge-web:false" "merge-sec:true"; do
  branch="${case_spec%%:*}"
  want="${case_spec##*:}"
  clone_dir="$tmp/clone-$branch"
  git clone --no-local --depth=2 --filter=blob:none --sparse --branch "$branch" "file://$tmp/origin" "$clone_dir" >/dev/null 2>&1
  (
    cd "$clone_dir"
    git sparse-checkout set .github client/web/tools/ci >/dev/null 2>&1
    [ -f client/web/tools/ci/macos-gate.sh ] || { bad "sparse-checkout missing macos-gate.sh ($branch)"; exit 1; }
    [ ! -e client/web/src/a.ts ] || { bad "sparse-checkout checked out unrelated file ($branch)"; exit 1; }
    out_git="$tmp/out-$branch"
    : > "$out_git"
    EVENT_NAME=pull_request HEAD_SHA="$(git rev-parse HEAD)" PR_BASE_SHA="$(git rev-parse HEAD^1)" GITHUB_OUTPUT="$out_git" \
      bash client/web/tools/ci/macos-gate.sh >"$tmp/log-$branch" 2>&1
    got_git="$(grep '^needs_macos=' "$out_git" | tail -n 1 | cut -d= -f2 || true)"
    if [ "$got_git" = "$want" ]; then
      ok "sparse-checkout git diff ($branch -> needs_macos=$got_git)"
    else
      bad "sparse-checkout git diff ($branch got '$got_git', wanted '$want')"
    fi
  )
done

# 8. Invalid SHA in git repo -> git diff/fetch fails -> fail-safe true.
out_badgit="$tmp/out-badgit"
: > "$out_badgit"
(
  cd "$tmp/clone-merge-web"
  EVENT_NAME=pull_request HEAD_SHA="deadbeefdeadbeefdeadbeefdeadbeefdeadbeef" PR_BASE_SHA="0000000000000000000000000000000000000000" GITHUB_OUTPUT="$out_badgit" \
    bash client/web/tools/ci/macos-gate.sh >"$tmp/log-badgit" 2>&1
)
got_badgit="$(grep '^needs_macos=' "$out_badgit" | tail -n 1 | cut -d= -f2 || true)"
if [ "$got_badgit" = "true" ]; then
  ok "failed git diff fails safe to true"
else
  bad "failed git diff (got '$got_badgit')"
fi

echo "$pass passed, $failed failed"
[ "$failed" -eq 0 ]
