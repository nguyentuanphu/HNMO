#!/usr/bin/env node
/**
 * Modular Obfuscar runner for published HNMO directories (Server, Web bridge, Tray, ClientLauncher).
 * Expands __IN_PATH__, __OUT_PATH__, and __SEARCH_PATHS__ in an obfuscar*.xml.in template, runs
 * Obfuscar.GlobalTool (obfuscar.console), verifies all configured module assemblies were produced,
 * and copies the obfuscated binaries back into the target directory.
 */

import { execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";

function escapeXmlAttr(value) {
  return String(value)
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;");
}

function findOnPath(names) {
  const pathEnv = process.env.PATH || "";
  const dirs = pathEnv.split(path.delimiter).filter(Boolean);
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

function findInDir(dir, candidates) {
  for (const name of candidates) {
    const p = path.join(dir, name);
    if (fs.existsSync(p) && fs.statSync(p).isFile()) {
      return p;
    }
  }
  return null;
}

function findObfuscarConsole() {
  const candidates = process.platform === "win32"
    ? ["obfuscar.console.exe", "obfuscar.console"]
    : ["obfuscar.console"];
  const onPath = findOnPath(candidates);
  if (onPath) {
    return { bin: onPath, tmpToolDir: null };
  }

  const homeTools = path.join(os.homedir(), ".dotnet", "tools");
  const inHome = findInDir(homeTools, candidates);
  if (inHome) {
    return { bin: inHome, tmpToolDir: null };
  }

  const envToolDir = (process.env.HNMO_OBFUSCAR_TOOL_DIR || "").trim();
  const cachedDir = envToolDir ? path.resolve(envToolDir) : null;
  if (cachedDir) {
    const inCache = findInDir(cachedDir, candidates);
    if (inCache) {
      return { bin: inCache, tmpToolDir: null };
    }
  }

  const installDir = cachedDir || fs.mkdtempSync(path.join(os.tmpdir(), "hnmo-obfuscar-tool-"));
  const tmpToolDir = cachedDir ? null : installDir;
  fs.mkdirSync(installDir, { recursive: true });
  execFileSync(
    "dotnet",
    ["tool", "install", "--tool-path", installDir, "Obfuscar.GlobalTool", "--version", "2.2.50"],
    { stdio: "inherit" }
  );
  const installedBin = findInDir(installDir, candidates);
  if (installedBin) {
    return { bin: installedBin, tmpToolDir };
  }
  throw new Error("obfuscar.console could not be located after installing Obfuscar.GlobalTool.");
}

function parseVersionTuple(verStr) {
  const nums = verStr.match(/\d+/g) || [];
  return nums.slice(0, 4).map((n) => Number.parseInt(n, 10));
}

function compareVersions(a, b) {
  const len = Math.max(a.length, b.length);
  for (let i = 0; i < len; i++) {
    const av = a[i] ?? 0;
    const bv = b[i] ?? 0;
    if (av !== bv) return av - bv;
  }
  return 0;
}

function discoverRuntimeSearchPaths(inDir, includeDesktop, netMajor) {
  const paths = [inDir];
  if (
    fs.existsSync(path.join(inDir, "System.Private.CoreLib.dll")) &&
    fs.existsSync(path.join(inDir, "Microsoft.AspNetCore.dll")) &&
    (!includeDesktop || fs.existsSync(path.join(inDir, "System.Windows.Forms.dll")))
  ) {
    return paths;
  }

  const stdout = execFileSync("dotnet", ["--list-runtimes"], { encoding: "utf8" });
  const needed = ["Microsoft.NETCore.App", "Microsoft.AspNetCore.App"];
  if (includeDesktop) {
    needed.push("Microsoft.WindowsDesktop.App");
  }

  for (const fwName of needed) {
    const matches = [];
    for (const rawLine of stdout.split(/\r?\n/)) {
      const line = rawLine.trim();
      if (!line.startsWith(`${fwName} `)) continue;
      const m = /^(\S+)\s+(\S+)\s+\[(.+)\]$/.exec(line);
      if (!m || m[1] !== fwName || !m[2].startsWith(`${netMajor}.`)) continue;
      const cand = path.join(m[3], m[2]);
      if (fs.existsSync(cand) && fs.statSync(cand).isDirectory()) {
        matches.push({ ver: parseVersionTuple(m[2]), dir: cand });
      }
    }
    if (matches.length > 0) {
      matches.sort((x, y) => compareVersions(x.ver, y.ver));
      const chosen = matches[matches.length - 1].dir;
      if (!paths.includes(chosen)) {
        paths.push(chosen);
      }
    }
  }
  return paths;
}

function parseModuleNames(templateXml) {
  const modules = [];
  const regex = /<Module\b[^>]*file="([^"]+)"/g;
  let m;
  while ((m = regex.exec(templateXml)) !== null) {
    const raw = m[1].replace("$(InPath)/", "").replace("$(InPath)\\", "");
    modules.push(path.basename(raw));
  }
  return modules;
}

function parseArgs(argv) {
  const parsed = { config: null, inDir: null, desktop: false, netMajor: "10", extraSearch: [], searchFile: null };
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === "--config") parsed.config = argv[++i];
    else if (arg === "--in-dir") parsed.inDir = argv[++i];
    else if (arg === "--desktop") parsed.desktop = true;
    else if (arg === "--net-major") parsed.netMajor = argv[++i];
    else if (arg === "--extra-search") parsed.extraSearch.push(argv[++i]);
    else if (arg === "--search-file") parsed.searchFile = argv[++i];
    else throw new Error(`Unknown argument: ${arg}`);
  }
  if (!parsed.config || !parsed.inDir) {
    throw new Error("Usage: run-obfuscar.mjs --config <template.xml.in> --in-dir <dir> [--desktop] [--net-major 10] [--extra-search <dir>] [--search-file <file>]");
  }
  return parsed;
}

function main() {
  const args = parseArgs(process.argv.slice(2));
  const templatePath = path.resolve(args.config);
  const inDir = path.resolve(args.inDir);
  if (!fs.existsSync(templatePath)) throw new Error(`Obfuscar template not found: ${templatePath}`);
  if (!fs.existsSync(inDir)) throw new Error(`Input directory not found: ${inDir}`);

  const templateText = fs.readFileSync(templatePath, "utf8");
  const modules = parseModuleNames(templateText);
  if (modules.length === 0) throw new Error(`No <Module> entries found in ${templatePath}`);

  const missingInputs = modules.filter((m) => !fs.existsSync(path.join(inDir, m)));
  if (missingInputs.length > 0) {
    throw new Error(`Expected assembly(s) missing in ${inDir}: ${missingInputs.join(", ")}`);
  }

  const extraCandidates = [...args.extraSearch];
  if (args.searchFile && fs.existsSync(args.searchFile)) {
    for (const line of fs.readFileSync(args.searchFile, "utf8").split(/\r?\n/)) {
      const trimmed = line.trim();
      if (trimmed) extraCandidates.push(trimmed);
    }
  }

  const searchPaths = discoverRuntimeSearchPaths(inDir, args.desktop, args.netMajor);
  for (const extra of extraCandidates) {
    const resolved = path.resolve(extra);
    if (fs.existsSync(resolved) && fs.statSync(resolved).isDirectory() && !searchPaths.includes(resolved)) {
      searchPaths.push(resolved);
    }
  }

  const searchXml = searchPaths
    .map((p) => `  <AssemblySearchPath path="${escapeXmlAttr(p)}" />`)
    .join("\n");

  const { bin: obfBin, tmpToolDir } = findObfuscarConsole();
  const workDir = fs.mkdtempSync(path.join(os.tmpdir(), "hnmo-obf-work-"));
  const outDir = path.join(workDir, "out");
  fs.mkdirSync(outDir, { recursive: true });

  try {
    const rendered = templateText
      .replaceAll("__IN_PATH__", escapeXmlAttr(inDir))
      .replaceAll("__OUT_PATH__", escapeXmlAttr(outDir))
      .replaceAll("__SEARCH_PATHS__", searchXml);

    const cfgFile = path.join(workDir, "obfuscar.xml");
    fs.writeFileSync(cfgFile, rendered, "utf8");

    execFileSync(obfBin, [cfgFile], { stdio: "inherit" });

    for (const mod of modules) {
      const outAsm = path.join(outDir, mod);
      if (!fs.existsSync(outAsm)) {
        throw new Error(`Obfuscar did not produce ${mod} in ${outDir}`);
      }
      fs.copyFileSync(outAsm, path.join(inDir, mod));
      console.log(`Obfuscated ${mod} (${fs.statSync(outAsm).size} bytes)`);
    }
  } finally {
    fs.rmSync(workDir, { recursive: true, force: true });
    if (tmpToolDir) {
      fs.rmSync(tmpToolDir, { recursive: true, force: true });
    }
  }
}

try {
  main();
} catch (err) {
  console.error(`ERROR: ${err instanceof Error ? err.message : String(err)}`);
  process.exit(1);
}
