# Decoder for the Season 9 desktop pack's Muun / Pentagram / Errtel .bmd tables.
# Usage: python -I decode_s9.py <Data folder> <output folder>
# Obfuscation: each record is XOR'ed with {0xFC,0xCF,0xAB} (key index restarting at every record).
# Most files: u32 record count (plain), records, u32 checksum.
import sys, os, struct, json, csv

K = [0xFC, 0xCF, 0xAB]
D, OUT = sys.argv[1], sys.argv[2]
os.makedirs(OUT, exist_ok=True)


def unx(b):
    return bytes(c ^ K[i % 3] for i, c in enumerate(b))


def rd(rel):
    return open(os.path.join(D, rel), 'rb').read()


def cstr(b):
    return b.split(b'\0')[0].decode('latin1')


def records(b, hdr, size, count):
    return [unx(b[hdr + i * size: hdr + (i + 1) * size]) for i in range(count)]


def item(t):
    return '%d/%d' % (t // 512, t % 512) if t >= 0 else '-'


def save(name, rows):
    with open(os.path.join(OUT, name + '.json'), 'w', encoding='utf-8') as f:
        json.dump(rows, f, indent=1, ensure_ascii=False)
    if rows:
        keys = []
        for r in rows:
            keys += [k for k in r if k not in keys]
        with open(os.path.join(OUT, name + '.csv'), 'w', newline='', encoding='utf-8') as f:
            w = csv.DictWriter(f, keys, restval='')
            w.writeheader()
            for r in rows:
                w.writerow({k: (json.dumps(v) if isinstance(v, (list, dict)) else v) for k, v in r.items()})


# ---------- item names (Local/Eng/Item_eng.bmd: u32 count, 628-byte records, u32 checksum) ----------
b = rd('Local/Eng/Item_eng.bmd')
n = struct.unpack('<I', b[:4])[0]
names = {}
items = []
for x in records(b, 4, 628, n):
    idx = struct.unpack('<I', x[:4])[0]
    g, num = struct.unpack('<HH', x[4:8])
    nm = cstr(x[528:558])
    names[idx] = nm
    if (g == 12 and (144 <= num <= 151 or 200 <= num <= 261)) or (g == 13 and 210 <= num <= 310):
        items.append({'type': idx, 'group': g, 'number': num, 'name': nm,
                      'kind_558': x[558], 'kind_559': x[559],
                      'u16_562_level': struct.unpack('<H', x[562:564])[0],
                      'u8_564': x[564],
                      'w_568': x[568], 'h_569': x[569],
                      'u16_576': struct.unpack('<H', x[576:578])[0],
                      'u8_582_durability': x[582],
                      'u16_590_dmg_max?': struct.unpack('<H', x[590:592])[0],
                      'u16_596_dmg_min?': struct.unpack('<H', x[596:598])[0],
                      'raw_558_628': x[558:628].hex()})
save('item_eng_s9_rows', items)


def nm(t):
    return names.get(t, '')


# ---------- Local/MuunInfo.bmd: u32 count, 56-byte records (14 x i32), u32 checksum ----------
b = rd('Local/MuunInfo.bmd')
n = struct.unpack('<I', b[:4])[0]
muun = []
for x in records(b, 4, 56, n):
    v = struct.unpack('<14i', x)
    muun.append({'index': v[0], 'item': item(v[1]), 'name': nm(v[1]), 'muun_type': v[2] & 0xFF, 'rank': (v[2] >> 8) & 0xFF,
                 'option_index': v[3], 'add_option_type': v[4], 'add_option_value': v[5],
                 'add_option_start': '%04d-%02d-%02d' % v[6:9], 'add_option_end': '%04d-%02d-%02d' % v[9:12],
                 'evolution_item': item(v[12]), 'skill_delay_ms?': v[13]})
save('MuunInfo', muun)

# ---------- Local/Eng/MuunOption_eng.bmd: u32 count, 560-byte records, u32 checksum ----------
b = rd('Local/Eng/MuunOption_eng.bmd')
n = struct.unpack('<I', b[:4])[0]
mopt = []
for x in records(b, 4, 560, n):
    vals = struct.unpack('<6i', x[264:288])
    mopt.append({'index': struct.unpack('<i', x[0:4])[0], 'option_type': x[4], 'text': cstr(x[5:261]).strip() or cstr(x[6:261]).strip(), 'text_raw_hex_4_12': x[4:12].hex(),
                 'value_evolved_or_lv0': vals[0], 'lv1': vals[1], 'lv2': vals[2], 'lv3': vals[3], 'lv4': vals[4], 'lv5': vals[5],
                 'condition_type': x[288], 'condition_text': cstr(x[289:544]),
                 'condition_value1': struct.unpack('<i', x[548:552])[0], 'condition_value2': struct.unpack('<i', x[552:556])[0]})
save('MuunOption_eng', mopt)

# ---------- Local/MuunExchange.bmd: u32 count A, u32 count B, A x 16, B x 16, u32 checksum ----------
b = rd('Local/MuunExchange.bmd')
ca, cb = struct.unpack('<II', b[:8])
ex = []
for i, x in enumerate(records(b, 8, 16, ca + cb)):
    v = struct.unpack('<4i', x)
    if i < ca:
        ex.append({'table': 'A', 'v0_item': item(v[0]) + ' ' + nm(v[0]), 'v1': v[1], 'v2': v[2], 'v3': v[3]})
    else:
        ex.append({'table': 'B', 'v0': v[0], 'v1_item': item(v[1]) + ' ' + nm(v[1]), 'v2_item': item(v[2]) + ' ' + nm(v[2]), 'v3': v[3]})
save('MuunExchange', ex)

# ---------- Local/MuunTooltipInfo.bmd (32) and Local/MuunMeshInfo.bmd (300): rendering, raw ----------
b = rd('Local/MuunTooltipInfo.bmd')
n = struct.unpack('<I', b[:4])[0]
save('MuunTooltipInfo', [{'item': item(struct.unpack('<i', x[:4])[0]), 'i32_4': struct.unpack('<i', x[4:8])[0],
                           'floats_8_32': [round(f, 3) for f in struct.unpack('<6f', x[8:32])]} for x in records(b, 4, 32, n)])
b = rd('Local/MuunMeshInfo.bmd')
n = struct.unpack('<I', b[:4])[0]
mesh = []
for x in records(b, 4, 300, n):
    strs = [s.decode('latin1') for s in x[8:].split(b'\0') if len(s) >= 3]
    mesh.append({'item': item(struct.unpack('<i', x[:4])[0]), 'i32_4': struct.unpack('<i', x[4:8])[0], 'strings': strs})
save('MuunMeshInfo', mesh)

# ---------- Local/PentagramMixNeedSource.bmd: u32 count, 92-byte records (23 x i32), u32 checksum ----------
b = rd('Local/PentagramMixNeedSource.bmd')
n = struct.unpack('<I', b[:4])[0]
pmix = []
for x in records(b, 4, 92, n):
    v = struct.unpack('<23i', x)
    srcs = []
    for k in range(4):
        if v[3 + k] >= 0:
            srcs.append({'item': item(v[3 + k]), 'name': nm(v[3 + k]), 'count': v[15 + k]})
    pmix.append({'mix_type': v[0], 'index': v[1], 'success_rate_x100': v[2], 'sources': srcs, 'zen': v[19],
                 'raw': list(v)})
save('PentagramMixNeedSource', pmix)

# ---------- Local/Eng/PentagramJewelOptionValue_eng.bmd: u32 count, 372-byte records, u32 checksum ----------
b = rd('Local/Eng/PentagramJewelOptionValue_eng.bmd')
n = struct.unpack('<I', b[:4])[0]
jov = []
for x in records(b, 4, 372, n):
    t = struct.unpack('<i', x[4:8])[0]
    vals = list(struct.unpack('<11i', x[24:68]))
    rates = list(struct.unpack('<11i', x[68:112]))
    jov.append({'index': struct.unpack('<i', x[0:4])[0], 'item': item(t), 'errtel': nm(t), 'rank': x[12], 'option_num': x[13],
                'option_rate': struct.unpack('<i', x[16:20])[0], 'i32_20': struct.unpack('<i', x[20:24])[0],
                'values_lv0_10': vals, 'i32_68_and_levelup_rates_lv1_10': rates, 'text': cstr(x[112:368]),
                'i32_368': struct.unpack('<i', x[368:372])[0]})
save('PentagramJewelOptionValue_eng', jov)

# ---------- Local/Eng/PentagramOption_eng.bmd: u32 countA, u32 countB, A x 48 (items), B x 268 (set options), u32 checksum ----------
b = rd('Local/Eng/PentagramOption_eng.bmd')
ca, cb = struct.unpack('<II', b[:8])
pitems, popts = [], []
for x in records(b, 8, 48, ca):
    pitems.append({'item': item(struct.unpack('<i', x[:4])[0]), 'group': x[4], 'u8_5': x[5], 'number': struct.unpack('<H', x[6:8])[0],
                   'grade': x[8], 'name': cstr(x[9:39]), 'option1': x[39], 'option2': x[40], 'option3': x[41], 'raw_39_48': x[39:48].hex()})
for x in records(b, 8 + 48 * ca, 268, cb):
    trip = [list(x[258 + 3 * k: 261 + 3 * k]) for k in range(3)]
    popts.append({'index': struct.unpack('<H', x[:2])[0], 'text': cstr(x[2:258]),
                  'requirements_slot_rank_level?': [t for t in trip if t != [255, 255, 255]], 'raw_256_268': x[256:268].hex()})
save('PentagramOption_eng_items', pitems)
save('PentagramOption_eng_options', popts)

# ---------- Local/Eng/SocketItem_eng.bmd: no header, whole file XOR'ed from 0 (first look only) ----------
b = unx(rd('Local/Eng/SocketItem_eng.bmd'))
with open(os.path.join(OUT, 'SocketItem_eng_strings.txt'), 'w', encoding='utf-8') as f:
    for s in b.split(b'\0'):
        if len(s) >= 4 and all(32 <= c < 127 for c in s):
            f.write(s.decode('latin1') + '\n')

# ---------- Local/Mix.bmd: 14 x u32 counts (xor'ed), 660-byte recipes (mixRecipes.ts layout but 5 option letters at 328, sources at 336, source count at 656) ----------
b = rd('Local/Mix.bmd')
hdr = unx(b[:56])
counts = struct.unpack('<14i', hdr)
at = 56
mix = []
for mt, c in enumerate(counts):
    for i in range(c):
        x = unx(b[at:at + 660]); at += 660
        i32 = lambda o: struct.unpack('<i', x[o:o + 4])[0]
        sc = max(0, min(8, i32(656)))
        rc = max(0, min(32, i32(64)))
        srcs = []
        for k in range(sc):
            o = 336 + 40 * k
            tmin, tmax = struct.unpack('<hh', x[o:o + 4])
            vv = struct.unpack('<8i', x[o + 4:o + 36])
            srcs.append({'type_min': item(tmin), 'type_max': item(tmax), 'name': nm(tmin) + ('' if tmin == tmax else ' .. ' + nm(tmax)),
                         'level': [vv[0], vv[1]], 'option': [vv[2], vv[3]], 'durability': [vv[4], vv[5]], 'count': [vv[6], vv[7]],
                         'special': struct.unpack('<I', x[o + 36:o + 40])[0]})
        rate = [(i32(68 + 8 * k), round(struct.unpack('<f', x[72 + 8 * k:76 + 8 * k])[0], 3)) for k in range(rc)]
        mix.append({'mix_type': mt, 'index': i32(0), 'id': i32(4), 'names': [i32(8), i32(12), i32(16)],
                    'required_level': i32(52), 'zen_type': chr(x[56]), 'zen': struct.unpack('<I', x[60:64])[0],
                    'rate_tokens': rate, 'max_success_rate': i32(324), 'mix_option': chr(x[328]),
                    'charm_option': chr(x[329]), 'chaos_charm_option': chr(x[330]), 'option_chars_328_332': x[328:333].decode('latin1'), 'sources': srcs})
save('Mix_all', mix)
PENTA = set(range(12 * 512 + 144, 12 * 512 + 152)) | set(range(12 * 512 + 200, 12 * 512 + 270))
def tnum(s):
    g, n_ = s.split('/')
    return int(g) * 512 + int(n_)


# only sources aimed at pentagram/errtel items (not the generic "any item" 0/0..13/511 ranges)
sel = [r for r in mix if any(s['type_min'] != '-' and tnum(s['type_max']) - tnum(s['type_min']) < 100
                             and any(t in PENTA for t in range(tnum(s['type_min']), tnum(s['type_max']) + 1))
                             for s in r['sources'])]
save('Mix_pentagram_errtel', sel)
print('mix counts', counts, 'bytes used', at, 'of', len(b), 'pentagram-related', len(sel))
print('done')
