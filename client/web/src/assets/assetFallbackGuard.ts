// Graceful asset-load failure handling, timeout bounding, placeholder fallbacks,
// and EN/VI toast messages for optional textures, models, fonts, audio, and JSON packs (strict TS).

export type AssetKind = 'texture' | 'model' | 'audio' | 'font' | 'json';

export type AssetFailureReason = 'http-error' | 'network-error' | 'corrupt-payload' | 'timeout';

export interface AssetLoadResult<T> {
  ok: boolean;
  value: T;
  fallbackUsed: boolean;
  reason: AssetFailureReason | null;
  statusCode: number | null;
  toastEn: string | null;
  toastVi: string | null;
}

export interface AssetLoadOptions {
  timeoutMs?: number;
  onFailure?: (info: { kind: AssetKind; url: string; reason: AssetFailureReason; statusCode: number | null }) => void;
}

export interface ResponseLike {
  ok: boolean;
  status: number;
  text(): Promise<string>;
  arrayBuffer(): Promise<ArrayBuffer>;
}

export type FetchLike = (url: string) => Promise<ResponseLike>;

export const ASSET_FALLBACK_TOAST: Readonly<Record<AssetKind, Readonly<{ en: string; vi: string }>>> = {
  texture: { en: 'Some textures could not load; using fallback.', vi: 'Một số hình ảnh chưa tải được; dùng tạm ảnh thay thế.' },
  model: { en: 'A 3D model could not load; skipped safely.', vi: 'Một mô hình 3D chưa tải được; đã bỏ qua an toàn.' },
  audio: { en: 'Audio file unavailable; continuing silently.', vi: 'Tệp âm thanh tạm thời không khả dụng.' },
  font: { en: 'Font could not load; using system font.', vi: 'Phông chữ chưa tải được; dùng phông mặc định.' },
  json: { en: 'Optional data pack unavailable; using defaults.', vi: 'Dữ liệu tùy chọn chưa tải được; dùng mặc định.' },
};

function makeFailure<T>(
  kind: AssetKind,
  url: string,
  fallback: T,
  reason: AssetFailureReason,
  statusCode: number | null,
  onFailure?: AssetLoadOptions['onFailure'],
): AssetLoadResult<T> {
  onFailure?.({ kind, url, reason, statusCode });
  return {
    ok: false,
    value: fallback,
    fallbackUsed: true,
    reason,
    statusCode,
    toastEn: ASSET_FALLBACK_TOAST[kind].en,
    toastVi: ASSET_FALLBACK_TOAST[kind].vi,
  };
}

function withTimeout<T>(promise: Promise<T>, timeoutMs: number): Promise<T> {
  if (timeoutMs <= 0) return promise;
  return new Promise<T>((resolve, reject) => {
    const timer = setTimeout(() => {
      reject(Object.assign(new Error(`Asset timed out after ${timeoutMs}ms`), { name: 'TimeoutError' }));
    }, timeoutMs);
    promise.then(
      (value) => { clearTimeout(timer); resolve(value); },
      (error) => { clearTimeout(timer); reject(error); },
    );
  });
}

export async function safeFetchJsonAsset<T>(
  url: string,
  fetchFn: FetchLike,
  fallback: T,
  options: AssetLoadOptions = {},
): Promise<AssetLoadResult<T>> {
  const timeoutMs = options.timeoutMs ?? 8_000;
  try {
    const res = await withTimeout(fetchFn(url), timeoutMs);
    if (!res.ok) {
      return makeFailure('json', url, fallback, 'http-error', res.status, options.onFailure);
    }
    const text = await withTimeout(res.text(), timeoutMs);
    try {
      const parsed = JSON.parse(text) as T;
      return { ok: true, value: parsed, fallbackUsed: false, reason: null, statusCode: res.status, toastEn: null, toastVi: null };
    } catch {
      return makeFailure('json', url, fallback, 'corrupt-payload', res.status, options.onFailure);
    }
  } catch (err) {
    const reason: AssetFailureReason =
      err instanceof Error && err.name === 'TimeoutError' ? 'timeout' : 'network-error';
    return makeFailure('json', url, fallback, reason, null, options.onFailure);
  }
}

export async function safeFetchBytesAsset(
  kind: Exclude<AssetKind, 'json'>,
  url: string,
  fetchFn: FetchLike,
  fallback: Uint8Array,
  options: AssetLoadOptions & { validate?: (bytes: Uint8Array) => boolean } = {},
): Promise<AssetLoadResult<Uint8Array>> {
  const timeoutMs = options.timeoutMs ?? 8_000;
  try {
    const res = await withTimeout(fetchFn(url), timeoutMs);
    if (!res.ok) {
      return makeFailure(kind, url, fallback, 'http-error', res.status, options.onFailure);
    }
    const bytes = new Uint8Array(await withTimeout(res.arrayBuffer(), timeoutMs));
    if (bytes.byteLength === 0 || (options.validate && !options.validate(bytes))) {
      return makeFailure(kind, url, fallback, 'corrupt-payload', res.status, options.onFailure);
    }
    return { ok: true, value: bytes, fallbackUsed: false, reason: null, statusCode: res.status, toastEn: null, toastVi: null };
  } catch (err) {
    const reason: AssetFailureReason =
      err instanceof Error && err.name === 'TimeoutError' ? 'timeout' : 'network-error';
    return makeFailure(kind, url, fallback, reason, null, options.onFailure);
  }
}
