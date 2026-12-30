// 1.1.0 EN/VI Localization & Placeholder Completeness Guard across Wave 2/3/4 Web & Desktop client strings.

import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";

function extractPlaceholders(text) {
  return (text.match(/\{\d+\}|\{\{[^}]+\}\}|%[sdifux]/g) || []).sort().join(",");
}

test("1.1.0 Wave 3/4 C++ and C# diagnostic modules provide complete EN and VI pairs", () => {
  const startupCpp = fs.readFileSync(
    path.resolve("client/src/source/Core/Utilities/StartupErrorDialogs.cpp"),
    "utf8"
  );
  assert.match(startupCpp, /Client Integrity Verification Failed/);
  assert.match(startupCpp, /Lỗi xác minh toàn vẹn Client/);
  assert.match(startupCpp, /OpenGL Graphics Not Supported/);
  assert.match(startupCpp, /Không đủ hỗ trợ đồ họa OpenGL/);

  const installGuardCs = fs.readFileSync(
    path.resolve("server/src/ClientLauncher.Core/InstallFolderGuard.cs"),
    "utf8"
  );
  assert.match(installGuardCs, /Cannot launch Desktop Client inside an HNMO Server folder/);
  assert.match(installGuardCs, /Không thể chạy Desktop Client bên trong thư mục Server/);
  assert.match(installGuardCs, /Desktop Client files .* detected inside Server directory/);
  assert.match(installGuardCs, /Phát hiện tệp Desktop Client/);
});

test("1.1.0 Web ClientDownloadPage and vi-overrides preserve EN/VI parity and zero GitHub links", () => {
  const downloadPage = fs.readFileSync(path.resolve("client/web/bridge/ClientDownloadPage.cs"), "utf8");
  assert.match(downloadPage, /Download HNMO-client\.zip/);
  assert.match(downloadPage, /Tải HNMO-client\.zip/);
  assert.match(downloadPage, /HNMO-Client/);
  assert.match(downloadPage, /HNMO-Server/);
  assert.equal(/github\.com/i.test(downloadPage), false, "ClientDownloadPage.cs must not contain GitHub links");

  const overrides = JSON.parse(
    fs.readFileSync(path.resolve("client/web/tools/lang/vi-overrides.json"), "utf8")
  );
  for (const [k, v] of Object.entries(overrides)) {
    if (k.startsWith("_")) continue;
    assert.equal(typeof v, "string");
    assert.ok(v.trim().length > 0, `Empty VI override for ${k}`);
    assert.equal(extractPlaceholders(k), extractPlaceholders(v), `Placeholder mismatch on ${k}`);
  }
});
