import sys, re, io

root = sys.argv[1]
LF, CR = chr(10), chr(13)
files = {12: 'Group12_Wing.json', 13: 'Group13_Helper.json', 14: 'Group14_Potion.json'}
en_text = {
    (12, 15): "It is used to combine Chaos items",
    (13, 38): "I.D. of Kantur Chief Scientist. You can enter the Refinery Tower.",
    (14, 13): "It is used to increase your item level up to 6",
    (14, 14): "It is used to increase your item level up to 7,8,9",
    (14, 16): "Increases item option by 1 level",
    (14, 22): "Used to create fruits that increase stats",
    (14, 31): "Create and improve items for siege",
    (14, 41): "Jewel with impurities",
    (14, 160): "Jewel used for repairing a Lucky Item.",
}
vi = {
    (12, 15): "Dùng để kết hợp vật phẩm Hỗn Nguyên",
    (13, 38): "Thẻ nhận dạng của Trưởng khoa học gia Kantur. Có thể vào Tháp Tinh Luyện.",
    (14, 13): "Dùng để nâng cấp vật phẩm lên tối đa cấp 6",
    (14, 14): "Dùng để nâng cấp vật phẩm lên cấp 7, 8, 9",
    (14, 16): "Tăng tùy chọn của vật phẩm thêm 1 cấp",
    (14, 22): "Dùng để tạo trái cây tăng điểm chỉ số",
    (14, 31): "Tạo và cải tiến vật phẩm dùng trong công thành",
    (14, 41): "Ngọc còn lẫn tạp chất",
    (14, 160): "Ngọc dùng để sửa vật phẩm May Mắn.",
}
# Items 14:17, 14:18, 14:42, 14:43, 14:44 and 14:161 use these shared texts of Tooltips/Tooltip.json.
shared = {
    'devilSquareInvitationIngredient': "Dùng để kết hợp vé mời Quảng Trường Quỷ",
    'reinforcementJewel': "Ngọc dùng để cường hóa vật phẩm",
    'grantPowerToReinforcedItem': "Ban sức mạnh thật sự cho vật phẩm đã cường hóa.",
}


def key_of(line):
    m = re.match(r'\s*"([^"]+)"', line)
    return m.group(1) if m else None


def insert_vi(lines, en, text):
    """Puts "vi" into the text object whose "en" line is lines[en], in the writer's order (en first, then by name)."""
    indent = lines[en][:len(lines[en]) - len(lines[en].lstrip())]
    nl = CR if lines[en].endswith(CR) else ''
    keys = []
    j = en + 1
    while lines[j].startswith(indent + '"'):
        keys.append((j, key_of(lines[j])))
        j += 1
    assert 'vi' not in [k for _, k in keys]
    after = [i for i, k in keys if k > 'vi']
    if after:
        lines.insert(after[0], f'{indent}"vi": "{text}",{nl}')
    else:
        last = keys[-1][0] if keys else en
        lines[last] = lines[last].rstrip(CR) + ',' + nl
        lines.insert(last + 1, f'{indent}"vi": "{text}"{nl}')


def load(path):
    return io.open(path, encoding='utf-8', newline='').read().split(LF)


def save(path, lines):
    io.open(path, 'w', encoding='utf-8', newline='').write(LF.join(lines))


tpath = f"{root}/Tooltips/Tooltip.json"
tl = load(tpath)
for key, text in shared.items():
    k = next(i for i, l in enumerate(tl) if l.strip().startswith(f'"{key}": {{'))
    insert_vi(tl, k + 1, text)
    print('tooltip', key, tl[k + 1].strip()[:60])
save(tpath, tl)

for group, name in files.items():
    path = f"{root}/{name}"
    lines = load(path)
    for (g, n), text in vi.items():
        if g != group:
            continue
        start = next(i for i, l in enumerate(lines) if l.rstrip(CR) == f'      "number": {n},')
        end = next(i for i in range(start + 1, len(lines)) if lines[i].startswith('      "number": ') or lines[i].startswith('  ]'))
        want = '"en": "' + en_text[(g, n)] + '"'
        ens = [i for i in range(start, end) if lines[i].strip().rstrip(',') == want]
        assert ens, (g, n)
        insert_vi(lines, ens[-1], text)
        print(g, n, lines[ens[-1]].strip()[:60])
    save(path, lines)
