# Clean-Room Sparse-Checkout Tool

Creates an isolated `git worktree` for an **HNMO Core** implementer using `git sparse-checkout` in **no-cone mode** (`/*` followed by exact `!/...` exclusions). After checkout, both scripts verify that zero excluded files or directories exist on disk and exit non-zero if anything leaked.

## Files

| File | Shell / Platform |
|---|---|
| `new-cleanroom-worktree.ps1` | Windows PowerShell 5.1+ |
| `new-cleanroom-worktree.sh` | POSIX `sh` / `bash` (Linux, macOS, WSL, Git Bash) |

## Prerequisites

- Git **2.25+** (`git sparse-checkout`).
- PowerShell 5.1+ (for `.ps1`) or POSIX `sh` + `awk` (for `.sh`).
- Existing destination path must **not** exist, and the target branch must **not** exist yet.

Because git applies sparse-checkout per worktree (`extensions.worktreeConfig` + `config.worktree`), the main repository checkout and sibling worktrees remain untouched.

## Parameters

### PowerShell (`new-cleanroom-worktree.ps1`)

| Parameter | Required | Default | Description |
|---|---|---|---|
| `-RepoPath` | Yes | — | Path to the HNMO repository (or any linked worktree of it). |
| `-DestinationPath` | Yes | — | Directory to create for the new sparse worktree. |
| `-BranchName` | Yes | — | New git branch name for the worktree. |
| `-BaseRef` | No | `origin/main` | Commit, tag, or branch ref to branch from. |
| `-ExcludePaths` | Yes | — | One or more repo-relative paths or glob patterns (array or comma-separated string). |

### POSIX / Bash (`new-cleanroom-worktree.sh`)

| Option | Required | Default | Description |
|---|---|---|---|
| `--repo <path>` | Yes | — | Path to the HNMO repository (or any linked worktree of it). |
| `--dest <path>` | Yes | — | Directory to create for the new sparse worktree. |
| `--branch <name>` | Yes | — | New git branch name for the worktree. |
| `--base <ref>` | No | `origin/main` | Commit, tag, or branch ref to branch from. |
| `--exclude <path>` | Yes | — | Repo-relative path or glob pattern to exclude (repeatable or comma-separated). |
| `-h`, `--help` | No | — | Print usage. |

## Usage Examples

All examples below use placeholder paths (`<repo-path>`, `<worktrees-root>`). Replace them with your own workspace paths.

### 1. Discord implementation (Task C-03b pilot)

Exclude the old Discord library, the GameLogic Discord hook, and all Discord tests:

PowerShell:
```powershell
.\server\tools\core-cleanroom\new-cleanroom-worktree.ps1 `
    -RepoPath '<repo-path>' `
    -DestinationPath '<worktrees-root>\HNMO-core-discord' `
    -BranchName 'core/discord' `
    -BaseRef 'origin/main' `
    -ExcludePaths @(
        'server/src/Discord/**',
        'server/src/GameLogic/Discord/**',
        'server/tests/HNMO.Tests/Discord/**',
        'server/tests/HNMO.Tests/DiscordChatCommandPlugInTest.cs',
        'server/tests/HNMO.Tests/DiscordIsolationAndConcurrencyTests.cs'
    )
```

POSIX / Bash:
```sh
./server/tools/core-cleanroom/new-cleanroom-worktree.sh \
    --repo '<repo-path>' \
    --dest '<worktrees-root>/HNMO-core-discord' \
    --branch 'core/discord' \
    --base 'origin/main' \
    --exclude 'server/src/Discord/**' \
    --exclude 'server/src/GameLogic/Discord/**' \
    --exclude 'server/tests/HNMO.Tests/Discord/**' \
    --exclude 'server/tests/HNMO.Tests/DiscordChatCommandPlugInTest.cs' \
    --exclude 'server/tests/HNMO.Tests/DiscordIsolationAndConcurrencyTests.cs'
```

*(If `server/src/Dapr/Discord.Host/**` is still present on your base ref, add it to the exclude list too.)*

### 2. AttributeSystem implementation

PowerShell:
```powershell
.\server\tools\core-cleanroom\new-cleanroom-worktree.ps1 `
    -RepoPath '<repo-path>' `
    -DestinationPath '<worktrees-root>\HNMO-core-attributesystem' `
    -BranchName 'core/attributesystem' `
    -BaseRef 'origin/main' `
    -ExcludePaths @(
        'server/src/AttributeSystem/**',
        'server/tests/HNMO.AttributeSystem.Tests/**'
    )
```

POSIX / Bash:
```sh
./server/tools/core-cleanroom/new-cleanroom-worktree.sh \
    --repo '<repo-path>' \
    --dest '<worktrees-root>/HNMO-core-attributesystem' \
    --branch 'core/attributesystem' \
    --base 'origin/main' \
    --exclude 'server/src/AttributeSystem/**' \
    --exclude 'server/tests/HNMO.AttributeSystem.Tests/**'
```

### 3. Pathfinding implementation

PowerShell:
```powershell
.\server\tools\core-cleanroom\new-cleanroom-worktree.ps1 `
    -RepoPath '<repo-path>' `
    -DestinationPath '<worktrees-root>\HNMO-core-pathfinding' `
    -BranchName 'core/pathfinding' `
    -BaseRef 'origin/main' `
    -ExcludePaths @(
        'server/src/Pathfinding/**',
        'server/tests/HNMO.Pathfinding.Tests/**'
    )
```

POSIX / Bash:
```sh
./server/tools/core-cleanroom/new-cleanroom-worktree.sh \
    --repo '<repo-path>' \
    --dest '<worktrees-root>/HNMO-core-pathfinding' \
    --branch 'core/pathfinding' \
    --base 'origin/main' \
    --exclude 'server/src/Pathfinding/**' \
    --exclude 'server/tests/HNMO.Pathfinding.Tests/**'
```

## Verification and Exit Codes

After checking out the sparse worktree, the script verifies:

1. Per-worktree git config has `core.sparseCheckout=true` and `core.sparseCheckoutCone=false`.
2. Every tracked file in `git ls-files -t` matching any excluded rule has index tag `S` (skip-worktree), not `H`.
3. Zero matched excluded files (and zero skip-worktree files) exist on disk as files or symlinks.
4. Zero literal excluded base paths exist on disk (catching leftover empty directories).
5. At least one file was checked out (so a bad pattern cannot silently empty the worktree).

A warning is printed if an exclude pattern matches `0` tracked files in `HEAD` (to help catch typos).

| Exit code | Meaning |
|---|---|
| `0` | Worktree created and clean-room verification passed (`Leaked paths: 0`). |
| `1` | Invalid arguments, precondition failure, or git error. |
| `2` | Clean-room verification **failed** (excluded path leaked or wrong sparse config). Do **not** use the worktree. |

## Removing a Worktree

```sh
git -C '<repo-path>' worktree remove --force '<worktrees-root>/<worktree-name>'
git -C '<repo-path>' branch -D '<branch-name>'
```

## Clean-Room Reminder

Sparse checkout only prevents excluded files from appearing in this worktree. Implementers must also never open excluded paths from the main repository, sibling worktrees, or upstream reference copies. Record every file read in the private `HNMspare` clean-room log (`core-specs/<area>/LOG.md`). If you open an excluded file by mistake, stop immediately, log it, and hand the area off to another implementer.
