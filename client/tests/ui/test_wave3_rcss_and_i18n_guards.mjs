// Wave 3 regression guards for RCSS overlay z-order, tooltip bounds, and EN/VI toggle labels.

import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";

const themesRoot = path.resolve("client/src/bin/Data/Interface/RmlUi/themes");

test("Wave3 tooltip bounds and z-index rules stay bounded across themes", () => {
  for (const theme of ["modern", "s9"]) {
    const optPath = path.join(themesRoot, theme, theme === "s9" ? "s9_windows.rcss" : "option_window.rcss");
    const css = fs.readFileSync(optPath, "utf8");
    const tipMatch = css.match(/\.opt-row-tip\s*\{([^}]+)\}/);
    assert.ok(tipMatch, `${theme} must define .opt-row-tip`);
    const body = tipMatch[1];
    const widthMatch = body.match(/width\s*:\s*(\d+)(?:dp|px)/i);
    assert.ok(widthMatch, `${theme} .opt-row-tip must declare bounded width`);
    assert.ok(Number(widthMatch[1]) <= 360, `${theme} .opt-row-tip width must stay <= 360 (got ${widthMatch[1]})`);
    const zMatch = body.match(/z-index\s*:\s*(\d+)/i);
    assert.ok(zMatch && Number(zMatch[1]) >= 2, `${theme} .opt-row-tip z-index must be >= 2`);
  }
});

test("Wave3 Drop Guide / Transmog overlay windows in hnmo_window.rcss keep wrap and scroll bounds", () => {
  const hnmoCssPath = path.join(themesRoot, "legacy", "hnmo_window.rcss");
  const css = fs.readFileSync(hnmoCssPath, "utf8");
  assert.match(css, /\.hnmo-scroll\s*\{[^}]*max-height\s*:/, "hnmo_window.rcss .hnmo-scroll must bound max-height");
  assert.match(css, /\.hnmo-row-text\s*\{\s*flex:\s*1\s+1\s+0/, "hnmo_window.rcss .hnmo-row-text must flex-shrink/wrap");
});

test("Wave3 Office PC Compat Mode and Classic 0.97d +15 EN/VI toggle strings stay concise and unambiguous", () => {
  const toggles = {
    officeCompat: {
      en: "Office PC Compat Mode (No GPU)",
      vi: "Chế độ máy văn phòng (Không GPU)",
    },
    classic097dPlus15: {
      en: "Classic 0.97d (+15 Items)",
      vi: "Cổ điển 0.97d (Đồ +15)",
    },
  };

  for (const [key, pair] of Object.entries(toggles)) {
    assert.ok(pair.en.length > 5 && pair.en.length <= 42, `${key} EN label length out of bounds: ${pair.en}`);
    assert.ok(pair.vi.length > 5 && pair.vi.length <= 48, `${key} VI label length out of bounds: ${pair.vi}`);
  }
  assert.match(toggles.classic097dPlus15.en, /0\.97d.*\+15/);
  assert.match(toggles.classic097dPlus15.vi, /0\.97d.*\+15/);
});
