import sys, os, struct, zlib, collections

def png(path, w, h, rgba):
    raw = b''.join(b'\x00' + bytes(rgba[y * w * 4:(y + 1) * w * 4]) for y in range(h))
    def chunk(t, d):
        c = struct.pack('>I', len(d)) + t + d
        return c + struct.pack('>I', zlib.crc32(t + d) & 0xffffffff)
    open(path, 'wb').write(b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', struct.pack('>IIBBBBB', w, h, 8, 6, 0, 0, 0)) + chunk(b'IDAT', zlib.compress(raw, 6)) + chunk(b'IEND', b''))

def rgb565(v):
    r = (v >> 11) & 31; g = (v >> 5) & 63; b = v & 31
    return ((r << 3) | (r >> 2), (g << 2) | (g >> 4), (b << 3) | (b >> 2))

def color_block(blk, four):
    c0, c1 = struct.unpack_from('<HH', blk, 0)
    bits = struct.unpack_from('<I', blk, 4)[0]
    p0, p1 = rgb565(c0), rgb565(c1)
    if c0 > c1 or four:
        p2 = tuple((2 * a + b) // 3 for a, b in zip(p0, p1)); p3 = tuple((a + 2 * b) // 3 for a, b in zip(p0, p1))
        pal = [p0 + (255,), p1 + (255,), p2 + (255,), p3 + (255,)]
    else:
        p2 = tuple((a + b) // 2 for a, b in zip(p0, p1))
        pal = [p0 + (255,), p1 + (255,), p2 + (255,), (0, 0, 0, 0)]
    return [pal[(bits >> (2 * i)) & 3] for i in range(16)]

def decode_dxt(data, w, h, kind):
    out = bytearray(w * h * 4)
    bs = 8 if kind == 1 else 16
    bw, bh = (w + 3) // 4, (h + 3) // 4
    pos = 0
    for by in range(bh):
        for bx in range(bw):
            blk = data[pos:pos + bs]; pos += bs
            if len(blk) < bs: return out
            if kind == 1:
                px = color_block(blk, False)
            else:
                px = color_block(blk[8:], True)
                if kind == 5:
                    a0, a1 = blk[0], blk[1]
                    al = [a0, a1] + ([((6 - i) * a0 + (1 + i) * a1) // 7 for i in range(6)] if a0 > a1 else [((4 - i) * a0 + (1 + i) * a1) // 5 for i in range(4)] + [0, 255])
                    bits = int.from_bytes(blk[2:8], 'little')
                    alpha = [al[(bits >> (3 * i)) & 7] for i in range(16)]
                else:
                    alpha = []
                    for i in range(8):
                        v = blk[i]; alpha += [(v & 15) * 17, (v >> 4) * 17]
                px = [(p[0], p[1], p[2], alpha[i]) for i, p in enumerate(px)]
            for i, p in enumerate(px):
                x = bx * 4 + (i % 4); y = by * 4 + (i // 4)
                if x < w and y < h:
                    o = (y * w + x) * 4; out[o:o + 4] = bytes(p)
    return out

def decode_raw(data, w, h, bits, masks):
    out = bytearray(w * h * 4)
    bpp = bits // 8
    def ch(v, m):
        if m == 0: return 255
        sh = (m & -m).bit_length() - 1
        mx = m >> sh
        return ((v & m) >> sh) * 255 // mx
    for i in range(w * h):
        v = int.from_bytes(data[i * bpp:(i + 1) * bpp], 'little')
        out[i * 4:i * 4 + 4] = bytes((ch(v, masks[0]), ch(v, masks[1]), ch(v, masks[2]), ch(v, masks[3]) if masks[3] else 255))
    return out

def dds_to_rgba(b):
    h, w = struct.unpack_from('<II', b, 12)
    pf_flags, fourcc = struct.unpack_from('<I4s', b, 80)
    bits, rm, gm, bm, am = struct.unpack_from('<5I', b, 88)
    data = b[128:]
    if fourcc == b'DXT1': return w, h, decode_dxt(data, w, h, 1), 'DXT1'
    if fourcc == b'DXT3': return w, h, decode_dxt(data, w, h, 3), 'DXT3'
    if fourcc == b'DXT5': return w, h, decode_dxt(data, w, h, 5), 'DXT5'
    if bits in (16, 24, 32): return w, h, decode_raw(data, w, h, bits, (rm, gm, bm, am)), 'RAW%d' % bits
    return w, h, None, 'UNKNOWN %r bits=%d' % (fourcc, bits)

if __name__ == '__main__':
    src, out = sys.argv[1], sys.argv[2]
    os.makedirs(out, exist_ok=True)
    fmts = collections.Counter(); done = 0; sizes = {}
    only = set(sys.argv[3:])
    for f in sorted(os.listdir(src)):
        if not f.endswith('.dds'): continue
        if only and not any(f.startswith(o) for o in only): continue
        b = open(os.path.join(src, f), 'rb').read()
        w, h, rgba, kind = dds_to_rgba(b)
        fmts[kind] += 1
        if rgba is None or w * h > 4096 * 4096: continue
        png(os.path.join(out, f[:-4] + '.png'), w, h, rgba)
        sizes[f] = (w, h); done += 1
    print('converted', done, dict(fmts))
    open(os.path.join(out, '_sizes.txt'), 'w').write('\n'.join('%s %dx%d' % (k, v[0], v[1]) for k, v in sizes.items()))
