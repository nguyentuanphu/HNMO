// Wave 3 regression guard for EN/VI startup error dialogs (same-folder server/client & office PC GPU fallback).

import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import test from "node:test";

test("Wave3 StartupErrorDialogs C++ source covers same-folder integrity and Office GPU fallback in EN and VI", () => {
  const cppPath = path.resolve("client/src/source/Core/Utilities/StartupErrorDialogs.cpp");
  const src = fs.readFileSync(cppPath, "utf8");

  assert.match(src, /Client integrity verification failed/, "Must include exact integrity verification error phrase");
  assert.match(src, /same folder/i, "EN same-folder dialog must explain server & client unpacked together");
  assert.match(src, /chung một thư mục/, "VI same-folder dialog must explain server & client unpacked together");
  assert.match(src, /Office Compat Mode/, "Both EN/VI GPU fallback dialogs must mention Office Compat Mode");
  assert.match(src, /Web Client/, "Both EN/VI GPU fallback dialogs must point to Web Client");
});
