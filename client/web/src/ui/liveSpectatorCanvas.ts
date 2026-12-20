// Read-only 2D tactical minimap + WebGL scene spectator view for Live Character View (i311).
// Never sends gameplay mutations; falls back smoothly to 2D canvas if WebGL is unavailable on mobile.

import type { LiveLanguage } from './liveItemArt.js';

export interface SpectatorEntity {
  id: number;
  kind: 'player' | 'monster' | 'drop' | 'npc';
  x: number;
  y: number;
  name?: string;
  hpRatio?: number;
  isBoss?: boolean;
  isRare?: boolean;
}

export interface SpectatorSkillPulse {
  x: number;
  y: number;
  targetX: number;
  targetY: number;
  skillNumber: number;
  atMs: number;
}

export interface SpectatorFrameState {
  mapNumber: number;
  mapNameEn?: string;
  mapNameVi?: string;
  heroX: number;
  heroY: number;
  entities: readonly SpectatorEntity[];
  pulses?: readonly SpectatorSkillPulse[];
}

export type SpectatorRenderMode = '2d' | 'webgl';

export interface LiveSpectatorController {
  root: HTMLElement;
  updateFrame: (frame: SpectatorFrameState) => void;
  setMode: (mode: SpectatorRenderMode) => SpectatorRenderMode;
  setLanguage: (lang: LiveLanguage) => void;
  setNote: (note: string | null) => void;
  getActiveMode: () => SpectatorRenderMode;
  dispose: () => void;
}

/** Creates a phone-first read-only spectator viewport supporting both 2D Minimap and WebGL scene mode. */
export function createLiveSpectatorViewport(
  initialLang: LiveLanguage = 'en',
  options: { onModeChange?: (mode: SpectatorRenderMode) => void } = {},
): LiveSpectatorController {
  let lang = initialLang;
  let mode: SpectatorRenderMode = '2d';
  let webglAvailable = false;
  let lastFrame: SpectatorFrameState | null = null;
  let gl: WebGLRenderingContext | null = null;
  let glProgram: WebGLProgram | null = null;
  let glBuffer: WebGLBuffer | null = null;

  const root = document.createElement('div');
  root.className = 'hnmo-live-spectator';

  const toolbar = document.createElement('div');
  toolbar.className = 'hnmo-live-spectator-bar';

  const mapBadge = document.createElement('span');
  mapBadge.className = 'hnmo-live-map-badge';

  const modeGroup = document.createElement('div');
  modeGroup.className = 'langs';
  modeGroup.setAttribute('role', 'group');

  const btn2d = document.createElement('button');
  btn2d.type = 'button';
  const btnGl = document.createElement('button');
  btnGl.type = 'button';
  modeGroup.append(btn2d, btnGl);
  toolbar.append(mapBadge, modeGroup);

  const canvas = document.createElement('canvas');
  canvas.width = 360;
  canvas.height = 360;
  canvas.className = 'hnmo-live-canvas';

  const glCanvas = document.createElement('canvas');
  glCanvas.width = 480;
  glCanvas.height = 320;
  glCanvas.className = 'hnmo-live-canvas';
  glCanvas.hidden = true;

  const modeNote = document.createElement('p');
  modeNote.className = 'message';
  modeNote.hidden = true;

  root.append(toolbar, canvas, glCanvas, modeNote);

  const initWebGl = (): boolean => {
    if (gl && glProgram) return true;
    try {
      const ctx = glCanvas.getContext('webgl', { antialias: true, powerPreference: 'low-power' }) as WebGLRenderingContext | null;
      if (!ctx) return false;
      const vsSrc = 'attribute vec2 aPos; attribute vec3 aCol; varying vec3 vCol; void main(){ vCol=aCol; gl_PointSize=7.0; gl_Position=vec4(aPos,0.0,1.0); }';
      const fsSrc = 'precision mediump float; varying vec3 vCol; void main(){ gl_FragColor=vec4(vCol,1.0); }';
      const compile = (type: number, src: string) => {
        const s = ctx.createShader(type);
        if (!s) return null;
        ctx.shaderSource(s, src);
        ctx.compileShader(s);
        if (!ctx.getShaderParameter(s, ctx.COMPILE_STATUS)) return null;
        return s;
      };
      const vs = compile(ctx.VERTEX_SHADER, vsSrc);
      const fs = compile(ctx.FRAGMENT_SHADER, fsSrc);
      if (!vs || !fs) return false;
      const prog = ctx.createProgram();
      if (!prog) return false;
      ctx.attachShader(prog, vs);
      ctx.attachShader(prog, fs);
      ctx.linkProgram(prog);
      if (!ctx.getProgramParameter(prog, ctx.LINK_STATUS)) return false;
      const buf = ctx.createBuffer();
      if (!buf) return false;
      gl = ctx;
      glProgram = prog;
      glBuffer = buf;
      webglAvailable = true;
      return true;
    } catch {
      return false;
    }
  };

  const render2d = (frame: SpectatorFrameState) => {
    const ctx = canvas.getContext('2d');
    if (!ctx) return;
    const w = canvas.width;
    const h = canvas.height;
    ctx.clearRect(0, 0, w, h);
    ctx.fillStyle = '#0c101a';
    ctx.fillRect(0, 0, w, h);

    // Subtle 8x8 MU 256x256 sector grid.
    ctx.strokeStyle = 'rgba(255,255,255,0.08)';
    ctx.lineWidth = 1;
    for (let i = 32; i < 256; i += 32) {
      const px = (i / 256) * w;
      const py = (i / 256) * h;
      ctx.beginPath(); ctx.moveTo(px, 0); ctx.lineTo(px, h); ctx.stroke();
      ctx.beginPath(); ctx.moveTo(0, py); ctx.lineTo(w, py); ctx.stroke();
    }

    const toPx = (v: number, size: number) => (Math.max(0, Math.min(255, v)) / 255) * size;

    // Skill / attack pulses.
    for (const pulse of frame.pulses ?? []) {
      ctx.strokeStyle = 'rgba(122, 179, 239, 0.75)';
      ctx.lineWidth = 2;
      ctx.beginPath();
      ctx.moveTo(toPx(pulse.x, w), toPx(pulse.y, h));
      ctx.lineTo(toPx(pulse.targetX, w), toPx(pulse.targetY, h));
      ctx.stroke();
    }

    // Surrounding entities.
    for (const ent of frame.entities) {
      const ex = toPx(ent.x, w);
      const ey = toPx(ent.y, h);
      ctx.fillStyle = ent.kind === 'drop'
        ? (ent.isRare ? '#f0c954' : '#70d6b8')
        : ent.kind === 'monster'
          ? (ent.isBoss ? '#ff5964' : '#e6786e')
          : ent.kind === 'npc'
            ? '#79b8ff'
            : '#c6cddb';
      ctx.beginPath();
      ctx.arc(ex, ey, ent.isBoss ? 5.5 : ent.kind === 'drop' ? 3 : 3.5, 0, Math.PI * 2);
      ctx.fill();
    }

    // Hero beacon + coordinates.
    const hx = toPx(frame.heroX, w);
    const hy = toPx(frame.heroY, h);
    ctx.strokeStyle = 'rgba(201, 162, 74, 0.45)';
    ctx.lineWidth = 1.5;
    ctx.beginPath();
    ctx.arc(hx, hy, 12, 0, Math.PI * 2);
    ctx.stroke();

    ctx.fillStyle = '#c9a24a';
    ctx.beginPath();
    ctx.arc(hx, hy, 5, 0, Math.PI * 2);
    ctx.fill();
  };

  const renderWebGl = (frame: SpectatorFrameState) => {
    if (!initWebGl() || !gl || !glProgram || !glBuffer) {
      mode = '2d';
      canvas.hidden = false;
      glCanvas.hidden = true;
      modeNote.hidden = false;
      modeNote.textContent = lang === 'vi'
        ? 'Trình duyệt không hỗ trợ WebGL — đã chuyển sang Bản đồ 2D.'
        : 'WebGL is unavailable on this device — using 2D Minimap.';
      render2d(frame);
      syncLabels();
      return;
    }

    const ctx = gl;
    ctx.viewport(0, 0, glCanvas.width, glCanvas.height);
    ctx.clearColor(0.05, 0.07, 0.11, 1.0);
    ctx.clear(ctx.COLOR_BUFFER_BIT);
    ctx.useProgram(glProgram);

    const viewRange = 24; // ~24 MU tiles around hero in spectator camera
    const pts: number[] = [];
    const pushPt = (mx: number, my: number, r: number, g: number, b: number) => {
      const nx = Math.max(-0.98, Math.min(0.98, (mx - frame.heroX) / viewRange));
      const ny = Math.max(-0.98, Math.min(0.98, -(my - frame.heroY) / viewRange));
      pts.push(nx, ny, r, g, b);
    };

    for (const ent of frame.entities) {
      if (ent.kind === 'drop') pushPt(ent.x, ent.y, ent.isRare ? 0.94 : 0.44, ent.isRare ? 0.79 : 0.84, ent.isRare ? 0.33 : 0.72);
      else if (ent.kind === 'monster') pushPt(ent.x, ent.y, ent.isBoss ? 1.0 : 0.9, ent.isBoss ? 0.25 : 0.47, 0.42);
      else if (ent.kind === 'npc') pushPt(ent.x, ent.y, 0.47, 0.72, 1.0);
      else pushPt(ent.x, ent.y, 0.78, 0.8, 0.86);
    }
    pushPt(frame.heroX, frame.heroY, 0.88, 0.72, 0.30);

    const data = new Float32Array(pts);
    ctx.bindBuffer(ctx.ARRAY_BUFFER, glBuffer);
    ctx.bufferData(ctx.ARRAY_BUFFER, data, ctx.DYNAMIC_DRAW);
    const aPos = ctx.getAttribLocation(glProgram, 'aPos');
    const aCol = ctx.getAttribLocation(glProgram, 'aCol');
    ctx.enableVertexAttribArray(aPos);
    ctx.vertexAttribPointer(aPos, 2, ctx.FLOAT, false, 20, 0);
    ctx.enableVertexAttribArray(aCol);
    ctx.vertexAttribPointer(aCol, 3, ctx.FLOAT, false, 20, 8);
    ctx.drawArrays(ctx.POINTS, 0, pts.length / 5);
  };

  const syncLabels = () => {
    btn2d.textContent = lang === 'vi' ? 'Bản đồ 2D' : '2D Minimap';
    btnGl.textContent = lang === 'vi' ? 'Góc nhìn WebGL' : 'WebGL Scene';
    btn2d.setAttribute('aria-pressed', String(mode === '2d'));
    btnGl.setAttribute('aria-pressed', String(mode === 'webgl'));
    btn2d.title = lang === 'vi' ? 'Hiển thị vị trí quái, vật phẩm rơi và nhân vật trên bản đồ 2D.' : 'Show monsters, drops, and character coordinates on 2D minimap.';
    btnGl.title = lang === 'vi' ? 'Mở khung WebGL chỉ xem trực tiếp quanh nhân vật.' : 'Switch to read-only WebGL spectator scene.';
    if (lastFrame) {
      const mapLabel = (lang === 'vi' ? lastFrame.mapNameVi || lastFrame.mapNameEn : lastFrame.mapNameEn) || `Map ${lastFrame.mapNumber}`;
      mapBadge.textContent = `${mapLabel} (${lastFrame.heroX}, ${lastFrame.heroY})`;
    } else {
      mapBadge.textContent = lang === 'vi' ? 'Đang chờ tọa độ...' : 'Waiting for coordinates...';
    }
  };

  const setMode = (next: SpectatorRenderMode): SpectatorRenderMode => {
    modeNote.hidden = true;
    if (next === 'webgl') {
      if (initWebGl() || webglAvailable) {
        mode = 'webgl';
        canvas.hidden = true;
        glCanvas.hidden = false;
      } else {
        mode = '2d';
        canvas.hidden = false;
        glCanvas.hidden = true;
        modeNote.hidden = false;
        modeNote.textContent = lang === 'vi'
          ? 'Thiết bị không hỗ trợ WebGL — đang dùng Bản đồ 2D.'
          : 'WebGL is unavailable on this device — using 2D Minimap.';
      }
    } else {
      mode = '2d';
      canvas.hidden = false;
      glCanvas.hidden = true;
    }
    if (lastFrame) {
      if (mode === 'webgl') renderWebGl(lastFrame);
      else render2d(lastFrame);
    }
    syncLabels();
    options.onModeChange?.(mode);
    return mode;
  };

  btn2d.addEventListener('click', () => { setMode('2d'); });
  btnGl.addEventListener('click', () => { setMode('webgl'); });
  syncLabels();

  return {
    root,
    updateFrame(frame: SpectatorFrameState) {
      lastFrame = frame;
      syncLabels();
      if (mode === 'webgl') renderWebGl(frame);
      else render2d(frame);
    },
    setMode,
    setLanguage(nextLang: LiveLanguage) {
      lang = nextLang;
      syncLabels();
    },
    setNote(note: string | null) {
      if (note) {
        modeNote.hidden = false;
        modeNote.textContent = note;
      } else {
        modeNote.hidden = true;
        modeNote.textContent = '';
      }
    },
    getActiveMode: () => mode,
    dispose() {
      if (gl && glBuffer) gl.deleteBuffer(glBuffer);
      if (gl && glProgram) gl.deleteProgram(glProgram);
      gl = null;
      glBuffer = null;
      glProgram = null;
    },
  };
}
