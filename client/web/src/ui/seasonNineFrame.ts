// The frames of the Season 9 interface (Interface/GFx/<Frame>.ozg), read as the desktop client reads them
// (GameLogic/SeasonNine/S9GfxParser.cpp and S9FrameLayout.cpp): where a named element of a frame sits and which bitmaps
// its first frame draws, on the frame's canvas (1024 x 768). Nothing in a file is ever run.

export interface FrameRect { x: number; y: number; width: number; height: number; hasSize: boolean }

/** One bitmap a frame draws: a part of a picture stretched over `rect`, its edges kept at their own size where `insets` is set. */
export interface FrameArt {
  /** The picture's file name without its ending. */
  picture: string;
  /** The size the frame counts the whole picture in; its file may be scaled to powers of two. */
  pictureWidth: number;
  pictureHeight: number;
  rect: FrameRect;
  x: number;
  y: number;
  width: number;
  height: number;
  insets: { left: number; top: number; right: number; bottom: number } | null;
}

/** How a text field sets its words, on the canvas. */
/** A progress bar's bitmaps: behind its fill, the full fill, and over it. */
export interface GaugeArt { back: FrameArt[]; fill: FrameArt[]; front: FrameArt[] }

export interface FrameText {
  fontHeight: number;
  align: number;
  leftMargin: number;
  rightMargin: number;
  leading: number;
  multiline: boolean;
  box: FrameRect;
}

interface Matrix { sx: number; sy: number; r0: number; r1: number; tx: number; ty: number }
interface Bounds { xMin: number; yMin: number; xMax: number; yMax: number }
interface Placement { depth: number; charId: number; name: string; matrix: Matrix; frame: number; hasCharacter: boolean; hasMatrix: boolean; clipDepth: number }
interface Timeline { placements: Placement[]; removals: { depth: number; frame: number }[]; labels: Map<string, number>; frames: number }
interface Fill { bitmap: number; matrix: Matrix; extent: Bounds | null }
interface Shape { bounds: Bounds; fills: Fill[] }
interface Picture { name: string; wholeWidth: number; wholeHeight: number; x: number; y: number; width: number; height: number }
interface TextField { bounds: Bounds; fontHeight: number; align: number; leftMargin: number; rightMargin: number; leading: number; multiline: boolean }
interface Node { placement: Placement; world: Matrix; grid: Bounds | null }

const IDENTITY: Matrix = { sx: 1, sy: 1, r0: 0, r1: 0, tx: 0, ty: 0 };
const MAX_NESTING = 32;
const MAX_TAGS = 10_000;
const MAX_SPRITE_DEPTH = 16;
const MAX_SHAPE_RECORDS = 200_000;
/** The matrix of a bitmap fill counts 20 units per picture pixel. */
const FILL_UNITS = 20;

/** Reads past the end throw a RangeError: a file cut short is refused as a whole. */
class Bytes {
  constructor(readonly data: Uint8Array, public at = 0, readonly end = data.length) {}

  u8(): number {
    if (this.at >= this.end) throw new RangeError('cut short');
    return this.data[this.at++]!;
  }

  u16(): number { const low = this.u8(); return low | (this.u8() << 8); }

  s16(): number { return (this.u16() << 16) >> 16; }

  u32(): number { const low = this.u16(); return low + this.u16() * 65536; }

  skip(count: number): void {
    if (count > this.end - this.at) throw new RangeError('cut short');
    this.at += count;
  }

  part(count: number): Bytes {
    const start = this.at;
    this.skip(count);
    return new Bytes(this.data, start, this.at);
  }

  text(count: number): string {
    const start = this.at;
    this.skip(count);
    return new TextDecoder().decode(this.data.subarray(start, this.at)).replace(/\0+$/, '');
  }

  zeroEnded(): string {
    const start = this.at;
    while (this.u8() !== 0) { /* up to the zero */ }
    return new TextDecoder().decode(this.data.subarray(start, this.at - 1));
  }

  get left(): number { return this.end - this.at; }
}

/** Reads bits from where `bytes` stands; `done` puts it behind the last byte used. */
class Bits {
  private bit = 0;
  private current = 0;

  constructor(private readonly bytes: Bytes) {}

  unsigned(count: number): number {
    let value = 0;
    for (let i = 0; i < count; i++) {
      if (this.bit === 0) this.current = this.bytes.u8();
      value = value * 2 + ((this.current >> (7 - this.bit)) & 1);
      this.bit = (this.bit + 1) & 7;
    }
    return value;
  }

  signed(count: number): number {
    const value = this.unsigned(count);
    return count > 0 && value >= 2 ** (count - 1) ? value - 2 ** count : value;
  }

  align(): void { this.bit = 0; }
}

function readBounds(bytes: Bytes): Bounds {
  const bits = new Bits(bytes);
  const size = bits.unsigned(5);
  const xMin = bits.signed(size) / 20, xMax = bits.signed(size) / 20, yMin = bits.signed(size) / 20, yMax = bits.signed(size) / 20;
  return { xMin, yMin, xMax, yMax };
}

function readMatrix(bytes: Bytes): Matrix {
  const bits = new Bits(bytes);
  const m = { ...IDENTITY };
  if (bits.unsigned(1)) { const n = bits.unsigned(5); m.sx = bits.signed(n) / 65536; m.sy = bits.signed(n) / 65536; }
  if (bits.unsigned(1)) { const n = bits.unsigned(5); m.r0 = bits.signed(n) / 65536; m.r1 = bits.signed(n) / 65536; }
  const n = bits.unsigned(5);
  m.tx = bits.signed(n) / 20;
  m.ty = bits.signed(n) / 20;
  return m;
}

function skipColours(bytes: Bytes): void {
  const bits = new Bits(bytes);
  const parts = bits.unsigned(1) + bits.unsigned(1);
  const size = bits.unsigned(4);
  for (let i = 0; i < parts * 4; i++) bits.unsigned(size);
}

/** Adds the bitmap fills to `fills`; returns per fill style its index there, or -1 for a colour. */
function readFillStyles(bytes: Bytes, tag: number, fills: Fill[]): number[] {
  const colour = tag >= 32 ? 4 : 3;
  let count = bytes.u8();
  if (count === 0xff && tag >= 22) count = bytes.u16();
  const styles: number[] = [];
  for (let i = 0; i < count; i++) {
    const type = bytes.u8();
    if (type === 0) {
      bytes.skip(colour);
      styles.push(-1);
    } else if (type === 0x10 || type === 0x12 || type === 0x13) {
      readMatrix(bytes);
      bytes.skip((bytes.u8() & 15) * (1 + colour) + (type === 0x13 ? 2 : 0));
      styles.push(-1);
    } else if (type >= 0x40 && type <= 0x43) {
      const bitmap = bytes.u16();
      styles.push(fills.length);
      fills.push({ bitmap, matrix: readMatrix(bytes), extent: null });
    } else {
      throw new RangeError(`fill ${type}`);
    }
  }
  return styles;
}

function skipLineStyles(bytes: Bytes, tag: number): void {
  let count = bytes.u8();
  if (count === 0xff && tag >= 22) count = bytes.u16();
  bytes.skip(count * (2 + (tag >= 32 ? 4 : 3)));
}

/** The shape's edges, read only for where each bitmap fill is drawn. */
function readEdges(bytes: Bytes, tag: number, fills: Fill[], firstStyles: number[]): void {
  let styles = firstStyles;
  skipLineStyles(bytes, tag);
  let bits = new Bits(bytes);
  let fillBits = bits.unsigned(4), lineBits = bits.unsigned(4);
  let x = 0, y = 0, fill0 = 0, fill1 = 0;
  const grow = (style: number, px: number, py: number): void => {
    const fill = fills[styles[style - 1] ?? -1];
    if (!fill) return;
    const fx = px / 20, fy = py / 20, e = fill.extent;
    fill.extent = e
      ? { xMin: Math.min(e.xMin, fx), yMin: Math.min(e.yMin, fy), xMax: Math.max(e.xMax, fx), yMax: Math.max(e.yMax, fy) }
      : { xMin: fx, yMin: fy, xMax: fx, yMax: fy };
  };
  const point = (): void => { grow(fill0, x, y); grow(fill1, x, y); };

  for (let record = 0; record < MAX_SHAPE_RECORDS; record++) {
    if (!bits.unsigned(1)) {
      const flags = bits.unsigned(5);
      if (flags === 0) return;
      if (flags & 1) { const n = bits.unsigned(5); x = bits.signed(n); y = bits.signed(n); }
      if (flags & 2) fill0 = bits.unsigned(fillBits);
      if (flags & 4) fill1 = bits.unsigned(fillBits);
      if (flags & 8) bits.unsigned(lineBits);
      if (flags & 16 && tag >= 22) {
        styles = readFillStyles(bytes, tag, fills);
        skipLineStyles(bytes, tag);
        bits = new Bits(bytes);
        fillBits = bits.unsigned(4);
        lineBits = bits.unsigned(4);
      }
      continue;
    }
    const straight = bits.unsigned(1) === 1, n = bits.unsigned(4) + 2;
    point();
    if (!straight) {
      x += bits.signed(n); y += bits.signed(n);
      point();
      x += bits.signed(n); y += bits.signed(n);
    } else if (bits.unsigned(1)) {
      x += bits.signed(n); y += bits.signed(n);
    } else if (bits.unsigned(1)) {
      y += bits.signed(n);
    } else {
      x += bits.signed(n);
    }
    point();
  }
}

function readPlacement(bytes: Bytes, tag: number, frame: number): Placement {
  const flags = bytes.u8();
  if (tag === 70) bytes.u8();
  const p: Placement = { depth: bytes.u16(), charId: 0, name: '', matrix: { ...IDENTITY }, frame, hasCharacter: false, hasMatrix: false, clipDepth: 0 };
  if (flags & 2) { p.charId = bytes.u16(); p.hasCharacter = true; }
  if (flags & 4) { p.matrix = readMatrix(bytes); p.hasMatrix = true; }
  if (flags & 8) skipColours(bytes);
  if (flags & 16) bytes.skip(2);
  if (flags & 32) p.name = bytes.zeroEnded();
  if (flags & 64) p.clipDepth = bytes.u16();
  return p;
}

function readTextField(bytes: Bytes): [number, TextField] {
  const id = bytes.u16();
  const bounds = readBounds(bytes);
  const flags = bytes.u8(), more = bytes.u8();
  const field: TextField = { bounds, fontHeight: 0, align: 0, leftMargin: 0, rightMargin: 0, leading: 0, multiline: (flags & 0x20) !== 0 };
  if (flags & 1) bytes.skip(2);
  if (more & 0x80) bytes.zeroEnded();
  if (flags & 1 || more & 0x80) field.fontHeight = bytes.u16() / 20;
  if (flags & 4) bytes.skip(4);
  if (flags & 2) bytes.skip(2);
  if (more & 0x20) {
    field.align = bytes.u8();
    field.leftMargin = bytes.u16() / 20;
    field.rightMargin = bytes.u16() / 20;
    bytes.skip(2);
    field.leading = bytes.s16() / 20;
  }
  return [id, field];
}

// x' = sx*x + r1*y + tx, y' = r0*x + sy*y + ty.
function multiply(a: Matrix, b: Matrix): Matrix {
  return {
    sx: a.sx * b.sx + a.r1 * b.r0, r1: a.sx * b.r1 + a.r1 * b.sy, r0: a.r0 * b.sx + a.sy * b.r0, sy: a.r0 * b.r1 + a.sy * b.sy,
    tx: a.sx * b.tx + a.r1 * b.ty + a.tx, ty: a.r0 * b.tx + a.sy * b.ty + a.ty,
  };
}

function transform(m: Matrix, b: Bounds): Bounds {
  const xs: number[] = [], ys: number[] = [];
  for (const x of [b.xMin, b.xMax]) for (const y of [b.yMin, b.yMax]) { xs.push(m.sx * x + m.r1 * y + m.tx); ys.push(m.r0 * x + m.sy * y + m.ty); }
  return { xMin: Math.min(...xs), yMin: Math.min(...ys), xMax: Math.max(...xs), yMax: Math.max(...ys) };
}

const union = (a: Bounds | null, b: Bounds): Bounds => (a
  ? { xMin: Math.min(a.xMin, b.xMin), yMin: Math.min(a.yMin, b.yMin), xMax: Math.max(a.xMax, b.xMax), yMax: Math.max(a.yMax, b.yMax) }
  : b);

const toRect = (b: Bounds): FrameRect => ({ x: b.xMin, y: b.yMin, width: b.xMax - b.xMin, height: b.yMax - b.yMin, hasSize: true });

const clamp = (value: number, low: number, high: number): number => Math.max(low, Math.min(value, high));

/** What a timeline shows on a frame, by depth. */
function displayList(timeline: Timeline, frame: number): Placement[] {
  const list = new Map<number, Placement>();
  let next = 0;
  for (let f = 1; f <= frame; f++) {
    for (const removal of timeline.removals) if (removal.frame === f) list.delete(removal.depth);
    for (; next < timeline.placements.length && timeline.placements[next]!.frame <= f; next++) {
      const p = timeline.placements[next]!, there = list.get(p.depth);
      if (p.hasCharacter) {
        list.set(p.depth, {
          ...p,
          matrix: !p.hasMatrix && there ? there.matrix : p.matrix,
          name: !p.name && there?.charId === p.charId ? there.name : p.name,
        });
      } else if (there) {
        list.set(p.depth, { ...there, matrix: p.hasMatrix ? p.matrix : there.matrix, clipDepth: p.clipDepth || there.clipDepth, name: p.name || there.name });
      }
    }
  }
  return [...list.values()].sort((a, b) => a.depth - b.depth);
}

/** The path of an anchor's part: under the root, or from the frame's top when it starts with '/'. */
export function anchorPath(root: string, part: string): string {
  if (part.startsWith('/')) return part.slice(1);
  return root && part ? `${root}/${part}` : root + part;
}

export class SeasonNineFrame {
  readonly canvas: FrameRect;
  private readonly roots: Placement[];
  private readonly timelines = new Map<number, Timeline>();
  private readonly children = new Map<number, Placement[]>();
  private readonly shapes = new Map<number, Shape>();
  private readonly pictures = new Map<number, Picture>();
  private readonly grids = new Map<number, Bounds>();
  private readonly texts = new Map<number, TextField>();

  /** Reads a decrypted, uncompressed frame file; throws when it is none or cut short. */
  constructor(data: Uint8Array) {
    const magic = String.fromCharCode(...data.subarray(0, 3));
    if (magic !== 'GFX' && magic !== 'FWS') throw new Error('not a frame');
    const head = new Bytes(data, 4);
    const length = head.u32();
    if (length > data.length || length < 12) throw new RangeError('cut short');
    const bytes = new Bytes(data, 8, length);
    this.canvas = toRect(readBounds(bytes));
    bytes.skip(4);
    const main: Timeline = { placements: [], removals: [], labels: new Map(), frames: 0 };
    this.readTags(bytes, main, 0);
    this.roots = displayList(main, 1);
    if (!this.roots.length || this.canvas.width <= 0 || this.canvas.height <= 0) throw new Error('an empty frame');
  }

  private readTags(bytes: Bytes, timeline: Timeline, depth: number): void {
    if (depth > MAX_SPRITE_DEPTH) throw new RangeError('nested too deep');
    let frame = 1;
    for (let count = 0; bytes.left >= 2; count++) {
      if (count > MAX_TAGS) throw new RangeError('too many parts');
      const head = bytes.u16();
      const tag = head >> 6;
      let size = head & 63;
      if (size === 63) size = bytes.u32();
      const body = bytes.part(size);
      if (tag === 0) return;
      if (tag === 1) timeline.frames = frame++;
      else if (tag === 5 || tag === 28) {
        if (tag === 5) body.skip(2);
        timeline.removals.push({ depth: body.u16(), frame });
      } else if (tag === 43) {
        const name = body.zeroEnded();
        if (name && !timeline.labels.has(name)) timeline.labels.set(name, frame);
      } else if (tag === 26 || tag === 70) {
        timeline.placements.push(readPlacement(body, tag, frame));
      } else if (tag === 39) {
        const id = body.u16();
        body.skip(2);
        const inner: Timeline = { placements: [], removals: [], labels: new Map(), frames: 0 };
        this.readTags(body, inner, depth + 1);
        this.timelines.set(id, inner);
        this.children.set(id, displayList(inner, 1));
      } else if (tag === 2 || tag === 22 || tag === 32) {
        const id = body.u16();
        const shape: Shape = { bounds: readBounds(body), fills: [] };
        this.shapes.set(id, shape);
        try {
          readEdges(body, tag, shape.fills, readFillStyles(body, tag, shape.fills));
        } catch (error) {
          if (!(error instanceof RangeError)) throw error; // a shape without bitmaps we understand draws nothing
        }
      } else if (tag === 78) {
        this.grids.set(body.u16(), readBounds(body));
      } else if (tag === 37) {
        const [id, field] = readTextField(body);
        this.texts.set(id, field);
      } else if (tag === 1009) {
        const id = body.u16();
        body.skip(4);
        const width = body.u16(), height = body.u16();
        body.text(body.u8());
        const name = body.text(body.u8()).replace(/\.\w+$/, '');
        if (name && width > 0 && height > 0) this.pictures.set(id, { name, wholeWidth: width, wholeHeight: height, x: 0, y: 0, width, height });
      } else if (tag === 1008) {
        const id = body.u16(), whole = this.pictures.get(body.u16());
        const x1 = body.u16(), y1 = body.u16(), x2 = body.u16(), y2 = body.u16();
        if (whole && x2 > x1 && y2 > y1) this.pictures.set(id, { ...whole, x: whole.x + x1, y: whole.y + y1, width: x2 - x1, height: y2 - y1 });
      }
    }
  }

  private resolve(path: string): Node | null {
    let level: Placement[] | undefined = this.roots, node: Node | null = null, container = -1;
    for (const part of path.split('/').filter(Boolean)) {
      const found: Placement | undefined = level?.find((p) => (/^@\d+$/.test(part) ? p.depth === Number(part.slice(1)) : p.name === part));
      if (!found) return null;
      node = { placement: found, world: node ? multiply(node.world, found.matrix) : found.matrix, grid: this.grids.get(container) ?? null };
      container = found.charId;
      level = this.children.get(found.charId);
    }
    return node;
  }

  private boundsOf(placement: Placement, world: Matrix, left: number, texts: boolean): Bounds | null {
    if (left <= 0) return null;
    const own = this.shapes.get(placement.charId)?.bounds ?? (texts ? this.texts.get(placement.charId)?.bounds : undefined);
    if (own) return transform(world, own);
    let all: Bounds | null = null;
    for (const child of this.children.get(placement.charId) ?? []) {
      const part = this.boundsOf(child, multiply(world, child.matrix), left - 1, texts);
      if (part) all = union(all, part);
    }
    return all;
  }

  /** Where the element at `path` is; without a size when it draws nothing. */
  find(path: string): FrameRect | null {
    const node = this.resolve(path);
    if (!node) return null;
    const bounds = this.boundsOf(node.placement, node.world, MAX_NESTING, false) ?? this.boundsOf(node.placement, node.world, MAX_NESTING, true);
    return bounds ? toRect(bounds) : { x: node.world.tx, y: node.world.ty, width: 0, height: 0, hasSize: false };
  }

  /** The box around the '+'-separated parts of `spec` under `root`; null when one of them is missing. */
  findAnchor(root: string, spec: string): FrameRect | null {
    let all: FrameRect | null = null;
    for (const part of spec.split('+').filter(Boolean).concat(spec ? [] : [''])) {
      const rect = this.find(anchorPath(root, part));
      if (!rect) return null;
      if (!all) { all = rect; continue; }
      const x = Math.min(all.x, rect.x), y = Math.min(all.y, rect.y);
      all = {
        x, y, width: Math.max(all.x + all.width, rect.x + rect.width) - x, height: Math.max(all.y + all.height, rect.y + rect.height) - y,
        hasSize: all.hasSize || rect.hasSize,
      };
    }
    return all;
  }

  /** How the text field at `path` (or the "textField" directly inside it) sets its words. */
  textStyle(path: string): FrameText | null {
    const node = this.resolve(path);
    if (!node) return null;
    const style = (placement: Placement, world: Matrix): FrameText | null => {
      const field = this.texts.get(placement.charId);
      if (!field) return null;
      const scaleX = Math.hypot(world.sx, world.r1), scaleY = Math.hypot(world.r0, world.sy);
      return {
        fontHeight: field.fontHeight * scaleY, align: field.align, leftMargin: field.leftMargin * scaleX, rightMargin: field.rightMargin * scaleX,
        leading: field.leading * scaleY, multiline: field.multiline, box: toRect(transform(world, field.bounds)),
      };
    };
    const own = style(node.placement, node.world);
    if (own) return own;
    const inner = this.children.get(node.placement.charId)?.find((child) => child.name === 'textField' && this.texts.has(child.charId));
    return inner ? style(inner, multiply(node.world, inner.matrix)) : null;
  }

  private collect(node: Node, left: number, hidden: ReadonlySet<string>, hiddenAt: ReadonlySet<Placement>, out: FrameArt[]): void {
    const { placement, world, grid } = node;
    if (left <= 0 || (placement.name && hidden.has(placement.name)) || hiddenAt.has(placement)) return;
    const shape = this.shapes.get(placement.charId);
    if (!shape) {
      const inner = this.grids.get(placement.charId) ?? null;
      for (const child of this.children.get(placement.charId) ?? []) {
        this.collect({ placement: child, world: multiply(world, child.matrix), grid: inner }, left - 1, hidden, hiddenAt, out);
      }
      return;
    }
    for (const fill of shape.fills) {
      const picture = this.pictures.get(fill.bitmap);
      const box = fill.extent ?? shape.bounds;
      const boxWidth = box.xMax - box.xMin, boxHeight = box.yMax - box.yMin;
      if (!picture || boxWidth <= 0 || boxHeight <= 0) continue;
      const pixelX = Math.abs(fill.matrix.sx) / FILL_UNITS, pixelY = Math.abs(fill.matrix.sy) / FILL_UNITS;
      const insets = { left: 0, top: 0, right: 0, bottom: 0 };
      if (grid) {
        // A sprite whose corners keep their size while its middle stretches.
        const maxX = (picture.width - 1) / 2, maxY = (picture.height - 1) / 2, px = pixelX || 1, py = pixelY || 1;
        insets.left = clamp((grid.xMin - box.xMin) / px, 0, maxX);
        insets.right = clamp((box.xMax - grid.xMax) / px, 0, maxX);
        insets.top = clamp((grid.yMin - box.yMin) / py, 0, maxY);
        insets.bottom = clamp((box.yMax - grid.yMax) / py, 0, maxY);
      } else {
        // A bitmap smaller than its shape: past its far edge the last row or column repeats.
        if (picture.width * pixelX < boxWidth - 0.5) insets.left = picture.width - 1;
        if (picture.height * pixelY < boxHeight - 0.5) insets.top = picture.height - 1;
      }
      out.push({
        picture: picture.name, pictureWidth: picture.wholeWidth, pictureHeight: picture.wholeHeight,
        x: picture.x, y: picture.y, width: picture.width, height: picture.height,
        rect: toRect(transform(world, box)),
        insets: insets.left || insets.top || insets.right || insets.bottom ? insets : null,
      });
    }
  }

  /** The bitmaps under `path`, back to front, without the elements named in `hidden` ("name", "a/b" or "@depth"). */
  art(path: string, hidden: ReadonlySet<string> = new Set()): FrameArt[] {
    const node = this.resolve(path);
    if (!node) return [];
    const hiddenAt = new Set<Placement>();
    for (const entry of hidden) {
      const at = entry.includes('/') || entry.startsWith('@') ? this.resolve(`${path}/${entry}`) : null;
      if (at) hiddenAt.add(at.placement);
    }
    const out: FrameArt[] = [];
    this.collect(node, MAX_NESTING, hidden, hiddenAt, out);
    return out;
  }

  /** The parts directly under `path`, back to front, as their paths under it ("@<depth>" for one without a name). */
  childPaths(path: string): string[] {
    const node = this.resolve(path);
    return node ? (this.children.get(node.placement.charId) ?? []).map((child) => child.name || `@${child.depth}`) : [];
  }

  /**
   * A progress bar's art: what its last frame adds is the full `fill`; the first frame's is `back`, or `front` where it
   * lies over the fill. Null when the element has no such frames.
   */
  gauge(path: string): GaugeArt | null {
    const node = this.resolve(path);
    const timeline = node && this.timelines.get(node.placement.charId);
    if (!node || !timeline || timeline.frames < 2) return null;
    const grid = this.grids.get(node.placement.charId) ?? null;
    type Layer = { depth: number; art: FrameArt }[];
    const collect = (frame: number, open: Layer, masked: Layer): void => {
      let maskedUpTo = 0;
      for (const child of displayList(timeline, frame)) {
        if (child.clipDepth > 0) { maskedUpTo = Math.max(maskedUpTo, child.clipDepth); continue; } // a mask draws nothing
        const out: FrameArt[] = [];
        this.collect({ placement: child, world: multiply(node.world, child.matrix), grid }, MAX_NESTING - 1, new Set(), new Set(), out);
        (child.depth <= maskedUpTo ? masked : open).push(...out.map((art) => ({ depth: child.depth, art })));
      }
    };
    const first: Layer = [], last: Layer = [], fill: Layer = [];
    collect(1, first, []);
    collect(timeline.frames, last, fill);
    const same = (a: FrameArt, b: FrameArt): boolean => a.picture === b.picture && a.x === b.x && a.y === b.y
      && (['x', 'y', 'width', 'height'] as const).every((side) => Math.abs(a.rect[side] - b.rect[side]) < 0.5);
    fill.push(...last.filter(({ art }) => !first.some((other) => same(art, other.art))));
    if (!fill.length) return null;
    const depth = Math.min(...fill.map((layer) => layer.depth));
    return {
      back: first.filter((layer) => layer.depth <= depth).map((layer) => layer.art),
      fill: fill.map((layer) => layer.art),
      front: first.filter((layer) => layer.depth > depth).map((layer) => layer.art),
    };
  }

  /** What the element at `path` draws on each of its labelled frames ("up", "over", "down"). */
  states(path: string, labels: readonly string[]): Map<string, FrameArt[]> {
    const states = new Map<string, FrameArt[]>();
    const node = this.resolve(path);
    const timeline = node && this.timelines.get(node.placement.charId);
    if (!node || !timeline) return states;
    const grid = this.grids.get(node.placement.charId) ?? null;
    for (const label of labels) {
      const frame = timeline.labels.get(label);
      if (frame === undefined) continue;
      const out: FrameArt[] = [];
      for (const child of displayList(timeline, frame)) {
        this.collect({ placement: child, world: multiply(node.world, child.matrix), grid }, MAX_NESTING - 1, new Set(), new Set(), out);
      }
      states.set(label, out);
    }
    return states;
  }
}
