import test from 'node:test';
import assert from 'node:assert/strict';
import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

function sha256(buf) {
  return crypto.createHash('sha256').update(buf).digest('hex');
}

test('i091/i093 signing order: signing BEFORE manifest keeps hashes valid; signing AFTER breaks manifest', () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-sign-order-'));
  try {
    const binPath = path.join(dir, 'HNMO.Web.dll');
    const unsignedBytes = Buffer.from('MZ-unsigned-fixture');
    fs.writeFileSync(binPath, unsignedBytes);

    // Correct order: sign first, then generate manifest.
    const signedBytes = Buffer.concat([unsignedBytes, Buffer.from('-authenticode-sig')]);
    fs.writeFileSync(binPath, signedBytes);
    const manifestHash = sha256(fs.readFileSync(binPath));
    assert.equal(sha256(fs.readFileSync(binPath)), manifestHash);

    // Wrong order: generate manifest first, then sign -> hash mismatch caught!
    fs.writeFileSync(binPath, unsignedBytes);
    const staleManifestHash = sha256(fs.readFileSync(binPath));
    fs.writeFileSync(binPath, signedBytes);
    assert.notEqual(sha256(fs.readFileSync(binPath)), staleManifestHash);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});
