// node pixels.mjs <folder of "NativeCanvas pixels">: draws the same pictures with the web editor and compares every pixel.
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { open } from './lib.mjs';

const folder = path.resolve(process.argv[2]);
const { page, close } = await open();
const pictures = await page.evaluate(createRequire(import.meta.url)("./pixels-page.cjs").pictures);
await close();
const { card, ...rest } = pictures, web = `${folder}-web`;
mkdirSync(web, { recursive: true });
console.log(`web: ${card}`);
let worst = 0;
for (const [name, text] of Object.entries(rest)) {
  const theirs = Buffer.from(text, 'base64'), ours = readFileSync(path.join(folder, `${name}.rgba`));
  writeFileSync(path.join(web, `${name}.rgba`), theirs);
  if (theirs.length !== ours.length) throw new Error(`${name}: ${ours.length} bytes instead of ${theirs.length}`);
  let most = 0, other = 0;
  for (let i = 0; i < ours.length; i += 4) {
    const by = Math.max(...[0, 1, 2, 3].map((c) => Math.abs(ours[i + c] - theirs[i + c])));
    if (by) other++;
    if (by > most) most = by;
  }
  worst = Math.max(worst, most);
  console.log(`${name}: ${other ? `${other} of ${ours.length / 4} pixels differ, by ${most} at most` : 'the same'}`);
}
console.log(worst === 0 ? 'every pixel is the same' : `the largest difference is ${worst} of 255`);
