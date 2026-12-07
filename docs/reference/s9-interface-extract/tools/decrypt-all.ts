import { decryptModulusPayload } from './modulusCipher';
import * as fs from 'node:fs';
const src = process.argv[2], out = process.argv[3];
fs.mkdirSync(out, { recursive: true });
let ok = 0, bad = 0; const kinds: Record<string, number> = {};
for (const f of fs.readdirSync(src)) {
  const ext = f.split('.').pop()!.toLowerCase();
  if (ext !== 'ozd' && ext !== 'ozg') continue;
  try {
    const body = decryptModulusPayload(new Uint8Array(fs.readFileSync(src + '/' + f)));
    const magic = Buffer.from(body.subarray(0, 4)).toString('latin1');
    kinds[ext + ':' + magic.replace(/[^\x20-\x7e]/g, '?')] = (kinds[ext + ':' + magic.replace(/[^\x20-\x7e]/g, '?')] || 0) + 1;
    fs.writeFileSync(out + '/' + f.replace(/\.(ozd|ozg)$/i, ext === 'ozd' ? '.dds' : '.gfx'), body);
    ok++;
  } catch (e) { bad++; console.log('fail', f, (e as Error).message); }
}
console.log('decrypted', ok, 'failed', bad); console.log(kinds);
