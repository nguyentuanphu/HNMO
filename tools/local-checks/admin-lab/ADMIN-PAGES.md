# Making HNMO's admin pages easy (i413) - rules for a page worker

Goal (the owner's words, in short): a host is no programmer. Nobody knows what "NPC number 546", "item group 14" or "buff id" means.
Things which have a name are chosen by name with a picture. Rewards are pictures with an amount. One clear switch per feature.
No sideways scrolling and no cut texts, wide (1366) and phone (390). A sentence says in plain words what the settings do now and changes while
the host edits. All fields stay visible and well grouped: NO split into "Basic" and "Advanced".

Look at these finished pages first and copy their way (server/src/Web/AdminPanel/Pages): MissionsRewards.razor(.cs), WorldBossesRankings.razor(.cs), S6Events.razor, OnboardingStarterKit.razor; tests in server/tests/HNMO.Web.Tests/Pages/*PageTests.cs.
Shared parts (use them, extend them, never build a second one): Components/EasyForm/{EventCard,EditRow,SaveBar,AmountField,LookupNumberField? (Web/Shared),DailyTimesField,DaysField,ZoneField,CoinField,CoinSteps,SpotsField,RewardFields,MapsField}.razor, EventText.cs (L("en","vi"), Amount, Times, Days…), GameWords.cs (names, reward sentences),
Components/Missions/RewardEditor.razor, Web/Shared GamePicture / LookupNumberField (Kind Item/Monster/Map/Skill, Filter, SpecialNumber/SpecialText for "any"/"none"), styles in Web/Shared/wwwroot/css/forms.css.
On phones every table already becomes a list of boxes (js/phone-tables.js); wide tables of settings that need sideways scrolling become EditRow lists.

Hard rules
- Saved values keep their exact format: a test must save settings which hold things this season doesn't have (e.g. monster 9999) after changing one other value and compare the whole JSON. Unknown numbers are shown as "unknown" and never changed silently.
- Never touch permission checks, saving logic (Apply/ChangeAsync), game logic or workflow files. If a fault is there, report it in your final answer.
- Every text English AND Vietnamese (natural Vietnamese for a host). No emoji. Only pictures of the game which exist already. Never name the original game, its publisher or base projects; call everything HNMO. No text may link to GitHub.
- Every <button> needs a title. In Razor `for` loops copy the loop variable. Keep each file's line endings (CRLF or LF: check with `file`; Python newline='').
- Real amounts, minutes, percentages, levels stay numbers. All four seasons: Season 6.3, Season 9, Arena, Classic 0.97d.
- Comments in code: short, plain English, only where needed. No model names.
- Don't start other agents. Don't push. Don't use bare `git stash`. Don't delete anything you didn't create. Never write passwords, keys, IPs or local paths into the repository.

Tools: `$LAB_TOOLS/lab <n> …` (n is your number, folder $LAB_ROOT/a<n>):
 build | start s6 (panel on port 5000 in your own network; s9 also works) | stop | test "FullyQualifiedName~X|FullyQualifiedName~EveryAdminPageHelp"
 | sweep s6 en|vi <outdir> /route,/route   (wide+phone pictures + list of scrolling/cut parts/errors) | open s6 /route out.jpg 1366 "<css to click>"… | node <script.mjs> (playwright; put scripts next to $LAB_TOOLS/mjs/two-try.mjs, which shows a real change+save+reopen) | sql "…"
Before-pictures of Season 6.3: $LAB_ROOT/demo/before-s6/<route>-wide.jpg and -phone.jpg; found faults: $LAB_TOOLS/before-s6.txt.
The machine has 4 cores and 16 GB shared by three workers: never build or test outside `lab`, one thing at a time, build only after a batch of changes.

For each page: read it whole, correct everything in one go, build, LOOK at the pictures (Read the jpg) wide EN and phone VI, fix, one real save + reopen, tests (existing ones adapted without losing what they prove, plus the "saving keeps everything" test).
Commit per group of 1-3 pages on your local branch, with before/after jpgs (`docs/admin-pages-109/<name>-{before,after,phone-vi}.jpg`, 1000 px wide / 390 px, quality 62, PIL). Commit messages: "Admin: …", then a blank line and
Co-Authored-By: Claude Opus 5.6 <noreply@anthropic.com>
Claude-Session: https://claude.ai/code/session_01ARvCQA9fnYD4q7q6oiH898
Final answer: per page what changed, commit, tests passed/failed, what was not tested, faults found.
