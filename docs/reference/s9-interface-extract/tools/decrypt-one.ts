import { decryptModulusPayload } from './modulusCipher';
import * as fs from 'node:fs';
const dir = process.argv[2];
for (const name of process.argv.slice(3)) {
  const file = new Uint8Array(fs.readFileSync(dir + '/' + name));
  try {
    const out = decryptModulusPayload(file);
    const head = Buffer.from(out.subarray(0, 48)).toString('hex').replace(/(..)/g, '$1 ');
    const ascii = Buffer.from(out.subarray(0, 64)).toString('latin1').replace(/[^\x20-\x7e]/g, '.');
    console.log(name, 'file', file.length, '-> body', out.length);
    console.log('  hex  ', head);
    console.log('  ascii', ascii);
    fs.writeFileSync('out_' + name + '.bin', out);
  } catch (e) { console.log(name, 'ERROR', (e as Error).message); }
}
