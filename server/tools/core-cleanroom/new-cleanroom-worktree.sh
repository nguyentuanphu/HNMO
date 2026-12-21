#!/usr/bin/env sh
# Creates a clean-room git worktree using sparse-checkout (no-cone mode) and
# verifies that zero excluded files exist on disk after checkout.
#
# Exit codes:
#   0 - Worktree created and clean-room verification passed (zero leaks).
#   1 - Invalid arguments, precondition failure, or git command error.
#   2 - Clean-room verification FAILED (one or more excluded paths leaked).

set -eu

usage() {
    cat <<'EOF'
Usage:
  new-cleanroom-worktree.sh \
    --repo <path> \
    --dest <path> \
    --branch <name> \
    [--base <ref>] \
    --exclude <path> [--exclude <path> ...]

Options:
  --repo <path>      Existing HNMO repository or linked worktree path.
  --dest <path>      Destination path for the new sparse worktree (must not exist).
  --branch <name>    New branch name to create (must not exist).
  --base <ref>       Base commit/branch/tag ref (default: origin/main).
  --exclude <path>   Repo-relative path or glob pattern to exclude. May be
                     repeated or given as a comma-separated list.
  -h, --help         Show this help text.
EOF
}

fail_setup() {
    printf 'ERROR: %s\n' "$1" >&2
    exit 1
}

repo_path=''
dest_path=''
branch_name=''
base_ref='origin/main'
tmp_dir=''

cleanup() {
    if [ -n "$tmp_dir" ] && [ -d "$tmp_dir" ]; then
        rm -rf "$tmp_dir"
    fi
}
trap cleanup EXIT HUP INT TERM

tmp_dir=$(mktemp -d "${TMPDIR:-/tmp}/hnmo-cleanroom.XXXXXX")
raw_excludes_file="$tmp_dir/raw-excludes.txt"
norm_excludes_file="$tmp_dir/norm-excludes.txt"
rules_file="$tmp_dir/rules.tsv"
sparse_file="$tmp_dir/sparse-patterns.txt"
ls_files_file="$tmp_dir/ls-files.txt"
matched_check_file="$tmp_dir/matched-check.txt"
leaks_file="$tmp_dir/leaks.txt"
warnings_file="$tmp_dir/warnings.txt"
counts_file="$tmp_dir/counts.txt"

: > "$raw_excludes_file"
: > "$norm_excludes_file"
: > "$rules_file"
: > "$leaks_file"
: > "$warnings_file"

while [ "$#" -gt 0 ]; do
    case "$1" in
        --repo)
            [ "$#" -ge 2 ] || fail_setup 'Missing value for --repo.'
            repo_path="$2"
            shift 2
            ;;
        --dest)
            [ "$#" -ge 2 ] || fail_setup 'Missing value for --dest.'
            dest_path="$2"
            shift 2
            ;;
        --branch)
            [ "$#" -ge 2 ] || fail_setup 'Missing value for --branch.'
            branch_name="$2"
            shift 2
            ;;
        --base)
            [ "$#" -ge 2 ] || fail_setup 'Missing value for --base.'
            base_ref="$2"
            shift 2
            ;;
        --exclude)
            [ "$#" -ge 2 ] || fail_setup 'Missing value for --exclude.'
            printf '%s\n' "$2" | tr ',' '\n' >> "$raw_excludes_file"
            shift 2
            ;;
        -h|--help)
            usage
            exit 0
            ;;
        *)
            fail_setup "Unknown argument: $1"
            ;;
    esac
done

[ -n "$repo_path" ] || fail_setup '--repo is required.'
[ -n "$dest_path" ] || fail_setup '--dest is required.'
[ -n "$branch_name" ] || fail_setup '--branch is required.'
[ -n "$base_ref" ] || fail_setup '--base cannot be empty.'

[ -d "$repo_path" ] || fail_setup "Repo path does not exist: $repo_path"
repo_root=$(git -C "$repo_path" rev-parse --show-toplevel 2>/dev/null) || fail_setup "Not a git repository: $repo_path"

# Resolve destination to an absolute path without requiring the leaf to exist
if [ -e "$dest_path" ] || [ -L "$dest_path" ]; then
    fail_setup "Destination path already exists: $dest_path"
fi
case "$dest_path" in
    /*)
        dest_abs="$dest_path"
        ;;
    *)
        dest_abs="$(pwd)/$dest_path"
        ;;
esac
# Strip trailing slashes except root
while [ "${#dest_abs}" -gt 1 ]; do
    case "$dest_abs" in
        */) dest_abs="${dest_abs%/}" ;;
        *) break ;;
    esac
done

git -C "$repo_root" check-ref-format --branch "$branch_name" >/dev/null 2>&1 || fail_setup "Invalid branch name: '$branch_name'"
if git -C "$repo_root" show-ref --verify --quiet "refs/heads/$branch_name"; then
    fail_setup "Branch already exists: '$branch_name'"
fi

base_commit=$(git -C "$repo_root" rev-parse --verify "${base_ref}^{commit}" 2>/dev/null) || fail_setup "Base ref does not resolve to a commit: '$base_ref'"
short_sha=$(printf '%s' "$base_commit" | cut -c1-12)

git_ver=$(git --version 2>/dev/null || true)
if [ -n "$git_ver" ]; then
    ver_num=$(printf '%s' "$git_ver" | awk '{for(i=1;i<=NF;i++) if($i ~ /^[0-9]+\.[0-9]+/){print $i; exit}}')
    git_major=$(printf '%s' "$ver_num" | cut -d. -f1)
    git_minor=$(printf '%s' "$ver_num" | cut -d. -f2)
    case "$git_major:$git_minor" in
        [0-9]*:[0-9]*)
            if [ "$git_major" -lt 2 ] || { [ "$git_major" -eq 2 ] && [ "$git_minor" -lt 25 ]; }; then
                fail_setup "Git 2.25 or newer is required for git sparse-checkout (found: $git_ver)."
            fi
            ;;
    esac
fi

# Normalize, validate, and deduplicate exclude entries
while IFS= read -r raw_line || [ -n "$raw_line" ]; do
    norm=$(printf '%s' "$raw_line" | tr '\\' '/' | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//')
    [ -n "$norm" ] || continue
    while :; do
        case "$norm" in
            ./*) norm="${norm#./}" ;;
            /*)  norm="${norm#/}" ;;
            *)   break ;;
        esac
    done
    case "$norm" in
        ''|'.'|'*'|'**')
            fail_setup "Refusing empty or repository-wiping exclude pattern: '$raw_line'"
            ;;
    esac
    case "/$norm/" in
        */../*)
            fail_setup "Refusing parent-traversal segment '..' in exclude pattern: '$raw_line'"
            ;;
    esac
    if ! grep -Fqx -- "$norm" "$norm_excludes_file" 2>/dev/null; then
        printf '%s\n' "$norm" >> "$norm_excludes_file"
    fi
done < "$raw_excludes_file"

[ -s "$norm_excludes_file" ] || fail_setup 'At least one --exclude path or pattern is required.'

# Detect git core.ignorecase setting
ic_val=$(git -C "$repo_root" config --get core.ignorecase 2>/dev/null || printf 'false')
case "$ic_val" in
    true|TRUE|True) ignore_case=1 ;;
    *) ignore_case=0 ;;
esac

# Build sparse-checkout patterns (/* followed by negated rules)
printf '/*\n' > "$sparse_file"
add_sparse_pattern() {
    pat="$1"
    if ! grep -Fqx -- "$pat" "$sparse_file" 2>/dev/null; then
        printf '%s\n' "$pat" >> "$sparse_file"
    fi
}

while IFS= read -r norm || [ -n "$norm" ]; do
    [ -n "$norm" ] || continue
    is_dir=0
    base="$norm"
    case "$norm" in
        */\*\*)
            is_dir=1
            base="${norm%/\*\*}"
            while [ "${#base}" -gt 0 ]; do
                case "$base" in
                    */) base="${base%/}" ;;
                    *) break ;;
                esac
            done
            ;;
        */)
            is_dir=1
            while [ "${#base}" -gt 0 ]; do
                case "$base" in
                    */) base="${base%/}" ;;
                    *) break ;;
                esac
            done
            ;;
    esac

    case "$base" in
        ''|'.'|'*'|'**')
            fail_setup "Refusing repository-wiping exclude pattern: '$norm'"
            ;;
    esac

    has_glob=0
    case "$base" in
        *'*'*|*'?'*|*'['*) has_glob=1 ;;
    esac

    if [ "$is_dir" -eq 1 ]; then
        add_sparse_pattern "!/$base/"
        add_sparse_pattern "!/$base/**"
    elif [ "$has_glob" -eq 0 ]; then
        obj_type=$(git -C "$repo_root" cat-file -t "${base_commit}:${base}" 2>/dev/null || true)
        if [ "$obj_type" = 'tree' ]; then
            is_dir=1
            add_sparse_pattern "!/$base/"
            add_sparse_pattern "!/$base/**"
        else
            add_sparse_pattern "!/$base"
        fi
    else
        add_sparse_pattern "!/$base"
    fi

    # Store rule metadata: input<TAB>base<TAB>has_glob<TAB>is_dir
    printf '%s\t%s\t%s\t%s\n' "$norm" "$base" "$has_glob" "$is_dir" >> "$rules_file"
done < "$norm_excludes_file"

# Create worktree with no-cone sparse-checkout
printf 'Creating clean-room worktree...\n'
dest_parent=$(dirname "$dest_abs")
mkdir -p "$dest_parent"

git -C "$repo_root" worktree add --no-checkout -b "$branch_name" "$dest_abs" "$base_commit" \
    || fail_setup 'git worktree add failed.'
dest_abs=$(cd "$dest_abs" && pwd)

git -C "$dest_abs" sparse-checkout init --no-cone \
    || fail_setup 'git sparse-checkout init --no-cone failed.'

git -C "$dest_abs" sparse-checkout set --no-cone --stdin < "$sparse_file" \
    || fail_setup 'git sparse-checkout set --no-cone --stdin failed.'

git -C "$dest_abs" checkout \
    || fail_setup 'git checkout failed.'

# Post-checkout clean-room verification
sc_enabled=$(git -C "$dest_abs" config --worktree --get core.sparseCheckout 2>/dev/null || printf '')
sc_cone=$(git -C "$dest_abs" config --worktree --get core.sparseCheckoutCone 2>/dev/null || printf '')
sc_enabled_lc=$(printf '%s' "$sc_enabled" | tr '[:upper:]' '[:lower:]')
sc_cone_lc=$(printf '%s' "$sc_cone" | tr '[:upper:]' '[:lower:]')

if [ "$sc_enabled_lc" != 'true' ]; then
    printf "worktree config core.sparseCheckout is '%s' (expected 'true')\n" "$sc_enabled" >> "$leaks_file"
fi
if [ "$sc_cone_lc" != 'false' ]; then
    printf "worktree config core.sparseCheckoutCone is '%s' (expected 'false')\n" "$sc_cone" >> "$leaks_file"
fi

git -C "$dest_abs" -c core.quotepath=false ls-files -t > "$ls_files_file" \
    || fail_setup 'git ls-files -t failed.'

# Match every tracked entry against every exclude rule in POSIX awk
awk -v rules_path="$rules_file" \
    -v ignore_case="$ignore_case" \
    -v matched_out="$matched_check_file" \
    -v leaks_out="$leaks_file" \
    -v counts_out="$counts_file" \
    -v rule_counts_out="$tmp_dir/rule-counts.txt" \
    -v warnings_out="$warnings_file" '
function glob_to_regex(g,    out, i, n, rest, ch, close_pos, inner, esc) {
    out = ""
    i = 1
    n = length(g)
    while (i <= n) {
        rest = substr(g, i)
        if (substr(rest, 1, 4) == "/**/") {
            out = out "(/|/.*/)"
            i += 4
            continue
        }
        if (substr(rest, 1, 3) == "**/") {
            out = out "(.*/)?"
            i += 3
            continue
        }
        if (substr(rest, 1, 2) == "**") {
            out = out ".*"
            i += 2
            continue
        }
        ch = substr(g, i, 1)
        if (ch == "*") {
            out = out "[^/]*"
            i++
        } else if (ch == "?") {
            out = out "[^/]"
            i++
        } else if (ch == "[") {
            close_pos = index(substr(g, i + 1), "]")
            if (close_pos > 1) {
                inner = substr(g, i + 1, close_pos - 1)
                if (substr(inner, 1, 1) == "!") {
                    inner = "^" substr(inner, 2)
                }
                out = out "[" inner "]"
                i += close_pos + 1
            } else {
                out = out "\\["
                i++
            }
        } else if (index("\\.^$+(){}|", ch) > 0) {
            out = out "\\" ch
            i++
        } else {
            out = out ch
            i++
        }
    }
    return "^" out "(/.*)?$"
}
BEGIN {
    rule_n = 0
    while ((getline line < rules_path) > 0) {
        if (line == "") continue
        split(line, f, "\t")
        rule_n++
        r_input[rule_n] = f[1]
        r_base[rule_n] = f[2]
        pat = glob_to_regex(f[2])
        if (ignore_case == 1) pat = tolower(pat)
        r_regex[rule_n] = pat
        r_count[rule_n] = 0
    }
    close(rules_path)
    total = 0
    checked_out = 0
    skip_wt = 0
    printf "" > matched_out
}
{
    if (length($0) < 3) next
    tag = substr($0, 1, 1)
    rel = substr($0, 3)
    total++
    if (tag == "S") skip_wt++
    else if (tag == "H") checked_out++

    cmp = (ignore_case == 1) ? tolower(rel) : rel
    matched = 0
    for (k = 1; k <= rule_n; k++) {
        if (cmp ~ r_regex[k]) {
            r_count[k]++
            matched = 1
        }
    }
    if (matched) {
        if (tag != "S") {
            printf "index tag \047%s\047 (expected \047S\047) for excluded path: %s\n", tag, rel >> leaks_out
        }
        printf "excluded\t%s\n", rel >> matched_out
    } else if (tag == "S") {
        printf "skip-worktree\t%s\n", rel >> matched_out
    }
}
END {
    close(matched_out)
    printf "%d\t%d\t%d\n", total, checked_out, skip_wt > counts_out
    close(counts_out)
    for (k = 1; k <= rule_n; k++) {
        printf "  %s -> %d tracked file(s) matched\n", r_input[k], r_count[k] > rule_counts_out
        if (r_count[k] == 0) {
            printf "exclude pattern matched 0 tracked files in HEAD (check for typo): %s\n", r_input[k] >> warnings_out
        }
    }
    close(rule_counts_out)
    close(warnings_out)
}
' "$ls_files_file"

# Verify none of the excluded or skip-worktree paths exist on disk
while IFS="$(printf '\t')" read -r kind rel || [ -n "$rel" ]; do
    [ -n "$rel" ] || continue
    if [ -e "$dest_abs/$rel" ] || [ -L "$dest_abs/$rel" ]; then
        printf 'exists on disk (%s path): %s\n' "$kind" "$rel" >> "$leaks_file"
    fi
done < "$matched_check_file"

# Verify literal excluded base paths do not exist even as empty directories
while IFS="$(printf '\t')" read -r r_input r_base r_glob r_dir || [ -n "$r_input" ]; do
    [ -n "$r_input" ] || continue
    if [ "$r_glob" = '0' ]; then
        if [ -e "$dest_abs/$r_base" ] || [ -L "$dest_abs/$r_base" ]; then
            printf 'excluded base path exists on disk: %s\n' "$r_base" >> "$leaks_file"
        fi
    fi
done < "$rules_file"

total_tracked=$(cut -f1 "$counts_file")
checked_out_count=$(cut -f2 "$counts_file")
skip_worktree_count=$(cut -f3 "$counts_file")

if [ "$checked_out_count" -eq 0 ]; then
    printf '0 files were checked out (sparse-checkout excluded the entire repository).\n' >> "$leaks_file"
fi

leak_count=$(wc -l < "$leaks_file" | tr -d '[:space:]')

printf '\n=== Clean-Room Worktree Summary ===\n'
printf 'Repo root        : %s\n' "$repo_root"
printf 'Base ref         : %s (%s)\n' "$base_ref" "$short_sha"
printf 'Branch           : %s\n' "$branch_name"
printf 'Destination      : %s\n' "$dest_abs"
printf 'Sparse mode      : no-cone (core.sparseCheckout=%s, core.sparseCheckoutCone=%s)\n' "$sc_enabled_lc" "$sc_cone_lc"
printf 'Sparse patterns  :\n'
while IFS= read -r pat || [ -n "$pat" ]; do
    printf '  %s\n' "$pat"
done < "$sparse_file"
printf 'Excluded rules   :\n'
cat "$tmp_dir/rule-counts.txt"
printf 'Tracked files    : %s\n' "$total_tracked"
printf 'Checked out (H)  : %s\n' "$checked_out_count"
printf 'Excluded (S)     : %s\n' "$skip_worktree_count"
printf 'Leaked paths     : %s\n' "$leak_count"

if [ -s "$warnings_file" ]; then
    while IFS= read -r warn || [ -n "$warn" ]; do
        printf 'WARNING: %s\n' "$warn" >&2
    done < "$warnings_file"
fi

if [ "$leak_count" -gt 0 ]; then
    printf '\nVERDICT: FAILED - DO NOT USE THIS WORKTREE.\n' >&2
    while IFS= read -r leak || [ -n "$leak" ]; do
        printf '  LEAK: %s\n' "$leak" >&2
    done < "$leaks_file"
    printf 'Remove it with: git -C "%s" worktree remove --force "%s"\n' "$repo_root" "$dest_abs" >&2
    exit 2
fi

printf '\nVERDICT: PASSED - zero excluded paths exist on disk.\n'
printf 'Reminder: Do NOT open excluded paths in the main repo, sibling worktrees, or upstream copies.\n'
printf 'Log every file you read in HNMspare core-specs/<area>/LOG.md.\n'
exit 0
