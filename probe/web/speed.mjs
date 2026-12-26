// node speed.mjs [layers …]: the measurement of the web editor (external/MatPixel/tests/e2e/speed-page.js) in the headless shell with the real graphics card.
import { createRequire } from 'node:module';
import { open } from './lib.mjs';
const { measure } = createRequire(import.meta.url)('../../external/MatPixel/tests/e2e/speed-page.js');
for (const layers of process.argv.slice(2).map(Number)) {
  const { page, close } = await open();
  const { undo, error, card, picture, canvas, layers: count, ...rest } = await page.evaluate(measure, { layers });
  await close();
  console.log(`web ${count} layers`);
  for (const [name, s] of Object.entries(rest)) console.log(`  ${name}: ${Object.entries(s).map(([k, v]) => `${k} ${v}`).join(', ')}`);
}
