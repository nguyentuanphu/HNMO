Local run on the owner's Windows PC, Fri 27 Nov (Sydney). Pushed ad6d0937 to this branch.

## Result

**`test_buffs`:** 158 buffs loaded. All 15 `[buffs]` tests pass, including the 4 that failed before:
- #1586 written as the writer writes it
- #1587 items in the item data
- #1591 strip rules
- #1592 strip tiers

#1586 still failed on a20100e2. The 30 new English `description` blocks were placed before `displayName`, but the writer writes `description` after it. ad6d0937 rewrites `Buffs.json` exactly as `WriteBuffsJson` writes it. The diff only moves those 30 blocks (120 lines moved); no text changed.

**`The original items' tooltip texts are in their descriptions [data][items]` (#1900):** passes with the Vietnamese texts below.

## The 15 items (test #1900)

| Item | English (neutral) | Vietnamese added | Where |
|---|---|---|---|
| 12:15 | It is used to combine Chaos items | Dùng để kết hợp vật phẩm Hỗn Nguyên | Group12_Wing.json |
| 13:38 | I.D. of Kantur Chief Scientist. You can enter the Refinery Tower. | Thẻ nhận dạng của Trưởng khoa học gia Kantur. Có thể vào Tháp Tinh Luyện. | Group13_Helper.json |
| 14:13 | It is used to increase your item level up to 6 | Dùng để nâng cấp vật phẩm lên tối đa cấp 6 | Group14_Potion.json |
| 14:14 | It is used to increase your item level up to 7,8,9 | Dùng để nâng cấp vật phẩm lên cấp 7, 8, 9 | Group14_Potion.json |
| 14:16 | Increases item option by 1 level | Tăng tùy chọn của vật phẩm thêm 1 cấp | Group14_Potion.json |
| 14:17 | It is used to combine items for a Devil Square Invitation | Dùng để kết hợp vé mời Quảng Trường Quỷ | Tooltip.json `devilSquareInvitationIngredient` |
| 14:18 | (same as 14:17) | (same) | (same shared text) |
| 14:22 | Used to create fruits that increase stats | Dùng để tạo trái cây tăng điểm chỉ số | Group14_Potion.json |
| 14:31 | Create and improve items for siege | Tạo và cải tiến vật phẩm dùng trong công thành | Group14_Potion.json |
| 14:41 | Jewel with impurities | Ngọc còn lẫn tạp chất | Group14_Potion.json |
| 14:42 | Jewel for item reinforcement | Ngọc dùng để cường hóa vật phẩm | Tooltip.json `reinforcementJewel` |
| 14:43 | Grant actual power to reinforced item. | Ban sức mạnh thật sự cho vật phẩm đã cường hóa. | Tooltip.json `grantPowerToReinforcedItem` |
| 14:44 | (same as 14:43) | (same) | (same shared text) |
| 14:160 | Jewel used for repairing a Lucky Item. | Ngọc dùng để sửa vật phẩm May Mắn. | Group14_Potion.json |
| 14:161 | (same as 14:42) | (same) | Tooltip.json `reinforcementJewel` |

- **Placement:** each `"vi"` sits where the writer puts it: after `"en"`, then by locale name (after `"uk"`, before `"zh-CN"`).
- **Shared texts:** the three shared texts are also used by other items, which now get the same Vietnamese line.
- **For the owner to review:** the wording, in particular the game terms "Hỗn Nguyên" (Chaos), "Quảng Trường Quỷ" (Devil Square), "cường hóa" (reinforcement) and "May Mắn" (Lucky).

## Run and not run

**Run:**
- A full desktop build (windows-x64-release) of a20100e2 plus these files.
  - The build tree also held the open #420 move-cost change, which these data tests don't touch.
- `ctest -R "\[data\]"`: 734 tests, 6 failed.
- After ad6d0937: `ctest -R "\[buffs\]|original items' tooltip texts"`, 16/16 pass.
- All of this is real data with no mocks.

**Failing, but not from this PR:** this branch doesn't have #408, which carries those fixes.
- #1719 and #1720: monster list counts and writer.
- #1934: shared models.
- #2036: item requirements.
- #2098: tooltip snapshot.

**Not run:**
- The other ctest groups.
- CI.
- The game itself (these are desktop data files).

🤖 Generated with [Claude Code](https://claude.com/claude-code)
