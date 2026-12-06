# S9 theme alignment audit (worktree HNMO-s9art, branch claude/s9-art)

Checked 4 Dec 2026 on the real client against the local QA package (127.0.0.1:44516, testgm / testgmDw, Lorencia).
Resolutions: 1024x768 and 1600x900. Screenshot series: `A*` = before (HEAD 614555248, 1024), `C*`/`D*` = after the
first alignment round (1024 / 1600), `E*` = after the second round (1024: `E2`-`E5`, `E40`-`E42`; 1600: `E-wide*`,
`E50`, `E70`, `E71`; 2x crops: `E60-before/after-char-top-2x.png`, `E61-before/after-hud-slots-2x.png`,
`E62-wide-char-top-2x.png`, `E63-wide-hud-slots-2x.png`).

Commits (local; the first four were pushed to PR #509 by the coordinator as 070863232, b686705f0, fd431d54a, bafeadc16):

- 070863232 textures scaled back from their power-of-two DDS instead of cropped (root cause of most art offsets)
- b686705f0 words set in their S9 text field's box, font size and alignment
- fd431d54a S9 windows take their slot in the dock (no overlap with docked windows, fit above the HUD)
- bafeadc16 window titles in their S9 title bars
- 6f9ec31a0 one-line texts shrink to their S9 field; the level line spans its row (small level box left out)
- 71029afb6 HP orb green while poisoned (pbHPToxic); EXP bar from pbEXP
- b40e39e11 chat bar and skill list drawn from the S9 frames
- 56954c43b character summary lines each in their own S9 row; HUD slot icons in their slots

Windows drawn from S9 frames: Character, Inventory, NPC shop, Storage, main HUD, chat bar, skill list. Everything
else is modern's art under s9 (the theme inherits modern) and was checked for overlap/clipping only.

| Window | Res | Status | Details | Screenshots |
|---|---|---|---|---|
| Main HUD: orbs, SD/AG bars, readouts | 1024 / 1600 | FIXED (070863232, b686705f0) | Orbs, bars and readouts on their S9 fields. | A2 / E2-hud, E-wide2-hud |
| Main HUD: Q/W/E/R potions, current skill, skill row 1-5 | 1024 / 1600 | FIXED (56954c43b) | Current skill and skill icons fill the S9 slot's 25x35 icon box; potions centred in their 31 px slots; modern's duplicate Q/W/E/R and 1-5 marks removed (the S9 bar draws its own). | E61-before/after-hud-slots-2x, E63-wide-hud-slots-2x |
| Main HUD: EXP bar | 1024 / 1600 | FIXED (71029afb6) | Fills from pbEXP's own green bar over the cover's track. | E2-hud, E-wide2-hud |
| Main HUD: poisoned HP orb | - | FIXED, NOT SEEN | pbHPToxic's green liquid shows instead of red while `poisoned`; built and laid out, but the hero was never poisoned in the QA run. | |
| Character | 1024 / 1600 | FIXED (b686705f0, 6f9ec31a0, 56954c43b) | Level line across its row (the small level box is left out: HNMO's line is one string); EXP and the two reset-fruit lines each in their own third of the EXP field (11 px), no overlap; "Point: 20000" in its box clear of the STR panel; Pet/Master buttons beside it now show P/M. | E60-before/after-char-top-2x, E62-wide-char-top-2x, E4, E-wide4 |
| Inventory | 1024 / 1600 | FIXED (070863232, b686705f0, bafeadc16, 6f9ec31a0) | Grid 8x8 under the items; equipment boxes under the items; Zen whole; title centred; repair/shop/expand show their glyphs. Remaining: "[Socket option]" / "[Set option]" are shrunk to the 7 px minimum and still just touch each other (HNMO's strings are longer than S9's button captions). | E3, E-wide3 |
| Character + Inventory together | 1024 / 1600 | FIXED (fd431d54a) | Side by side at the right edge, no overlap, above the HUD. | E5, E-wide5 |
| Storage | 1024 / 1600 | FIXED (fd431d54a, bafeadc16) | Beside the inventory, title in the bar. | C30-storage, E71-wide-storage |
| NPC shop | 1024 / 1600 | OK | Title in bar, grid under items, tax line on its field. | C31-npc-shop, E70-wide-npc-shop |
| Chat bar | 1024 / 1600 | FIXED (b40e39e11) | S9 buttons with up/over/down and lit (selected) looks, localized short labels shrunk to fit, fields on the S9 text bars, at the canvas scale in the chat stack. | E40-chat |
| Chat log | 1024 / 1600 | OK (modern art) | Not drawn from S9 (its S9 art is a translucent black panel much like modern's). | E41-chat-frame |
| Skill list popup | 1024 | FIXED (b40e39e11) | S9 two-row tray under the grid, cells at the S9 slot places; a 21st+ skill goes to rows above the tray. | E42-skill-list |
| Friends (F) | 1024 / 1600 | OK (modern art) | Free-moving window, opens over the dock (as in modern). | C10, D10 |
| Quest (T) | 1024 / 1600 | FIXED (fd431d54a) | Docked beside the character window. Modern's "Change Castle/Temple" tab label is wider than its tab (modern too). | C11, D11 |
| Party (P), Guild (G), Window menu (U), Command (D), Chat commands (J), Move (M), Cash shop (X), MU Helper (Z), System menu (Esc), Options | 1024 / 1600 | OK (modern art) | | C12-C23, D12-D22 |
| Master skill tree (A) | 1024 / 1600 | OK (modern art) | Full-screen panel; HUD stays over its bottom edge (modern too). | C14, D14 |
| Gens (B) | - | NOT CHECKED | Character has no gens. | C20, D20 |
| Buff strip, minimap/map name box | 1024 / 1600 | OK (modern art) | | E2, E-wide2 |
| Login / server select | 1024 / 1600 | OK (legacy/modern art) | Not themed by s9 (it applies after the S9 server is chosen). | tmp-e0, tmp-e1, tmp-d1 |
| Character select | - | NOT CHECKED | Not themed by s9; no screenshot. | |
| Trade, Personal shop, Chaos machine, Pet, Help, death / confirm / message boxes | - | NOT CHECKED | Need a second player, another map's NPC, a pet or dying; the only safe confirm found (Exit / Switch character) would end the session the other agent also needed. All are modern art under s9. | |

## Owner review round 3 (16 items, 4 Dec 2026)

Commits: 3a7c7d30d (S9 layout features: fronts, captions, static bindings, half-pixel boxes, part unions, fit
retry), 43283a730 (theme data), 1a700975f (test name), 67f810b97 (equipped items fit their slots),
db2327817 (bar frame range in front; fit floor in document units), plus 64439323d (ChildPaths test). Full CTest on 64439323d: 2641/2641 passed. Positions were
compared numerically with a render of the S9 frames' own first-frame art (canvas 1024x768).

Verified in game on the restarted QA package (testgmDw, Lorencia) at 1024x768 (`H2-hud`, `H5-char+inv`,
`H30-storage`, `H40-chat`) and 1600x900 (`H-wide2-hud`, `H-wide5-char+inv`, `H-wide30-storage`,
`H-wide40-chat`). Send-ready 2x crops: before `F-before-{hud,inventory,character,storage}-{1024,1600}.png`,
after `F-after-{hud,inventory,character,storage,chat}-{1024,1600}.png`.

| # | Item | Status | Details |
|---|---|---|---|
| 1 | Inventory: wings over the border; slots vs item art | FIXED (67f810b97, 43283a730), verified | Each equipped item is scaled to fit its S9 slot (SlotFitScale against the bag's pitch); wings sit inside their 89x52 box, weapons in 52x78. The live items are drawn in the inner panels only. Slot rectangles match the S9 frame. |
| 2 | "[Socket option][Set option]" overlap; tofu on the third button | FIXED (3a7c7d30d, 43283a730, db2327817), verified | Labels shrink into their buttons (the fit's floor was ~11 px in windows, now 7 px) and are clipped; the third button reads "Repair". At 7 px the two option labels are small but separate. |
| 3 | Bag grid: dark extra column, not centred | FIXED (3a7c7d30d), verified | Half-pixel boxes: the grid is 208 px, eight columns, tints and counts under their items (also the storage grid). |
| 4 | Zen row buttons "▣" "+" | FIXED (43283a730, db2327817), verified | "Open personal store", "Open Expanded Inventory", shrunk into the buttons. |
| 5 | "(Grand Master)" / server name faded | FIXED (43283a730), verified | Shown at full opacity in their boxes. |
| 6 | "+" overlaps the value boxes | AS IN S9 | Same as the S9 frame: box 716..803, button 780..801 at its right end; the value text ends at 779. |
| 7 | Empty box row at the bottom of Character | FIXED (43283a730), verified | The Dark Lord's command row panel and box are drawn only for a Dark Lord. |
| 8 | Storage: tiny ZEN, red fee label, glyph buttons | FIXED (43283a730), verified | "ZEN" at its field size, "Storage fee" in the field colour on its row, "Deposit", "Withdraw", "Warehouse Lock/Unlock" on the buttons. |
| 9 | Storage mode: inventory buttons; dark column | FIXED (grid) / AS HNMO (buttons) | Grid fixed by #3. Repair and personal store hide while storage is open by HNMO's rule; "Open Expanded Inventory" stays. |
| 10 | Round icons by the orbs cut | FIXED z-order (43283a730, db2327817), verified | Positions are the S9 frame's (y 720..758). The bar's frame now lies over the orbs and every part the player draws after it (letters, 1-5, S mark, arrow, the green quest button) lies over the frame, as in the reference render. |
| 11 | Orbs' bottoms cut | FIXED (43283a730), verified | No circle clip; the frame's housings frame the orbs as in S9. |
| 12 | EXP bar full width; "%" box | FIXED (43283a730), verified / AS IN S9 | The EXP cover lies over the bar (segments show through it); the "%" box is S9 art (btnClearEXP). |
| 13 | Tiny "12"; floating 1-5; detached ">" | AS IN S9, verified | qtyFld's 10 px font; 1-5, "S" and ">" are S9 art at the S9 places and now drawn in front of the frame, matching the reference render. |
| 14 | "28" box top-left | NOT S9 | HNMO's buff strip (buff 28 active, icon missing); the same in every theme. |
| 15 | Dark box left of the chat input | AS IN S9 | The whisper-target field (tiWhisperID's text bar). |
| 16 | "Unknown monster 584" over the map name | NOT S9 UI | A world name label from the S9 realm's name table (Data_S9 agent's area). Not seen in this run's shots. |
## Owner follow-up (Point box, grid item size)

Commits (on top of the rebased ab2d3d1d5): 99bd2e28c (level-up point split), 5d878662e (item models kept inside their
cells by measurement). Shots: 1024 `J5-char+inv`, `J30-storage`; 1600 `J-wide5-char+inv`, `J-wide30-storage`.
Send-ready 2x crops: before `F2-before-{point,storage-grid}-{1024,1600}.png`, after
`F2-after-{point,storage-grid}-{1024,1600}.png`.

| Item | Status | Details |
|---|---|---|
| "Point: 20000" over the value box's edge | FIXED (99bd2e28c), verified | The label ("Point") sits on the S9 label field tfPoint (677..718) and the number on tfPointNum (723..791) inside the value box @79 (720..795), like the STR/AGI values. The label keeps its translation (split from the same formatted text). |
| Tall items spilling below their cells (storage row 3) | FIXED (5d878662e), verified | The items are Devil's Invitation +7, item group 14 number 19: 1 x 1 in the item table, and the server's placement and the occupied tint agree (one cell each, eight in a row). Their model is taller than a cell at its display scale. Each item model is now measured on the screen once per box size and drawn smaller / moved to lie inside its w x h cells; the same for the paperdoll slots (wings inside their box). Applies to every grid window (bag, storage, shop, trade, chaos machine, personal shops) in the s9 theme; legacy and modern unchanged. |
| Inventory bag | Checked, verified | Same fit; potions and jewels inside their cells. |