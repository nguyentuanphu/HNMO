import test from "node:test";
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, "../../..");
const toolsDir = path.join(repoRoot, "client/web/tools/hnmo");
const runObfuscarPath = path.join(toolsDir, "run-obfuscar.mjs");
const runObfuscarUrl = pathToFileURL(runObfuscarPath).href;
const trayProjPath = path.join(repoRoot, "client/web/tray/HNMO.Tray.csproj");
const trayConfigPath = path.join(toolsDir, "obfuscar-tray.xml.in");

function findFileOnPath(names) {
  const dirs = (process.env.PATH || "").split(path.delimiter).filter(Boolean);
  for (const dir of dirs) {
    for (const name of names) {
      const candidate = path.join(dir, name);
      if (fs.existsSync(candidate) && fs.statSync(candidate).isFile()) {
        return candidate;
      }
    }
  }
  return null;
}

function findInstalledObfuscar() {
  const candidates = process.platform === "win32"
    ? ["obfuscar.console.exe", "obfuscar.console"]
    : ["obfuscar.console"];
  const onPath = findFileOnPath(candidates);
  if (onPath) return onPath;
  const homeTools = path.join(os.homedir(), ".dotnet", "tools");
  for (const name of candidates) {
    const p = path.join(homeTools, name);
    if (fs.existsSync(p) && fs.statSync(p).isFile()) {
      return p;
    }
  }
  return null;
}

function findLocalWindowsDesktopRefDir(netMajor = "10") {
  let runtimes = "";
  try {
    runtimes = execFileSync("dotnet", ["--list-runtimes"], { encoding: "utf8" });
  } catch {
    return null;
  }

  for (const line of runtimes.split(/\r?\n/)) {
    const m = /^Microsoft\.NETCore\.App\s+(\S+)\s+\[(.+)\]$/.exec(line.trim());
    if (!m || !m[1].startsWith(`${netMajor}.`)) continue;
    const dotnetRoot = path.dirname(path.dirname(m[2]));
    const refBase = path.join(dotnetRoot, "packs", "Microsoft.WindowsDesktop.App.Ref");
    if (!fs.existsSync(refBase)) continue;
    const versions = fs.readdirSync(refBase).filter((v) => v.startsWith(`${netMajor}.`)).sort();
    for (let i = versions.length - 1; i >= 0; i--) {
      const candidate = path.join(refBase, versions[i], "ref", `net${netMajor}.0`);
      if (fs.existsSync(path.join(candidate, "System.Windows.Forms.dll"))) {
        return { version: versions[i], dir: candidate };
      }
    }
  }

  const nugetRoot = process.env.NUGET_PACKAGES
    ? path.resolve(process.env.NUGET_PACKAGES)
    : path.join(os.homedir(), ".nuget", "packages");
  for (const pkgName of ["microsoft.windowsdesktop.app.ref", "Microsoft.WindowsDesktop.App.Ref"]) {
    const pkgBase = path.join(nugetRoot, pkgName);
    if (!fs.existsSync(pkgBase)) continue;
    const versions = fs.readdirSync(pkgBase).filter((v) => v.startsWith(`${netMajor}.`)).sort();
    for (let i = versions.length - 1; i >= 0; i--) {
      const candidate = path.join(pkgBase, versions[i], "ref", `net${netMajor}.0`);
      if (fs.existsSync(path.join(candidate, "System.Windows.Forms.dll"))) {
        return { version: versions[i], dir: candidate };
      }
    }
  }
  return null;
}

function getLinuxSimulatedRuntimeOutput(netMajor = "10") {
  const runtimes = execFileSync("dotnet", ["--list-runtimes"], { encoding: "utf8" });
  const filtered = runtimes
    .split(/\r?\n/)
    .filter((line) => {
      const trimmed = line.trim();
      return (trimmed.startsWith(`Microsoft.NETCore.App ${netMajor}.`) ||
        trimmed.startsWith(`Microsoft.AspNetCore.App ${netMajor}.`)) &&
        !trimmed.startsWith("Microsoft.WindowsDesktop.App ");
    });
  return filtered.join("\n");
}

test("discoverRuntimeSearchPaths falls back to NuGet Microsoft.WindowsDesktop.App.Ref when WindowsDesktop runtime is absent", async () => {
  const mod = await import(runObfuscarUrl);
  assert.equal(typeof mod.discoverRuntimeSearchPaths, "function");

  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "hnmo-obf-unit-"));
  try {
    const inDir = path.join(tmpDir, "in");
    const coreDir = path.join(tmpDir, "shared", "Microsoft.NETCore.App");
    const coreVer = path.join(coreDir, "10.0.15");
    const aspDir = path.join(tmpDir, "shared", "Microsoft.AspNetCore.App");
    const aspVer = path.join(aspDir, "10.0.15");
    const nugetRoot = path.join(tmpDir, "nuget");
    const wrongMajorRef = path.join(nugetRoot, "microsoft.windowsdesktop.app.ref", "8.0.23", "ref", "net8.0");
    const olderRef = path.join(nugetRoot, "microsoft.windowsdesktop.app.ref", "10.0.2", "ref", "net10.0");
    const newerRef = path.join(nugetRoot, "microsoft.windowsdesktop.app.ref", "10.0.15", "ref", "net10.0");

    for (const dir of [inDir, coreVer, aspVer, wrongMajorRef, olderRef, newerRef]) {
      fs.mkdirSync(dir, { recursive: true });
    }
    fs.writeFileSync(path.join(wrongMajorRef, "System.Windows.Forms.dll"), "stub");
    fs.writeFileSync(path.join(olderRef, "System.Windows.Forms.dll"), "stub");
    fs.writeFileSync(path.join(newerRef, "System.Windows.Forms.dll"), "stub");

    const linuxLikeRuntimes = [
      `Microsoft.NETCore.App 10.0.15 [${coreDir}]`,
      `Microsoft.AspNetCore.App 10.0.15 [${aspDir}]`,
    ].join("\n");

    const paths = mod.discoverRuntimeSearchPaths(inDir, true, "10", {
      listRuntimesStdout: linuxLikeRuntimes,
      listSdksStdout: "",
      dotnetRoots: [],
      nugetPackagesDirs: [nugetRoot],
      queryNugetLocals: false,
    });

    assert.deepEqual(paths, [inDir, coreVer, aspVer, newerRef]);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("discoverRuntimeSearchPaths prefers NuGet runtime pack when present and skips invalid ref dirs lacking System.Windows.Forms.dll", async () => {
  const mod = await import(runObfuscarUrl);
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "hnmo-obf-pack-"));
  try {
    const inDir = path.join(tmpDir, "in");
    const coreDir = path.join(tmpDir, "shared", "Microsoft.NETCore.App");
    const coreVer = path.join(coreDir, "10.0.15");
    const sdkPacks = path.join(tmpDir, "dotnet-root", "packs", "Microsoft.WindowsDesktop.App.Ref", "10.0.99", "ref", "net10.0");
    const nugetRoot = path.join(tmpDir, "nuget");
    const runtimeWinX64 = path.join(
      nugetRoot,
      "microsoft.windowsdesktop.app.runtime.win-x64",
      "10.0.15",
      "runtimes",
      "win-x64",
      "lib",
      "net10.0"
    );

    for (const dir of [inDir, coreVer, sdkPacks, runtimeWinX64]) {
      fs.mkdirSync(dir, { recursive: true });
    }
    // Broken ref dir missing System.Windows.Forms.dll should be ignored in favor of valid NuGet runtime pack.
    fs.writeFileSync(path.join(runtimeWinX64, "System.Windows.Forms.dll"), "stub");

    const paths = mod.discoverRuntimeSearchPaths(inDir, true, "10", {
      listRuntimesStdout: `Microsoft.NETCore.App 10.0.15 [${coreDir}]`,
      listSdksStdout: `10.0.404 [${path.join(tmpDir, "dotnet-root", "sdk")}]`,
      nugetPackagesDirs: [nugetRoot],
      queryNugetLocals: false,
    });

    assert.ok(paths.includes(runtimeWinX64), `Expected ${runtimeWinX64} in ${JSON.stringify(paths)}`);
    assert.ok(!paths.includes(sdkPacks), "Broken pack lacking System.Windows.Forms.dll must not be chosen");
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test("live Obfuscar on published Start HNMO.dll fails without WindowsDesktop and passes with NuGet ref pack under Linux-like runtime list", async (t) => {
  const obfBin = findInstalledObfuscar();
  const desktopRef = obfBin ? findLocalWindowsDesktopRefDir("10") : null;
  if (!obfBin || !desktopRef) {
    if (process.env.HNMO_RUN_OBFUSCATED_SMOKE === "1") {
      assert.fail(`Live Obfuscar test prerequisites missing (obfBin=${obfBin}, desktopRef=${desktopRef?.dir ?? null})`);
    }
    t.skip("Requires .NET 10 SDK, Microsoft.WindowsDesktop.App.Ref, and installed obfuscar.console");
    return;
  }

  const mod = await import(runObfuscarUrl);
  const linuxRuntimes = getLinuxSimulatedRuntimeOutput("10");
  assert.ok(linuxRuntimes.includes("Microsoft.NETCore.App 10."), "Expected .NET 10 NETCore.App runtime");

  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), "hnmo-obf-tray-live-"));
  try {
    const pubDir = path.join(tmpDir, "pub");
    const emptyNuget = path.join(tmpDir, "empty-nuget");
    const refNuget = path.join(tmpDir, "ref-nuget");
    const targetRefDir = path.join(refNuget, "microsoft.windowsdesktop.app.ref", desktopRef.version, "ref", "net10.0");
    fs.mkdirSync(pubDir, { recursive: true });
    fs.mkdirSync(emptyNuget, { recursive: true });
    fs.mkdirSync(targetRefDir, { recursive: true });

    for (const entry of fs.readdirSync(desktopRef.dir, { withFileTypes: true })) {
      if (entry.isFile()) {
        fs.copyFileSync(path.join(desktopRef.dir, entry.name), path.join(targetRefDir, entry.name));
      }
    }

    execFileSync(
      "dotnet",
      [
        "publish",
        trayProjPath,
        "-c", "Release",
        "-r", "win-x64",
        "--no-self-contained",
        "-o", pubDir,
        "-p:PublishSingleFile=false",
        "-p:DebugType=none",
        "-p:DebugSymbols=false",
        "-p:ci=true",
        "-nodeReuse:false",
      ],
      { stdio: "pipe" }
    );

    const beforeFiles = fs.readdirSync(pubDir).sort();
    assert.ok(beforeFiles.includes("Start HNMO.dll"), `Expected Start HNMO.dll in ${beforeFiles.join(", ")}`);
    assert.ok(!beforeFiles.includes("System.Windows.Forms.dll"), "--no-self-contained must not ship WindowsDesktop DLLs");

    const failDir = path.join(tmpDir, "fail-in");
    fs.cpSync(pubDir, failDir, { recursive: true });
    assert.throws(
      () => mod.runObfuscar(
        ["--config", trayConfigPath, "--in-dir", failDir, "--net-major", "10", "--desktop"],
        {
          obfBin,
          listRuntimesStdout: linuxRuntimes,
          listSdksStdout: "",
          dotnetRoots: [],
          nugetPackagesDirs: [emptyNuget],
          queryNugetLocals: false,
          captureOutput: true,
        }
      ),
      (err) => {
        const combined = `${err?.message || ""}\n${err?.stdout || ""}\n${err?.stderr || ""}`;
        return /Unable to resolve dependency:\s*System\.Windows\.Forms/i.test(combined);
      },
      "Expected Obfuscar to fail with Unable to resolve dependency: System.Windows.Forms when WindowsDesktop pack is absent"
    );

    const passDir = path.join(tmpDir, "pass-in");
    fs.cpSync(pubDir, passDir, { recursive: true });
    const logs = mod.runObfuscar(
      ["--config", trayConfigPath, "--in-dir", passDir, "--net-major", "10", "--desktop"],
      {
        obfBin,
        listRuntimesStdout: linuxRuntimes,
        listSdksStdout: "",
        dotnetRoots: [],
        nugetPackagesDirs: [refNuget],
        queryNugetLocals: false,
        captureOutput: true,
      }
    );

    assert.match(logs, /Obfuscated Start HNMO\.dll/);
    const afterFiles = fs.readdirSync(passDir).sort();
    assert.deepEqual(afterFiles, beforeFiles, "Obfuscation must keep --no-self-contained launcher dir free of WindowsDesktop DLLs");
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});
