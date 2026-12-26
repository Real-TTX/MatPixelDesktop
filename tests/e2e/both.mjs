// A picture made in the program goes on in the browser and comes back, and both show the same pixels: node both.mjs <address of a running MatPixel> [--shots <folder>]
// MATPIXEL_WEB=<checkout of MatPixel> takes the page of the program from there.
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { check, checked, launch, start, watch } from './lib.mjs';

const web = process.argv[2], at = process.argv.indexOf('--shots');
if (!web?.startsWith('http')) throw new Error('node both.mjs <address of a running MatPixel>');
const shots = at > 0 ? path.resolve(process.argv[at + 1]) : null;
if (shots) mkdirSync(shots, { recursive: true });

const ready = (page) => page.waitForSelector('#mp-editor[data-ready]', { timeout: 30000 });
const idle = (page) => page.waitForFunction(() => matpixel.doc && !matpixel.busy && matpixel.engine.doc === matpixel.doc);
/** The size, a number made of every pixel and the layers: what somebody sees. */
const seen = (page) => page.evaluate(async () => {
  const { engine, doc } = matpixel;
  let sum = 0;
  await engine.prepare(doc);
  await engine.tiles(doc, (place, bytes) => {
    let one = 7;
    for (const byte of bytes) one = (one * 31 + byte) | 0;
    sum = (sum + Math.imul(one, place.x + place.y * 7 + 1)) | 0;
  });
  return `${doc.width} x ${doc.height}, ${sum}: ${doc.layers.map((layer) => `${layer.kind} ${layer.name}`).join(', ')}`;
});
const drag = async (page, from, to) => {
  const box = await page.locator('.mp-canvas').boundingBox();
  await page.mouse.move(box.x + from[0], box.y + from[1]);
  await page.mouse.down();
  await page.mouse.move(box.x + to[0], box.y + to[1], { steps: 8 });
  await page.mouse.up();
  await idle(page);
};

const browser = await launch();
const program = await start();
try {
  const context = await browser.newContext({ viewport: { width: 1440, height: 860 }, locale: 'de-DE', acceptDownloads: true });
  const desk = await context.newPage();
  const problems = watch(desk);
  await desk.goto(program.address);
  await ready(desk);

  // ---- in the program: a stroke, a text with a shadow, an adjustment ------------------------------------------------------------------
  await desk.keyboard.press('Alt+n');
  const sides = desk.locator('dialog[open] input[type=number]');
  await sides.nth(0).fill('900');
  await sides.nth(1).fill('600');
  await desk.keyboard.press('Enter');
  await desk.locator('dialog[open]').waitFor({ state: 'detached' });
  await idle(desk);
  await desk.waitForFunction(() => matpixel.engine.view.z === 1);
  await desk.evaluate(() => { matpixel.setColour('fore', { r: 255, g: 84, b: 112 }); matpixel.setTool('brush'); matpixel.setSetting('size', 90); });
  await drag(desk, [500, 250], [800, 450]);
  await desk.evaluate(() => { matpixel.setColour('fore', { r: 20, g: 90, b: 200 }); matpixel.setTool('text'); });
  const canvas = await desk.locator('.mp-canvas').boundingBox();
  await desk.mouse.click(canvas.x + 420, canvas.y + 480);
  await desk.keyboard.type('Vom PC');
  await desk.keyboard.press('Escape');
  await desk.evaluate(() => document.fonts.ready.then(() => document.fonts.load('400 40px Inter')));
  await idle(desk);
  await desk.evaluate(async () => {
    const edit = await import('/js/pixel/ui/edit.js');
    edit.setEffects(matpixel, [{ type: 'shadow', x: 6, y: 8, blur: 10, opacity: 0.5 }]);
    edit.addAdjust(matpixel, 'curves');
  });
  await idle(desk);
  const own = path.join(program.data, 'Beide.matpixel');
  program.say('save ' + own);
  await desk.keyboard.press('Control+s');
  check(await program.has(() => existsSync(own)), 'the program saves a picture');
  await desk.waitForFunction(() => !matpixel.isUnsaved(matpixel.picture));
  const made = await seen(desk);

  // ---- in the browser: the same picture, and more of it -------------------------------------------------------------------------------
  const page = await context.newPage();
  const more = watch(page);
  await page.addInitScript(() => { delete window.showOpenFilePicker; delete window.showSaveFilePicker; });
  await page.goto(new URL('/Editor', web).href);
  await ready(page);
  const [chooser] = await Promise.all([page.waitForEvent('filechooser'), page.keyboard.press('Control+o')]);
  await chooser.setFiles(own);
  await idle(page);
  const opened = await seen(page);
  console.log('  ' + made + '\n  ' + opened);
  check(opened === made, 'the browser shows the same');
  await page.evaluate(async () => {
    const edit = await import('/js/pixel/ui/edit.js');
    matpixel.setColour('fore', { r: 10, g: 140, b: 60 });
    edit.addLayer(matpixel);
    edit.flip(matpixel, true);
    matpixel.setTool('shape');
    matpixel.setSetting('form', 'star');
  });
  await idle(page);
  await drag(page, [700, 150], [850, 300]);
  const [download] = await Promise.all([page.waitForEvent('download'), page.keyboard.press('Control+s')]);
  const changed = await seen(page);
  check(changed !== opened, 'somebody goes on in the browser');

  // ---- and back: the file lies where it was, the program sees that ---------------------------------------------------------------------
  writeFileSync(own, readFileSync(await download.path()));
  await desk.bringToFront();
  await desk.locator('dialog[open]').waitFor({ timeout: 15000 });
  await desk.locator('dialog[open] .mat-btn--primary').click();
  await desk.waitForFunction((count) => matpixel.doc.layers.length === count, await page.evaluate(() => matpixel.doc.layers.length));
  await idle(desk);
  const back = await seen(desk);
  console.log('  ' + changed + '\n  ' + back);
  check(back === changed, 'the program shows the same again');
  if (shots) { await desk.screenshot({ path: path.join(shots, 'both-program.png') }); await page.screenshot({ path: path.join(shots, 'both-browser.png') }); }
  const all = [...problems, ...more];
  if (all.length) console.log(all.join('\n'));
  check(all.length === 0, 'the pages complain about nothing');
} finally {
  await browser.close();
  await program.end();
  program.clear();
}
console.log(checked() + ' checks');
