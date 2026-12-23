# Self-drawn windows and pictures in the desktop client (24 December 2026)

This list names every window of the desktop client that still draws something of our own instead of the game's own
picture. Fixed so far: the Season 9 character screen (section 1) and the HNMO
windows (sections 2a and 2b), the 25 windows of section 3 and 51 of the 52 windows of section 4.

**How the pictures were made.** The desktop client was not running: it cannot run on the machine this was made on. The
pictures are drawn from the window's own files (RML and RCSS) and the art files with `client/tools/rml_preview.py`, a
browser and made-up words ("Title", "Text", 12). So they show the frames, colours and buttons, not real contents, and
positions that the game sets while it runs can be off. Windows of section 3 stand on a Season 9 frame in the game;
**the preview cannot draw that frame**, the pictures show only our own part.

**Where the files are.** Paths are under `client/src/bin/Data/Interface/RmlUi/`. "6.3 art" are picture files in
`client/src/bin/Data/Interface/`, "Season 9 frame" are files in `client/src/bin/Data_S9/Interface/GFx/`. A Season 9
frame is named by its file name; whether each part of it fits our window was not checked.

**No picture file of our own is in the game data.** Every image in `client/src/bin/Data` and `client/src/bin/Data_S9`
came in with the game data commits (13 and 14 November, 4 December). Everything self-drawn is drawn by style sheets, except
the program's icon (`client/src/bin/HNMOIcon.png`, `HNMOIcon1024.png`, `icon1.ico`, `icon2.ico`).

## Summary

| Group | Windows | Has an original in the data |
| --- | --- | --- |
| HNMO windows whose style sheet did not load (2a): fixed | 18 | only frame and buttons |
| HNMO windows with our own rows (2b): fixed | 7 | only frame and buttons |
| Season 9 windows on the right frame, inside ours (3): fixed | 25 | yes |
| Season 9 windows fully our own (4): 51 fixed, one left | 52 | 51 yes, the rest no picture found |
| Flat parts in Season 6.3, Arena and Classic (5) | 12 | mostly no: flat in the game too |

## 1. Season 9 character screen: fixed

| Part | Before (our own) | Now (the game's picture) |
| --- | --- | --- |
| Create, Menu, Connect, Delete | gradient buttons with text symbols | `op1_b_all.tga`, with the corner ornament `deco.tga` |
| Create dialog | drawn panels and buttons | `cha_id.tga` (name row), `cha_bt.tga` (classes), `op1_b_all.tga` (OK, Cancel) |
| Name plates over the characters | drawn box | `character_ex.tga` |
| Message box (delete a character) | drawn frame, field and buttons | `message_back.tga`, `delete_secret_number.tga`, `op1_b_all.tga` |
| Menu of this screen and of the login screen | drawn frame and buttons | `op1_back1.tga`, `op1_back2.tga`, `op1_stone.jpg`, `op1_b_all.tga` |
| Message from the server | drawn box | `server_ex01.tga`, `server_ex02.jpg`, `server_ex03.tga` |

Before:

![Before](self-drawn-windows-2026-12-24/character-screen-before.jpg)

After:

![After](self-drawn-windows-2026-12-24/character-screen-after.jpg)

After, with long Vietnamese words to test the space (the game makes a label smaller until it fits, the preview does not):

![After, long words](self-drawn-windows-2026-12-24/character-screen-after-long-labels.jpg)

Still flat on this screen, because the game data has no picture for it (the 6.3 sheets fill them flat too): the backing of
the attributes and of the class description in the create dialog, the dark layer behind a dialog, and the strip and yellow
message for a blocked account. The Options window opened from the menu is in section 3.

Season 6.3, Arena and Classic did not have this fault: their themes (`legacy` and `classic`) already use the game's pictures on
this screen. The self-drawn look comes from the theme `modern`, on which the Season 9 theme is built: a window without a
Season 9 sheet falls back to it.

## 2. HNMO's own windows (all seasons)

These windows are new in HNMO, so the game data has no original of the window itself. The message box frame
(`newui_msgbox_*`) and buttons (`newui_btn_empty*`) of the game can carry them.

### 2a. The style sheet did not load: fixed

The 18 windows: Arena, Bug report, Safe trade (escrow), Gift box, Guide, Jewel bank, Leftovers (items kept for the player), Lucky number, Market, Marriage, Mount chain, News, Party options, Season plan, HNMO settings, Event timetable, Ultimate Auto Play bar, VIP.

**Cause.** 34 theme sheets took their look from another sheet with `@import`. The client's interface engine does not know
that rule ("Invalid at-rule identifier 'import'"): it dropped it and the rule after it, so the window had no frame, no
width and no font, and without a font the engine draws no text either. This was confirmed in the engine's source
and by running it. The Guide's sheet did load, but wrote its background as `0.94`, which the engine reads as 0.94 of
255, so it was invisible.

**Now.** 17 windows share one template, `themes/legacy/hnmo_window.rml`, with one sheet. The copy in `themes/modern`
links the same sheet, so the windows look the same in Season 6.3, Season 9, Arena and Classic. The 34 sheets and the
Guide's own are gone. The Ultimate Auto Play bar has its own small template and sheet, also in the web game.

| Part | The game's picture |
| --- | --- |
| Frame and stone back | `newui_msgbox_top.tga`, `_middle.tga`, `_bottom.tga`, `newui_msgbox_back.jpg` |
| Title bar | `newui_Message_03.tga` |
| Buttons | `newui_btn_empty_very_small.tga` |
| Close button | `newui_exit_00.tga` |
| Text field, back of the Auto Play bar | `newui_guildmakeeditbox.tga` |
| Line between rows | `newui_separate_Line.jpg` |
| Chosen VIP package | `newui_option_check.tga` |
| Scrollbar | the one of the game's other windows (`themes/legacy/base.rcss`) |

Also corrected: the Vietnamese words of these windows had no accents, and the Guide's title had a fixed game name.

**How the pictures were made.** Not with the preview of the other sections: the client's own interface engine laid out and
drew the real files with made-up contents. The desktop client itself was not running.

Before, English (nothing but the Guide's border shows):

![Before](self-drawn-windows-2026-12-24/hnmo-frames-before.jpg)

After, Season 6.3 look, English:

![After, English](self-drawn-windows-2026-12-24/hnmo-frames-after-en.jpg)

After, Season 9 look, Vietnamese:

![After, Vietnamese](self-drawn-windows-2026-12-24/hnmo-frames-after-vi.jpg)

After, at 640x360 and 1920x1080, in the four looks:

![After, other sizes](self-drawn-windows-2026-12-24/hnmo-frames-sizes.jpg)

Ultimate Auto Play bar, desktop and web, before and after:

![Auto Play bar](self-drawn-windows-2026-12-24/hnmo-autoplay-bar.jpg)

### 2b. Framed, with our own rows inside: fixed

The 7 windows: Community, Gift code, Guild level, Missions, New-player guide, Top races, World bosses.

**Cause.** In the client's interface engine these windows showed their frame, but no text, and white boxes for buttons.
Their styles stood inside the document, where `token(...)` is not replaced (so there was no font) and the button picture's
path pointed to the wrong folder. The rows, borders and bars were our own drawing.

**Now.** They use the shared template of 2a and its sheet, in all seasons and in the web game. Besides the pictures of 2a:

| Part | The game's picture |
| --- | --- |
| Progress bar and its filling | `Newui_Pet_Lifebar01.jpg`, `Double_bar(Y).jpg` |
| Tabs of the missions window | `newui_guild_tab04.tga` |
| Days of the login calendar; the golden one is a claimed day | `newui_skillbox.jpg`, `newui_skillbox2.jpg` |

Also corrected: each window has the game's close button; a long list no longer makes a window higher than the screen, on
the desktop or in the web game; on a phone held upright the guide's buttons stay inside its frame. The desktop windows
now have a title, and the guild level window shows the guild's name, level and experience: the desktop had no value for them.

**Left.** The desktop fills only a part of what the web game shows in these windows (for example the login calendar and
the Discord and Zalo parts stay hidden). That is missing program code, not drawing.

Before, English:

![Before](self-drawn-windows-2026-12-24/hnmo-rows-before.jpg)

After, Season 6.3 look, English:

![After, English](self-drawn-windows-2026-12-24/hnmo-rows-after-en.jpg)

After, Season 9 look, Vietnamese:

![After, Vietnamese](self-drawn-windows-2026-12-24/hnmo-rows-after-vi.jpg)

After, at 640x360 and 1920x1080:

![After, other sizes](self-drawn-windows-2026-12-24/hnmo-rows-sizes.jpg)

In the web game, Vietnamese, and the guide on a phone:

![Web game](self-drawn-windows-2026-12-24/hnmo-rows-web.jpg)

### 2c. How the windows open: web game and desktop

A list for later; nothing of it is built. Numbers alone are lines of `client/web/src/main.ts`, `ui/...` is under
`client/web/src/`, and desktop files are under `client/src/source/`. "Phone menu" is the menu of the phone layout; most of
the entries are also in the older touch menu (`ui/touchControls.ts:27`).

| Window | Web game | Desktop today | The web's key on the desktop |
| --- | --- | --- | --- |
| Arena | Alt+A (3198); the Arena Herald NPC (`ui/arenaWindow.ts:319`); phone menu (`ui/mobileHud.ts:361`) | nothing | **Alt+A is taken**: A opens the master level window and does not look at Alt (`HotKey.cpp:298`) |
| Bug report | Alt+B (3211, `ui/bugReportWindow.ts:127`); button in the top bar (`ui/bugReportWindow.ts:140`); phone menu (`ui/mobileHud.ts:372`) | nothing | **Alt+B is taken**: B opens Gens and does not look at Alt (`HotKey.cpp:418`) |
| Safe trade (escrow) | Shift+F6 (3170); `/contract`, when the server answers with it (`ui/escrowWindow.ts:376`); phone menu (`ui/mobileHud.ts:347`) | nothing | **F6 is taken**: it hides the friend and letter windows (`SocialWindowManager.cpp:302`) |
| Gift box | Alt+M (3261); phone menu (`ui/mobileHud.ts:342`) | nothing | **Alt+M is taken**: M opens the move list and does not look at Alt (`HotKey.cpp:348`) |
| Guide | F1 (3888); window menu, Help (3813); the "i" button (`ui/guide.ts:18`); phone menu (`ui/mobileHud.ts:369`). It is a web page there, not this window | nothing | **F1 is taken**: the game's own help (`HotKey.cpp:331`) |
| Jewel bank | F7 (3273); phone menu (`ui/mobileHud.ts:348`) | nothing | F7 is free (Shift+F7 only in builds with the debug console, `muConsoleDebug.cpp:95`) |
| Leftovers | F10 (3059); by itself when the server sends its state (`ui/leftoversWindow.ts:137`); phone menu (`ui/mobileHud.ts:349`) | nothing | **F10 is taken**: camera zoom lock (`Winmain.cpp:742`, `:1522`) |
| Lucky number | L (3099); phone menu (`ui/mobileHud.ts:357`) | nothing | L is free, except while the inventory or a shop is open: repair (`MyInventory.cpp:754`, `NPCShop.cpp:231`). Alt+L is Season 9 matching (`HotKey.cpp:49`) |
| Market | F6 (3124); phone menu (`ui/mobileHud.ts:346`) | nothing | **F6 is taken**: it hides the friend and letter windows (`SocialWindowManager.cpp:302`) |
| Marriage | Shift+M (3112); phone menu (`ui/mobileHud.ts:341`) | nothing | **Shift+M is taken**: M opens the move list and does not look at Shift (`HotKey.cpp:348`) |
| Mount chain | Shift+U (3068); phone menu (`ui/mobileHud.ts:332`) | nothing | **Shift+U is taken**: U opens the window menu and does not look at Shift (`HotKey.cpp:320`) |
| News | no window: a panel on the login screen (4565, `ui/newsPanel.ts:119`) and lines in the chat (3609) | nothing | no key |
| Party options | a button beside the open party window, P (3629, `ui/partyOptionsWindow.ts:73`) | nothing | no key of its own; P opens the party window on the desktop too |
| Season plan | F8 (3049); phone menu (`ui/mobileHud.ts:360`) | nothing | **F8 is taken**: health bars over monsters (`NameWindow.cpp:136`) |
| HNMO settings (sound, music) | no window of its own: the Options window has them: O (`ui/settingsWindow.ts:263`), Esc menu (3806), gear button (`ui/settingsWindow.ts:258`) | nothing; the Options window is there (Esc menu) | no key needed |
| Event timetable | H (3086); from the guide page (`ui/guide.ts:28`); phone menu (`ui/mobileHud.ts:355`) | nothing | H is free, except in an open vault: its extension (`StorageInventory.cpp:445`) |
| Ultimate Auto Play bar | by itself, when the server allows it and the player has it on (`ui/ultimateAutoPlayWindow.ts:130`); its settings: Alt+Z (3510) | the same rule (`UltimateAutoPlayWindow.cpp:63`) | Alt+Z opens the helper settings, as Z does (`HotKey.cpp:439`) |
| VIP | Alt+U (3245); phone menu (`ui/mobileHud.ts:352`) | Alt+U (`HotKey.cpp:311`), not in Classic | the same key |
| Community rewards | K, with the inventory closed (3385); phone menu (`ui/mobileHud.ts:339`) | nothing | K is free with the inventory closed; with it open, K is the extra bag (`MyInventory.cpp:785`), as in the web. Alt+K is the Gremory Case (`HotKey.cpp:47`) |
| Gift codes | `/code` without a code (3742, `ui/giftCodesWindow.ts:143`); button in the community window (`ui/communityWindow.ts:111`); phone menu (`ui/mobileHud.ts:351`) | nothing | no key |
| Guild levels | with the guild window, G (3760) | nothing | no key of its own; G opens the guild window on the desktop too |
| Missions | J (3025); phone menu (`ui/mobileHud.ts:326`) | only a button in the Guide (`HnmoGroup2Windows.cpp:387`), which nothing opens | **J is taken**: the list of chat commands (`HotKey.cpp:337`). The web moved that list to Shift+J (3693) |
| New player path | Y (3503); by itself the first time (`ui/onboardingWindow.ts:204`) and then a small button (`:123`); from the guide page (`ui/guide.ts:23`); phone menu (`ui/mobileHud.ts:370`) | only a button in the Guide (`HnmoGroup2Windows.cpp:383`), which nothing opens | Y is free |
| Top races | F9 (3400); phone menu (`ui/mobileHud.ts:358`) | nothing | **F9 is taken**: next camera (`CameraUtility.cpp:34`) |
| World bosses | N (3072); phone menu (`ui/mobileHud.ts:356`) | nothing | N is free. Alt+N is the Muun window (`HotKey.cpp:269`) |

**Free on the desktop with the web's key:** F7, H, K, L, N and Y. L, H and K have another meaning only while the inventory, a
shop or the vault is open; the web avoids this for K only.

**Taken:** A, B, M and U ignore Alt and Shift, so Alt+A, Alt+B, Alt+M, Shift+M and Shift+U would work if these new
combinations are checked before the plain letter, as Alt+U already is. F1, F6, F8, F9, F10 and J have a real function of their
own today; for these windows a key must be chosen, or rows in the window menu (U), which needs no key.

**The market NPC opens nothing in the web game** (read in the code, not tried): the window waits for the answer "Open"
(`ui/marketWindow.ts:197`), but the server sends the market's state without it when the player talks to the NPC
(`MarketPlugIn.cs:177`).

**Two windows on one key in the web game** (read in the code, not tried): Shift+M also opens the move list (2876), Shift+U
also the top-up rewards (3427), Shift+J also the missions (3025), and U opens the top-up rewards and the window menu (3427, 3891).

## 3. Season 9: the frame is the game's, the inside is still ours

These 25 windows stood on their Season 9 frame, but the buttons, rows, tabs, bars and fields inside came from the theme
`modern` and mostly sat on the wrong spot. They now get the game's pictures on the frame's own places
(`themes/s9/s9_windows.rcss`, `themes/s9/theme.ini`; test `client/tests/ui/test_s9_window_parts.cpp`). The words grow and
shrink with the frame, so they stay inside at every screen size; on a phone-size screen they are small, as in the other
Season 9 windows.

### Done

Player commands, Party, Move map list, Quick commands on a player, Duel score:

![](self-drawn-windows-2026-12-24/s9-parts-a.jpg)

My quests, NPC conversation, Quest progress, Create a guild, Guild:

![](self-drawn-windows-2026-12-24/s9-parts-b.jpg)

Extra bag, Blood Castle entry, Empire Guardian entry, Watch a duel, Golden Archer, Castle gate keeper:

![](self-drawn-windows-2026-12-24/s9-parts-c.jpg)

Muun pets, Pentagram, Gremory Case, Event bag (cards), Party matching, Search personal shops:

![](self-drawn-windows-2026-12-24/s9-parts-d.jpg)

Options, Helper settings, Friends, Letters (drawn by the client's own interface engine with made-up contents; the white
patches under "Before" are gradients that the drawing tool cannot show):

![](self-drawn-windows-2026-12-24/s9-parts-e.jpg)

### Where the data has no picture, or HNMO differs

- Duel score: Season 9's `Duel` frame is the dialog that asks for a duel; the data has no Season 9 score panel. The window uses
  the game's own score picture (`newui_Figure_ground.tga`) instead.
- Party: Season 9's box has no place for the map and the position; they stand under the box. The health number stands on the
  row where Season 9 has the mana bar.
- Move list: Season 9's second button opens a map; HNMO has no such map, so only Close is there.
- My quests: HNMO shows a quest's words, conditions and rewards in one list, so there is one box and not three.
- Guild: HNMO has three tabs (the rival guild is a line of the first), Season 9 has four.
- The 110 x 30 button has no picture for "pointed at" in the data; the 70 x 30 one is stretched.
- Extra bag: HNMO's pages do not run out, so Season 9's hourglasses are gone. A page not bought yet shows the game's lock.
- Empire Guardian entry: Season 9 has no Close button there; HNMO's second button uses the same picture as Enter.
- Gate keeper: Season 9 has one page, for the lord. A guest or a member sees the plain frame with the question.
- **Muun, pentagram, party matching, shop search**: S9 shows these as slots, circles or tables. HNMO lists them as rows, so the S9 slots are hidden and the rows stand in S9's boxes with S9's buttons.
- **Event inventory**: it stood on the event bag's frame, but what it plays is the card game. It now has the card game's frame, its card places and S9's cards. The hand is red, blue or yellow by tinting S9's card pictures. The event bag itself is not on the server yet; the text says so.
- **Event inventory, all looks**: buttons that are not available now look so. The document set an attribute that no style sheet used.
- **Options**: Season 9's `Option` is one page of 310 x 415. HNMO has five pages, so they scroll in S9's plain window (the one of
  `SnsWindow`), with S9's buttons, switches and bars.
- **Helper settings**: HNMO has six sections in one list, S9 three pages. The list scrolls in S9's window; S9's pages are hidden.
- **Friends and letters**: S9's window has one size, so the full-height button and the corner for resizing are gone in Season 9.

### How it is done, for the windows of section 4

1. Add the window and its parts to `Windows()` in `client/tests/ui/test_s9_window_parts.cpp` and see it fail.
2. In `themes/s9/theme.ini`: `[S9Static <window>.rml]` lets the words follow the frame's size, `[S9Hidden]` takes away frame
   parts HNMO does not use, `[S9Anchors <window>.rml]` puts an element on a frame part.
3. In `themes/s9/s9_windows.rcss`: the button's selector goes into the list of its picture size at the top, the rest into a
   block of its own under `.s9w-<window>`. The web game cannot read `s9tex://`, so such pictures stay in this file.

**Not tried yet:** these windows in the running desktop client, and Options on the login and character screens.

## 4. Season 9: fully our own drawing

The Season 9 theme had no sheet for these, so all of the frame, buttons and fields were drawn by us. In Season 6.3,
Arena and Classic the same windows use the game's pictures ("6.3 art"), unless section 5 names them.

**Now 51 of the 52 look as in Season 6.3** (`[Looks]` in `themes/s9/theme.ini`): the game's 6.3 frame, buttons and
scrollbars, which are in the Season 9 data too (test: `client/tests/ui/test_s9_window_parts.cpp`, every picture is looked
up there). Parts that are flat in 6.3 (section 5) are flat here too. The one left is the start screen, which belongs to
the look "Modern" only. The pictures in the table show the windows **before**.

After (the client's own interface engine, made-up contents):

![](self-drawn-windows-2026-12-24/s9-looks-a.jpg)

![](self-drawn-windows-2026-12-24/s9-looks-b.jpg)

White patches are places of live 3D pictures or of a picture the game names while it runs, which the drawing tool does
not have. The red rows of the Illusion Temple are the original's mark for the player's own row; the made-up contents mark
every row.

**Not the closest original yet:** where the table names a "Season 9 frame", Season 9 has a window of its own. Those windows
show the 6.3 one for now. **Not tried:** any of the 51 in the running client, above all the parts that are always on
screen beside the Season 9 main bar (chat, party, buffs, durability, helper bar).

| Window | Where the player sees it | Drawn by | Original in the data | Picture |
| --- | --- | --- | --- | --- |
| Battle Soccer score | during Battle Soccer | `themes/modern/battle_soccer_score.rcss` | yes. 6.3 art: `newui_Figure_ground.tga` | ![](self-drawn-windows-2026-12-24/s9-battle-soccer-score.jpg) |
| Blood Castle timer | inside Blood Castle | `themes/modern/event_timer.rcss` | yes. 6.3 art: `newui_Figure_blood.tga`; Season 9 frame: `EventMapProgressInfo`, `EventInfo` | ![](self-drawn-windows-2026-12-24/s9-blood-castle-time.jpg) |
| Active buffs | top of the screen | `themes/modern/buff_strip.rcss` | yes. 6.3 art: `newui_statusicon.jpg`, `newui_statusicon2.jpg`; Season 9 frame: `BuffFrame` | none (the preview shows nothing without a running game) |
| Castle management | the castle senior NPC | `themes/modern/castle_window.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 22 more | ![](self-drawn-windows-2026-12-24/s9-castle-window.jpg) |
| Catapult | castle siege | `themes/modern/catapult.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 14 more | ![](self-drawn-windows-2026-12-24/s9-catapult.jpg) |
| Chaos Castle timer | inside Chaos Castle | `themes/modern/event_timer.rcss` | yes. 6.3 art: `newui_Figure_blood.tga`; Season 9 frame: `EventMapProgressInfo`, `EventInfo` | ![](self-drawn-windows-2026-12-24/s9-chaos-castle-time.jpg) |
| Chat command list | the J key | `themes/modern/chat_command.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 12 more | ![](self-drawn-windows-2026-12-24/s9-chat-command.jpg) |
| Chat log | bottom left, always | `themes/modern/chat_log.rcss` | yes. 6.3 art: `newui_Scrollbar_stretch.jpg`; Season 9 frame: `ChatWindow` | ![](self-drawn-windows-2026-12-24/s9-chat-log.jpg) |
| Friend chat room | from the friends window | `themes/modern/chat_room.rcss` | yes. 6.3 art: `newui_msgbox_top.tga`, `newui_msgbox_middle.tga`, `newui_msgbox_bottom.tga`, `newui_msgbox_back.jpg` and 4 more; Season 9 frame: `SnsWindow` | ![](self-drawn-windows-2026-12-24/s9-chat-room.jpg) |
| Credits | the login screen, "Credit" | `themes/modern/credit_win.rcss` | yes. 6.3 art: `cr_mu_lo.tga`, `deco.tga`, `message_close_b_all.tga`, `im1_1.jpg` and 15 more | ![](self-drawn-windows-2026-12-24/s9-credit-win.jpg) |
| Illusion Temple entry | the event NPC | `themes/modern/cursed_temple_enter.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_Message_03.tga`, `newui_msgbox_middle.tga`, `newui_msgbox_bottom.tga` and 2 more; Season 9 frame: `CursedTempleMatchMenu` | ![](self-drawn-windows-2026-12-24/s9-cursed-temple-enter.jpg) |
| Illusion Temple result | after the event | `themes/modern/cursed_temple_result.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_Message_03.tga`, `newui_msgbox_middle.tga`, `newui_msgbox_bottom.tga` and 4 more; Season 9 frame: `CursedTempleResult` | ![](self-drawn-windows-2026-12-24/s9-cursed-temple-result.jpg) |
| Devil Square entry | the event NPC | `themes/modern/devil_square_enter.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 12 more | ![](self-drawn-windows-2026-12-24/s9-devil-square-enter.jpg) |
| Doppelganger entry | the event NPC | `themes/modern/doppelganger_enter_rows.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 13 more | ![](self-drawn-windows-2026-12-24/s9-doppelganger-enter.jpg) |
| Doppelganger progress | inside the event | `themes/modern/doppelganger_frame.rcss` | yes. 6.3 art: `Double_back.tga`, `Double_Baricon04.tga`, `Double_Baricon01.tga`; Season 9 frame: `EventMapProgressInfo` | ![](self-drawn-windows-2026-12-24/s9-doppelganger-frame.jpg) |
| Watched duel, both health bars | watching a duel | `themes/modern/duel_watch_frame.rcss` | yes. 6.3 art: `menu_pk_01.jpg`, `menu_pk_02.jpg`, `menu_pk_03.jpg`, `menu_pk_bt02.tga` and 1 more; Season 9 frame: `Duel` | ![](self-drawn-windows-2026-12-24/s9-duel-watch-frame.jpg) |
| Watched duel, spectators | watching a duel | `themes/modern/duel_watch_spectators.rcss` | yes. 6.3 art: `Pk_box.tga`; Season 9 frame: `DuelWatch` | none (the preview shows nothing without a running game) |
| Empire Guardian timer | inside the event | `themes/modern/event_timer.rcss` | yes. 6.3 art: `newui_Figure_blood.tga`; Season 9 frame: `EventMapProgressInfo`, `EventInfo` | ![](self-drawn-windows-2026-12-24/s9-empire-guardian-timer.jpg) |
| Castle gate lever | castle siege | `themes/modern/gate_switch.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 14 more | ![](self-drawn-windows-2026-12-24/s9-gate-switch.jpg) |
| Menu dialogs (the Esc menu in the world, NPC choices) | the Esc key in the world, some NPCs | `themes/modern/generic_menu_dialog.rcss` | yes. 6.3 art: `newui_Message_Line.tga`, `newui_btn_empty.tga`, `newui_btn_empty_small.tga`; Season 9 frame: `SystemMenu`, `SelectMenu` | ![](self-drawn-windows-2026-12-24/s9-generic-menu-dialog.jpg) |
| Lena, coin registration | the event NPC | `themes/modern/gold_bowman_lena_rows.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 15 more; Season 9 frame: `GoldArcher` | ![](self-drawn-windows-2026-12-24/s9-gold-bowman-lena.jpg) |
| Castle guard, siege registration | the castle guard NPC | `themes/modern/guard_window.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 13 more | ![](self-drawn-windows-2026-12-24/s9-guard-window.jpg) |
| Countdown and helper time texts | over the world | `themes/modern/hud_status.rcss` | yes. Season 9 frame: `HeroPosition`, `ProgressFrame` | ![](self-drawn-windows-2026-12-24/s9-hud-status.jpg) |
| Cash shop, buy a package | the cash shop | `themes/modern/igs_buy_package.rcss` | yes. 6.3 art: `Ingame_Bt03.tga`, `Ingame_pack_back01.tga` | ![](self-drawn-windows-2026-12-24/s9-igs-buy-package.jpg) |
| Cash shop, choose a price | the cash shop | `themes/modern/igs_buy_select.rcss` | yes. 6.3 art: `Ingame_Bt03.tga`, `Ingame_pack_back03.tga` | ![](self-drawn-windows-2026-12-24/s9-igs-buy-select.jpg) |
| Cash shop, send a gift | the cash shop | `themes/modern/igs_send_gift.rcss` | yes. 6.3 art: `Ingame_Bt03.tga`, `ingame_gift_back01.tga`, `ingame_gift_icon.tga`, `ingame_gift_namebox.tga` | ![](self-drawn-windows-2026-12-24/s9-igs-send-gift.jpg) |
| Cash shop | the X key | `themes/modern/in_game_shop.rcss` | yes. 6.3 art: `Ingame_Bt03.tga`, `Ingame_shopback.jpg`, `Ingame_Tab_Up.tga`, `Ingame_Bt01.tga` and 14 more | ![](self-drawn-windows-2026-12-24/s9-in-game-shop.jpg) |
| Durability warnings and pet health | right side of the screen | `themes/modern/item_endurance.rcss` | yes. 6.3 art: `newui_Pet_Back.tga`, `newui_durable_boots.tga`, `newui_durable_cap.tga`, `newui_durable_gloves.tga` and 7 more; Season 9 frame: `EquipDurabilityInfo`, `PetFrame` | ![](self-drawn-windows-2026-12-24/s9-item-endurance.jpg) |
| Kanturu entry | the event gate | `themes/modern/kanturu_enter.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_msgbox_top.tga`, `newui_msgbox_middle.tga`, `newui_msgbox_bottom.tga` and 1 more | ![](self-drawn-windows-2026-12-24/s9-kanturu-enter.jpg) |
| Kanturu battle state | inside the event | `themes/modern/kanturu_info.rcss` | yes. 6.3 art: `newui_Figure_kantru.tga` | ![](self-drawn-windows-2026-12-24/s9-kanturu-info.jpg) |
| Read a letter | from the friends window | `themes/modern/letter_read.rcss` | yes. 6.3 art: `win_size.jpg`, `win_button.tga`, `newui_msgbox_top.tga`, `newui_msgbox_middle.tga` and 4 more; Season 9 frame: `SnsWindow` | ![](self-drawn-windows-2026-12-24/s9-letter-read.jpg) |
| Write a letter | from the friends window | `themes/modern/letter_write.rcss` | yes. 6.3 art: `win_size.jpg`, `win_button.tga`, `newui_msgbox_top.tga`, `newui_msgbox_middle.tga` and 4 more; Season 9 frame: `SnsWindow` | ![](self-drawn-windows-2026-12-24/s9-letter-write.jpg) |
| Lucky coin exchange | the event NPC | `themes/modern/lucky_coin_exchange_rows.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 15 more | ![](self-drawn-windows-2026-12-24/s9-lucky-coin-exchange.jpg) |
| Lucky coin registration | the event NPC | `themes/modern/lucky_coin_registration_rows.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 15 more | ![](self-drawn-windows-2026-12-24/s9-lucky-coin-registration.jpg) |
| Lucky item refining | the refining NPC | `themes/modern/lucky_item.rcss` | yes. 6.3 art: `newui_item_box.tga`, `newui_item_table01(L).tga`, `newui_item_table01(R).tga`, `newui_item_table02(L).tga` and 11 more | ![](self-drawn-windows-2026-12-24/s9-lucky-item.jpg) |
| Master skill tree | the A key | `themes/modern/master_level.rcss` | yes. 6.3 art: `new_Master_Icon.jpg`, `new_Master_non_Icon.jpg`, `new_Master_back01.jpg`, `new_Master_back02.jpg` and 10 more | ![](self-drawn-windows-2026-12-24/s9-master-level.jpg) |
| Match countdown and result | a guild match | `themes/modern/match_status.rcss` | yes. 6.3 art: `ok.jpg`, `ok2.jpg` | ![](self-drawn-windows-2026-12-24/s9-match-status.jpg) |
| Message boxes with item and list | many questions in the world | `themes/modern/message_box_view.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_msgbox_top.tga`, `newui_msgbox_middle.tga`, `newui_msgbox_bottom.tga` and 6 more; Season 9 frame: `Caution`, `InfoPopup` | ![](self-drawn-windows-2026-12-24/s9-message-box-view.jpg) |
| Helper bar | top left | `themes/modern/mu_helper_bar.rcss` | yes. 6.3 art: `Minimap_positionA.tga`, `Minimap_positionB.tga`, `Minimap_positionC.tga`, `MacroUI_Setup.tga` and 2 more | ![](self-drawn-windows-2026-12-24/s9-mu-helper-bar.jpg) |
| Helper, detail page | the helper settings | `themes/modern/mu_helper_detail.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 30 more; Season 9 frame: `MacroSub` | ![](self-drawn-windows-2026-12-24/s9-mu-helper-detail.jpg) |
| Helper, choose a skill | the helper settings | `themes/modern/mu_helper_skill_picker.rcss` | yes. 6.3 art: `newui_skill.jpg`, `newui_non_skill.jpg`, `newui_skill2.jpg`, `newui_non_skill2.jpg` and 7 more; Season 9 frame: `MacroSub` | ![](self-drawn-windows-2026-12-24/s9-mu-helper-skill-picker.jpg) |
| Class change quest | the quest NPC | `themes/modern/npc_quest.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 14 more; Season 9 frame: `NpcJobChangeQuest` | ![](self-drawn-windows-2026-12-24/s9-npc-quest.jpg) |
| Party members, health | top right | `themes/modern/party_list.rcss` | yes. 6.3 art: `newui_party_back.tga`, `newui_party_flag.tga`, `newui_party_hpbar.jpg`, `newui_party_x.tga`; Season 9 frame: `PartyFrame` | ![](self-drawn-windows-2026-12-24/s9-party-list.jpg) |
| Quest progress, other quests | talking to an NPC | `themes/modern/quest_progress.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 15 more; Season 9 frame: `NpcQuestProgress` | ![](self-drawn-windows-2026-12-24/s9-quest-progress-etc.jpg) |
| Connection lost | when the connection drops | `themes/modern/reconnect_dialog.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_msgbox_top.tga`, `newui_msgbox_middle.tga`, `newui_msgbox_bottom.tga` and 3 more; Season 9 frame: `Caution` | ![](self-drawn-windows-2026-12-24/s9-reconnect-dialog.jpg) |
| Castle siege map and commands | castle siege | `themes/modern/siege_warfare.rcss` | yes. 6.3 art: `newui_SW_Minimap_Frame.tga`, `newui_SW_Time_Frame.tga`, `newui_SW_MiniMap_Bt_clearness.jpg`, `newui_SW_Minimap_Bt_group.tga` and 7 more | ![](self-drawn-windows-2026-12-24/s9-siege-warfare.jpg) |
| Extra vault | the vault NPC | `themes/modern/storage_ext.rcss` | yes. 6.3 art: `newui_item_box.tga`, `newui_item_table01(L).tga`, `newui_item_table01(R).tga`, `newui_item_table02(L).tga` and 11 more; Season 9 frame: `ExtensionBagFrame` | ![](self-drawn-windows-2026-12-24/s9-storage-ext.jpg) |
| System messages | top left | `themes/modern/system_log.rcss` | no picture found | ![](self-drawn-windows-2026-12-24/s9-system-log.jpg) |
| Start screen, loading bar (only with the look "Modern") | starting the client | `themes/modern/title_scene.rcss` | yes. 6.3 art: `lo_lo.jpg` | ![](self-drawn-windows-2026-12-24/s9-title-scene.jpg) |
| Tooltips of buttons | pointing at a button | `themes/modern/tooltip.rcss` | yes. Season 9 frame: `InfoPopup` | ![](self-drawn-windows-2026-12-24/s9-tooltip.jpg) |
| Market place entry | the market NPC | `themes/modern/united_market_place.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_item_back04.tga`, `newui_item_back01.tga`, `newui_item_back02-L.tga` and 12 more | ![](self-drawn-windows-2026-12-24/s9-united-market-place.jpg) |
| Window list | the U key | `themes/modern/window_menu.rcss` | yes. 6.3 art: `newui_msgbox_back.jpg`, `newui_commamd01.tga`, `newui_commamd02.tga`, `newui_commamd03.tga` and 3 more; Season 9 frame: `SystemMenu` | ![](self-drawn-windows-2026-12-24/s9-window-menu.jpg) |

## 5. Season 6.3, Arena and Classic: what is drawn flat

These themes use the game's pictures. What is left are flat colours. For all but the first three, the sheet follows what the
game itself drew without a picture. Season 9 shows the parts of section 4's windows the same way, the others in the
colours of `modern`.

| Part | Where the player sees it | Drawn by | Original in the data | Picture |
| --- | --- | --- | --- | --- |
| "Remember the password?" question | the login screen | `themes/legacy/remember_password_prompt.rcss` | No: the question is HNMO's own. The message box picture (message_back) could carry it | ![](self-drawn-windows-2026-12-24/s63-remember-password-prompt.jpg) |
| Options, sliders, lists and tick boxes | the menu | `themes/legacy/option_window.rcss` | Frame: yes, already used. Sliders, lists and boxes: new options, the data has only some buttons for them | ![](self-drawn-windows-2026-12-24/s63-option-window.jpg) |
| Performance readout | the $fps and $details commands | `themes/legacy/diagnostics.rcss` | No: a tool of ours | ![](self-drawn-windows-2026-12-24/s63-diagnostics.jpg) |
| Crywolf battle, dim band | the Crywolf event | `themes/legacy/crywolf.rcss` | no, flat in the game too | ![](self-drawn-windows-2026-12-24/s63-crywolf.jpg) |
| Help pages | the F1 key | `themes/legacy/help_window.rcss` | no, flat in the game too | ![](self-drawn-windows-2026-12-24/s63-help-window.jpg) |
| Countdown and helper time bar | over the world | `themes/legacy/hud_status.rcss` | no, flat in the game too | ![](self-drawn-windows-2026-12-24/s63-hud-status.jpg) |
| Cash shop, price list | the cash shop | `themes/legacy/igs_buy_select.rcss` | no, flat in the game too | ![](self-drawn-windows-2026-12-24/s63-igs-buy-select.jpg) |
| Map name, shine over the letters | entering a map | `themes/legacy/map_name.rcss` | no, flat in the game too | ![](self-drawn-windows-2026-12-24/s63-map-name.jpg) |
| Band behind the master skill tree | the A key | `themes/legacy/master_level_band.rcss` | no, flat in the game too | ![](self-drawn-windows-2026-12-24/s63-master-level-band.jpg) |
| Notices, box behind the text | top of the screen | `themes/legacy/notices.rcss` | no, flat in the game too | ![](self-drawn-windows-2026-12-24/s63-notices.jpg) |
| System messages, black box | top left | `themes/legacy/system_log.rcss` | no, flat in the game too | ![](self-drawn-windows-2026-12-24/s63-system-log.jpg) |
| Tooltips | pointing at a button or an item | `themes/legacy/tooltip.rcss` | no, flat in the game too | ![](self-drawn-windows-2026-12-24/s63-tooltip.jpg) |

A few boxes are filled by C++ code and not by a style sheet: the running notice (`UI/HUD/SlideTicker.cpp`), item texts
(`Engine/Object/ZzzInventory.cpp`), the mix and lucky item windows (`UI/Inventory/MixInventory.cpp`, `LuckyItemWnd.cpp`)
and the old friend window lines (`UI/Social/SocialWindowManager.cpp`), all under `client/src/source/`. They are plain colours, there is no
picture of them here.

## 6. The look "Modern"

A player of Season 6.3 or Arena can choose the look "Modern" in the options. That look is self-drawn on purpose: then
every window, the login and character screens included, is our own drawing. The standard look is "Legacy", the game's pictures.

## 7. Season 9 windows without a finding

On their Season 9 frame with the contents placed on it: character, inventory, main bar, shop, vault, chat bar, trade, both
personal shop windows, mix, pet, gens, help and the question box. Login, login bar and server list use the game's pictures.
This was read from the theme's files; it was not seen in a running client. The map, the item texts, the 3D labels, the loading
picture, the Crywolf and Illusion Temple battle displays use the game's pictures or only text, so they are not listed as windows.
