# Test tools for the admin pages and for a finished package (unfinished)

**Unfinished:** these worked on the machine they were written on. For this folder the fixed paths and passwords were
replaced by variables, and they were **not run again** in this form.

| File | What it does |
|---|---|
| `lab <n> …` | A test place with its own network and database: `up`, `build`, `start s6\|s9\|arena\|classic`, `stop`, `test "<filter>"`, `sweep <season> en\|vi <out> [/route,…]`, `open <season> <route> <out.jpg> <width> "<css to click>"…`, `node <script>`, `sql "<query>"` |
| `mjs/user-try.mjs` | Makes the host account "owner" after the first `start` |
| `mjs/sweep.mjs` | Pictures wide and phone; lists sideways scrolling, cut texts and page errors |
| `mjs/save3.mjs` | Saves pages for real, opens them again and compares every field |
| `package-run.py <folder> <step>` | A real package: start, second start, backup, restore, computer dies in a restore, stop |
| `old-host.sh`, `new-host.sh` | Prepare a folder of an older host (with a character in each season) or a new one, then run the steps |
| `joinpkg.sh`, `as-hnmo.sh`, `heavy.sh` | Build a Linux package; run built tests as an ordinary user; two build slots |
| `ADMIN-PAGES.md` | The rules for making an admin page easy |

Variables: `LAB_TOOLS` (this folder), `LAB_ROOT` (a big, fast folder), `LAB_USER_HOME` (home of an ordinary user `hnmo`),
`LAB_PASSWORD` (any test password, 12 characters or more), `LAB_DB_PASSWORD`, `DOTNET_ROOT`.
`HNMO_DEVELOPER_HUB=off` is set everywhere. Before a build beside a run with several seasons: wait, the memory is not enough.
