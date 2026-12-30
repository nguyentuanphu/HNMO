// SO-CL-01..02 regression guard: separate HNMO-Client install handshake, EN/VI guidance, and 0 GitHub links.

import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";

test("SO-CL-01 InstallFolderGuard and Launcher enforce separate HNMO-Client folder", () => {
  const guardSrc = fs.readFileSync(path.resolve("server/src/ClientLauncher.Core/InstallFolderGuard.cs"), "utf8");
  assert.match(guardSrc, /HNMO-Client/);
  assert.match(guardSrc, /HNMO Server\.exe/);
  assert.match(guardSrc, /DetectServerInstallConflict/);
  assert.match(guardSrc, /DetectClientInstallConflict/);

  const launcherSrc = fs.readFileSync(path.resolve("server/src/ClientLauncher/Launcher.cs"), "utf8");
  assert.match(launcherSrc, /InstallFolderGuard\.DetectServerInstallConflict/);
});

test("SO-CL-02 ClientDownloadPage shows EN/VI separate-folder guidance with zero GitHub links", () => {
  const pageSrc = fs.readFileSync(path.resolve("client/web/bridge/ClientDownloadPage.cs"), "utf8");
  assert.match(pageSrc, /HNMO-Server/);
  assert.match(pageSrc, /HNMO-Client/);
  assert.match(pageSrc, /không giải nén chung vào thư mục HNMO-Server/);
  assert.equal(/github\.com/i.test(pageSrc), false, "ClientDownloadPage.cs must contain zero GitHub links");
});
