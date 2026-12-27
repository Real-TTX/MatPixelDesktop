// The program with a real MatPixel server: node server.mjs <address of a running MatPixel> [--shots <folder>]
// It connects like a person does (the code is allowed in another browser), opens and saves there, and disconnects again. The account is the test account, the first one of an empty server.
// MATPIXEL_WEB=<checkout of MatPixel> takes the page of the program from there.
import { mkdirSync } from 'node:fs';
import path from 'node:path';
import { check, checked, launch, start, watch } from './lib.mjs';

const web = process.argv[2], at = process.argv.indexOf('--shots');
if (!web?.startsWith('http')) throw new Error('node server.mjs <address of a running MatPixel>');
const shots = at > 0 ? path.resolve(process.argv[at + 1]) : null;
if (shots) mkdirSync(shots, { recursive: true });
const person = { email: 'admin@example.com', password: 'Start12345' }, name = `Vom PC ${Date.now().toString(36)}`;

const browser = await launch();
const program = await start();
try {
  // ---- somebody at the server, in a browser of their own ---------------------------------------------------------------------------
  const page = await (await browser.newContext({ viewport: { width: 1280, height: 800 }, locale: 'de-DE' })).newPage();
  const more = watch(page);
  await page.goto(new URL('/Account/Login?local=1', web).href);
  if (page.url().includes('/Account/Register')) await page.fill('[name=DisplayName]', 'Admin');
  await page.fill('[name=Email]', person.email);
  await page.fill('[name=Password]', person.password);
  await Promise.all([page.waitForURL((url) => !url.pathname.startsWith('/Account/')), page.click('button[type=submit].mat-btn--primary')]);
  const pictures = async () => (await page.evaluate(async (q) => (await fetch('/api/apps/v1/places/mine/items?q=' + encodeURIComponent(q), { headers: { 'X-MatPixel': '1' } })).json(), name)).items;

  // ---- the program connects ----------------------------------------------------------------------------------------------------------
  const desk = await (await browser.newContext({ viewport: { width: 1440, height: 860 }, locale: 'de-DE' })).newPage();
  const problems = watch(desk);
  const shot = async (what) => { if (shots) await desk.screenshot({ path: path.join(shots, `server-${what}.png`) }); };
  const idle = () => desk.waitForFunction(() => matpixel.doc && !matpixel.busy && matpixel.engine.doc === matpixel.doc);
  const saved = () => desk.waitForFunction(() => !matpixel.busy && !matpixel.isUnsaved(matpixel.picture));
  await desk.goto(program.address);
  await desk.waitForSelector('#mp-editor[data-ready]', { timeout: 30000 });
  check((await desk.evaluate(() => matpixel.places.list.length)) === 0, 'no places before somebody connects');
  program.say('connect server ' + web);
  const [code, allow] = (await program.line('CODE')).split(' ');
  await page.goto(allow);
  check((await page.locator('[data-device-code]').innerText()) === code, 'the browser shows the code of the program');
  await page.click('button[name=do][value=allow]');
  check((await program.line('CONNECTED')) === person.email, 'and the program knows who allowed it');
  await desk.waitForFunction(() => matpixel.places.list.length === 1);
  check(true, 'the open editor has the new place');

  // ---- a picture goes there -------------------------------------------------------------------------------------------------------------
  const fill = (colour) => desk.evaluate(async (hex) => {
    const { fillWith } = await import('/js/pixel/ui/edit.js'), { fromHex } = await import('/js/pixel/core/color.js');
    matpixel.setColour('fore', fromHex(hex));
    await fillWith(matpixel);
  }, colour).then(idle);
  await desk.evaluate((title) => matpixel.create({ name: title, width: 640, height: 400, background: { r: 255, g: 255, b: 255 } }), name);
  await idle();
  await fill('#145ac8');
  program.say('put');
  await desk.keyboard.press('Control+s');
  check((await program.line('SAVE')) === 'matpixel ' + name, 'the window asks where it goes');
  await saved();
  const file = await desk.evaluate(() => ({ ...matpixel.picture.file }));
  check(file.kind === 'host' && file.name === `${name}.matpixel` && file.place?.kind === 'server', 'a new picture is saved at the server');
  await fill('#0a8c3c');
  await desk.keyboard.press('Control+s');
  await desk.waitForFunction((before) => matpixel.picture.file.stamp !== before, file.stamp);
  await saved();
  const there = await pictures();
  check(there.length === 1, 'saving again is the same picture');

  // ---- somebody else changes it there -------------------------------------------------------------------------------------------------------
  await page.goto(new URL('/Editor', web).href);
  await page.waitForSelector('#mp-editor[data-ready]', { timeout: 30000 });
  await page.waitForFunction(() => matpixel.places.list.length === 1);
  await page.evaluate(async (key) => {
    const files = await matpixel.places.open(matpixel.places.list[0].id, [key]), { fillWith } = await import('/js/pixel/ui/edit.js'), { fromHex } = await import('/js/pixel/core/color.js');
    await matpixel.open(files);
    matpixel.setColour('fore', fromHex('#e67800'));
    await fillWith(matpixel);
  }, there[0].key);
  await page.waitForFunction(() => matpixel.doc && !matpixel.busy && matpixel.engine.doc === matpixel.doc);
  check(JSON.stringify(await page.evaluate(() => [...matpixel.engine.pixel(5, 5)])) === '[230,120,0,255]', 'the browser opens what the program saved');
  // Changed here before it is saved there: the program looks every thirty seconds and would ask first.
  await fill('#c81e3c');
  await page.keyboard.press('Control+s');
  await page.waitForFunction(() => !matpixel.busy && !matpixel.isUnsaved(matpixel.picture));
  await desk.keyboard.press('Control+s');
  const { Buttons: buttons } = await program.question();
  check(true, 'what somebody else saved there is not simply replaced');
  await shot('changed');
  // The program may have looked just before: then what is there now is offered already.
  const isDanger = (form) => form.Buttons.some((button) => button.Look === 'danger');
  if (isDanger({ Buttons: buttons })) await program.answer('cancel');
  // What is there now is offered: at once when the program has looked while it was saved, else the next time it looks.
  await program.question((form) => !isDanger(form), 60);
  await program.answer('ok');
  await program.quiet();
  await desk.waitForFunction(() => !matpixel.busy && !matpixel.isUnsaved(matpixel.picture));
  const orange = async () => JSON.stringify(await desk.evaluate(() => [...matpixel.engine.pixel(5, 5)])) === '[230,120,0,255]';
  await idle();
  check(await orange(), 'the program takes what the browser saved');

  // ---- and it is opened from there ------------------------------------------------------------------------------------------------------------
  program.say('take ' + name.toLowerCase());
  await desk.keyboard.press('Control+o');
  const [found, bytes] = (await program.line('FOUND')).split(' ').map(Number);
  check(found === 1 && bytes > 100, 'the program finds it, with its small picture');
  await desk.evaluate(async () => { const { isAsking } = await import('/js/pixel/ui/dialog.js'); while (isAsking()) await new Promise((go) => setTimeout(go, 40)); });
  await idle();
  await shot('open');
  check(await orange() && await desk.evaluate(() => !matpixel.isUnsaved(matpixel.picture)), 'and opens it');

  // ---- a link --------------------------------------------------------------------------------------------------------------------------------------
  await desk.evaluate(async () => { const { run } = await import('/js/pixel/ui/commands.js'); run(matpixel, 'share'); });
  const link = await program.line('LINK');
  const visitor = await (await browser.newContext()).newPage();
  await visitor.goto(link);
  await visitor.waitForFunction(() => document.querySelector('.mp-view img')?.naturalWidth > 0);
  check(true, 'whoever has the link of the program sees the picture');
  program.say('unlink');
  await program.line('UNLINKED');
  check((await visitor.goto(link)).status() === 410, 'until it ends');
  await visitor.context().close();

  // ---- the end: the server forgets this computer ---------------------------------------------------------------------------------------------------
  await page.goto(new URL('/Account/Devices', web).href);
  const devices = () => page.locator('tr[data-device]').count();
  const before = await devices();
  program.say('disconnect');
  await program.line('DISCONNECTED');
  await desk.waitForFunction(() => matpixel.places.list.length === 0);
  check(true, 'the place is gone from the editor');
  await page.reload();
  check((await devices()) < before, 'the server has forgotten the computer');
  check((await pictures()).length === 1, 'and keeps the picture');

  const all = [...problems, ...more].filter((text) => !/\b409\b/.test(text));
  if (all.length) console.log(all.join('\n'));
  check(all.length === 0, 'the pages complain about nothing');
} finally {
  await browser.close();
  await program.end();
  program.clear();
}
console.log(checked() + ' checks');
