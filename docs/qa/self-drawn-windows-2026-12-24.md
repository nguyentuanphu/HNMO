# Self-drawn windows and pictures in the desktop client (24 December 2026)

This list names every window of the desktop client that still draws something of our own instead of the game's own
picture. Nothing in it is fixed yet, except the Season 9 character screen (section 1).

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
| HNMO windows whose style sheet does not load (2a) | 18 | only frame and buttons |
| HNMO windows with our own rows (2b) | 7 | only frame and buttons |
| Season 9 windows on the right frame, inside ours (3) | 25 | yes |
| Season 9 windows fully our own (4) | 52 | 51 yes, the rest no picture found |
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

### 2a. The style sheet does not load: loose text without a frame

**This is a fault, not only a matter of taste.** These sheets take their look from another sheet with `@import`, which
the client's interface engine does not know ("Invalid at-rule identifier 'import'"). It was measured in that engine for the market,
news, settings and VIP windows: no width, no background. So the window shows as loose lines of text. Where a sheet does load (Guide),
its background is written as `0.94`, which the engine reads as 0.94 of 255, so it is invisible.
The Ultimate Auto Play bar is complete in 6.3, Arena and Classic; only its Season 9 and Modern sheet has the fault.

"No way to open it found" means: no key, button or command in the client code opens the window today.

| Window | Where the player sees it | Drawn by | Original in the data | Picture (6.3 look) |
| --- | --- | --- | --- | --- |
| Arena | no way to open it found | `themes/legacy/arena_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-arena-window.jpg) |
| Bug report | no way to open it found | `themes/legacy/bug_report_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-bug-report-window.jpg) |
| Safe trade (escrow) | no way to open it found | `themes/legacy/escrow_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-escrow-window.jpg) |
| Gift box | no way to open it found | `themes/legacy/gift_box_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-gift-box-window.jpg) |
| Guide | no way to open it found | `themes/legacy/guide_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-guide-window.jpg) |
| Jewel bank | no way to open it found | `themes/legacy/jewel_bank_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-jewel-bank-window.jpg) |
| Leftovers (items kept for the player) | no way to open it found | `themes/legacy/leftovers_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-leftovers-window.jpg) |
| Lucky number | no way to open it found | `themes/legacy/lucky_number_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-lucky-number-window.jpg) |
| Market | no way to open it found | `themes/legacy/market_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-market-window.jpg) |
| Marriage | no way to open it found | `themes/legacy/marriage_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-marriage-window.jpg) |
| Mount chain | no way to open it found | `themes/legacy/mount_chain_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-mount-chain-window.jpg) |
| News | no way to open it found | `themes/legacy/news_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-news-window.jpg) |
| Party options | no way to open it found | `themes/legacy/party_options_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-party-options-window.jpg) |
| Season plan | no way to open it found | `themes/legacy/season_plan_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-season-plan-window.jpg) |
| HNMO settings | no way to open it found | `themes/legacy/settings_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-settings-window.jpg) |
| Event timetable | no way to open it found | `themes/legacy/timetable_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-timetable-window.jpg) |
| Ultimate Auto Play bar | bottom left, while auto play runs | `themes/legacy/ultimate_autoplay_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-ultimate-autoplay-window.jpg) |
| VIP | Alt+U | `themes/legacy/vip_window.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-vip-window.jpg) |

### 2b. Framed, with our own rows inside

In Season 6.3, Arena and Classic the frame and buttons are the game's; the rows, borders and bars inside are ours. In
Season 9 the frame is ours too.

| Window | Where the player sees it | Drawn by | Original in the data | 6.3 | Season 9 |
| --- | --- | --- | --- | --- | --- |
| Community rewards | no way to open it found | `hnmo_community.rml`, `themes/modern/window_shell.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-community.jpg) | ![](self-drawn-windows-2026-12-24/s9-hnmo-community.jpg) |
| Gift codes | no way to open it found | `hnmo_gift_codes.rml`, `themes/modern/window_shell.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-gift-codes.jpg) | ![](self-drawn-windows-2026-12-24/s9-hnmo-gift-codes.jpg) |
| Guild levels | no way to open it found | `hnmo_guild_levels.rml`, `themes/modern/window_shell.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-guild-levels.jpg) | ![](self-drawn-windows-2026-12-24/s9-hnmo-guild-levels.jpg) |
| Missions | no way to open it found | `hnmo_missions.rml`, `themes/modern/window_shell.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-missions.jpg) | ![](self-drawn-windows-2026-12-24/s9-hnmo-missions.jpg) |
| New player path | no way to open it found | `hnmo_onboarding.rml`, `themes/modern/window_shell.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-onboarding.jpg) | ![](self-drawn-windows-2026-12-24/s9-hnmo-onboarding.jpg) |
| Top races | no way to open it found | `hnmo_top_races.rml`, `themes/modern/window_shell.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-top-races.jpg) | ![](self-drawn-windows-2026-12-24/s9-hnmo-top-races.jpg) |
| World bosses | no way to open it found | `hnmo_world_bosses.rml`, `themes/modern/window_shell.rcss` | window: no; frame and buttons: yes | ![](self-drawn-windows-2026-12-24/hnmo-world-bosses.jpg) | ![](self-drawn-windows-2026-12-24/s9-hnmo-world-bosses.jpg) |

## 3. Season 9: the frame is the game's, the inside is still ours

The window stands on its Season 9 frame, but buttons, rows, tabs, bars or fields inside come from the theme `modern`.
"Not placed" means that nothing inside is put on the frame's own places yet, so it can also sit in the wrong spot.

| Window | Where the player sees it | Drawn by | Original in the data | Our part |
| --- | --- | --- | --- | --- |
| Player commands | the D key | `themes/modern/command_window.rcss` | yes: Season 9 frame `CommandWindow`, not placed | ![](self-drawn-windows-2026-12-24/s9-command-window.jpg) |
| Duel score | during a duel | `themes/modern/duel_window.rcss` | yes: Season 9 frame `Duel`, not placed | ![](self-drawn-windows-2026-12-24/s9-duel-window.jpg) |
| Options | the menu, also on the login and character screens | `themes/modern/option_window.rcss` | yes: Season 9 frame `Option`, not placed | ![](self-drawn-windows-2026-12-24/s9-option-window.jpg) |
| Party | the P key | `themes/modern/party_info.rcss` | yes: Season 9 frame `PartyFrame`, not placed | ![](self-drawn-windows-2026-12-24/s9-party-info.jpg) |
| Move map list | the M key | `themes/modern/move_command.rcss` | yes: Season 9 frame `MoveCommand`, not placed | ![](self-drawn-windows-2026-12-24/s9-move-command.jpg) |
| My quests | the T key | `themes/modern/my_quest_info.rcss` | yes: Season 9 frame `MyQuestInfo`, not placed | ![](self-drawn-windows-2026-12-24/s9-my-quest-info.jpg) |
| NPC conversation | talking to a quest NPC | `themes/modern/npc_dialogue.rcss` | yes: Season 9 frame `NpcDialogue`, not placed | ![](self-drawn-windows-2026-12-24/s9-npc-dialogue.jpg) |
| Quest progress | talking to a quest NPC | `themes/modern/quest_progress.rcss` | yes: Season 9 frame `NpcQuestProgress`, not placed | ![](self-drawn-windows-2026-12-24/s9-quest-progress.jpg) |
| Create a guild | the guild master NPC | `themes/modern/guild_make.rcss` | yes: Season 9 frame `GuildCreateFrame`, not placed | ![](self-drawn-windows-2026-12-24/s9-guild-make.jpg) |
| Guild | the G key | `themes/modern/guild_info.rcss` | yes: Season 9 frame `GuildInfoFrame`, not placed | ![](self-drawn-windows-2026-12-24/s9-guild-info.jpg) |
| Extra bag | the bag button in the inventory | `themes/modern/inventory_extension.rcss` | yes: Season 9 frame `ExtensionBagFrame`, not placed | ![](self-drawn-windows-2026-12-24/s9-inventory-extension.jpg) |
| Muun pets | Alt+N | `themes/modern/muun_window.rcss` | yes: Season 9 frame `PetInventoryFrame`, partly placed | ![](self-drawn-windows-2026-12-24/s9-muun-window.jpg) |
| Pentagram | Ctrl+P | `themes/modern/pentagram_window.rcss` | yes: Season 9 frame `Pentagram`, partly placed | ![](self-drawn-windows-2026-12-24/s9-pentagram-window.jpg) |
| Blood Castle entry | the event NPC | `themes/modern/blood_castle_enter.rcss` | yes: Season 9 frame `EnterBloodCastle`, partly placed | ![](self-drawn-windows-2026-12-24/s9-blood-castle-enter.jpg) |
| Empire Guardian entry | the event NPC | `themes/modern/empire_guardian_enter_rows.rcss` | yes: Season 9 frame `EnterEmpireGuardian`, partly placed | ![](self-drawn-windows-2026-12-24/s9-empire-guardian-enter.jpg) |
| Watch a duel | the duel NPC | `themes/modern/duel_watch.rcss` | yes: Season 9 frame `DuelWatch`, partly placed | ![](self-drawn-windows-2026-12-24/s9-duel-watch.jpg) |
| Golden Archer | the Golden Archer NPC | `themes/modern/gold_bowman.rcss` | yes: Season 9 frame `GoldArcher`, partly placed | ![](self-drawn-windows-2026-12-24/s9-gold-bowman.jpg) |
| Helper settings | the helper bar | `themes/modern/mu_helper_config.rcss` | yes: Season 9 frame `MacroMain`, partly placed | ![](self-drawn-windows-2026-12-24/s9-mu-helper-config.jpg) |
| Quick commands on a player | commands on a chosen player | `themes/modern/quick_command.rcss` | yes: Season 9 frame `QuickCommand`, partly placed | ![](self-drawn-windows-2026-12-24/s9-quick-command.jpg) |
| Friends and letters | the F key | `themes/modern/friend_shell.rcss` | yes: Season 9 frame `SnsWindow`, partly placed | ![](self-drawn-windows-2026-12-24/s9-friend-shell.jpg) |
| Castle gate keeper | the gate keeper NPC | `themes/modern/gateman.rcss` | yes: Season 9 frame `NpcGateKeeper`, partly placed | ![](self-drawn-windows-2026-12-24/s9-gateman.jpg) |
| Gremory Case | reward storage | `themes/modern/gremory_case.rcss` | yes: Season 9 frame `GremoryCase`, partly placed | ![](self-drawn-windows-2026-12-24/s9-gremory-case.jpg) |
| Event bag (cards) | the event button | `themes/modern/event_inventory.rcss` | yes: Season 9 frame `EventInventoryFrame`, partly placed | ![](self-drawn-windows-2026-12-24/s9-event-inventory.jpg) |
| Party matching | the party window | `themes/modern/matching_window.rcss` | yes: Season 9 frame `MatchingParty`, partly placed | ![](self-drawn-windows-2026-12-24/s9-matching-window.jpg) |
| Search personal shops | the shop search button | `themes/modern/store_search.rcss` | yes: Season 9 frame `SearchPrivateStore`, partly placed | ![](self-drawn-windows-2026-12-24/s9-store-search.jpg) |

## 4. Season 9: fully our own drawing

The Season 9 theme has no sheet for these, so all of the frame, buttons and fields are drawn by us. In Season 6.3,
Arena and Classic the same windows use the game's pictures ("6.3 art"), unless section 5 names them.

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
game itself drew without a picture. Season 9 shows the same parts in the colours of `modern`.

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
