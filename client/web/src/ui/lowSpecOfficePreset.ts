// Explicit "Office PC / Low-Spec Compatibility Mode" preset for older Intel HD
// integrated GPUs and low-power laptops (reduces shadows, particles, and post-FX
// load while keeping UI native 1.0x crisp and readable). EN + VI, zero deps, strict TS.

export type OfficePresetLocale = 'en' | 'vi';

export interface LowSpecGpuProbe {
  rendererString?: string | null;
  deviceMemoryGb?: number | null;
  hardwareConcurrency?: number | null;
}

export interface OfficeCompatibilityProfile {
  id: 'office-low-spec';
  label: string;
  description: string;
  shadowQuality: 'off';
  particleScale: number; // 0.35
  postFxEnabled: false;
  bloomEnabled: false;
  ssaoEnabled: false;
  anisotropy: 1;
  renderScale: number; // 0.75
  uiNativeScaleLocked: 1.0;
  targetFpsCap: 30;
}

export function isLikelyLowSpecIntegratedGpu(probe: LowSpecGpuProbe | null | undefined): boolean {
  if (!probe) {
    return false;
  }
  const renderer = (probe.rendererString ?? '').toLowerCase();
  if (
    /intel\s*\(r\)?\s*hd\s*graphics|intel\s*hd\s*\d{3,4}|intel\s*uhd\s*6\d{2}|swiftshader|llvmpipe|mesa\s*dri\s*intel/.test(
      renderer,
    )
  ) {
    return true;
  }
  if (typeof probe.deviceMemoryGb === 'number' && Number.isFinite(probe.deviceMemoryGb) && probe.deviceMemoryGb <= 4) {
    return true;
  }
  if (
    typeof probe.hardwareConcurrency === 'number' &&
    Number.isFinite(probe.hardwareConcurrency) &&
    probe.hardwareConcurrency <= 2
  ) {
    return true;
  }
  return false;
}

export function buildOfficeCompatibilityProfile(
  locale: OfficePresetLocale = 'en',
): OfficeCompatibilityProfile {
  const isVi = locale === 'vi';
  return {
    id: 'office-low-spec',
    label: isVi ? 'PC Văn Phòng / Cấu Hình Thấp' : 'Office PC / Low-Spec Compatibility',
    description: isVi
      ? 'Tắt bóng đổ và hậu kỳ, giảm hạt hiệu ứng để chạy mượt trên Intel HD tích hợp.'
      : 'Disables shadows and post-FX and reduces particles for smooth play on Intel HD GPUs.',
    shadowQuality: 'off',
    particleScale: 0.35,
    postFxEnabled: false,
    bloomEnabled: false,
    ssaoEnabled: false,
    anisotropy: 1,
    renderScale: 0.75,
    uiNativeScaleLocked: 1.0,
    targetFpsCap: 30,
  };
}
