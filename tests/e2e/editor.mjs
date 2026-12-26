// The editor of MatPixel in a real browser with the service of this program behind it: node editor.mjs [--shots <folder>]
// MATPIXEL_WEB=<checkout of MatPixel> takes the page from there instead of the packed files.
import { mkdirSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { check, checked, launch, start, watch } from './lib.mjs';

const at = process.argv.indexOf('--shots');
const shots = at > 0 ? path.resolve(process.argv[at + 1]) : null;
if (shots) mkdirSync(shots, { recursive: true });
const picture = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==';

const browser = await launch();
let program = await start();
try {
  const context = await browser.newContext({ viewport: { width: 1440, height: 860 }, locale: 'de-DE' });
  const page = await context.newPage();
  const problems = watch(page);
  const shot = async (name) => { if (shots) await page.screenshot({ path: path.join(shots, name + '.png') }); };

  console.log('the page comes from ' + program.web);
  await page.goto(program.address, { waitUntil: 'load' });
  await page.waitForSelector('[data-ready="true"]', { timeout: 30000, state: 'attached' }).catch((error) => { throw new Error([error.message, ...problems].join('\n')); });
  check(page.url().endsWith('/Editor'), 'the key does not stay in the address');
  check((await page.evaluate(() => JSON.parse(document.getElementById('mp-config').textContent).host.name)) === 'MatPixel', 'the page knows its host');
  check((await page.evaluate(() => navigator.serviceWorker?.getRegistrations().then((all) => all.length) ?? 0)) === 0, 'no service worker');
  await shot('1-editor');

  // What the contract promises, asked by a real page: the cookie, the header, the origin, the event stream.
  const call = (method, address, body, headers = {}) => page.evaluate(async ([method, address, body, headers]) => {
    const isPicture = typeof body === 'string' && body.startsWith('data:');
    const answer = await fetch(address, { method, headers: { 'X-MatPixel': '1', ...headers, ...(body && !isPicture ? { 'Content-Type': 'application/json' } : {}) }, body: isPicture ? await (await fetch(body).catch(() => null))?.blob() ?? Uint8Array.from(atob(body.split(',')[1]), (letter) => letter.charCodeAt(0)) : body ? JSON.stringify(body) : undefined });
    const type = answer.headers.get('Content-Type') ?? '';
    return { status: answer.status, stamp: answer.headers.get('X-Stamp'), name: answer.headers.get('X-Name'), type, body: type.includes('json') ? await answer.json() : (await answer.arrayBuffer()).byteLength };
  }, [method, address, body, headers]);
  check((await call('GET', '/host/fonts')).body.length > 5, 'the installed fonts');
  check((await call('GET', '/host/clipboard')).status === 204, 'nothing on the clipboard');
  await page.evaluate(() => {
    window.told = [];
    window.line = new EventSource('/host/events');
    for (const name of ['theme', 'open', 'new', 'paste', 'changed', 'close']) window.line.addEventListener(name, (event) => { if (event.data) window.told.push({ name, data: JSON.parse(event.data) }); });
  });
  const told = async (name) => (await page.waitForFunction((name) => window.told.find((item) => item.name === name), name, { timeout: 15000 })).jsonValue();
  check((await told('theme')).data.theme === 'system', 'the look comes with the connection');

  const file = path.join(program.data, 'Größe & Maß.png');
  program.say('save ' + file);
  // `fetch` of a data address is against the rules of the page, so the bytes are made in it.
  const bytes = Uint8Array.from(atob(picture.split(',')[1]), (letter) => letter.charCodeAt(0));
  const put = (address, stamp) => page.evaluate(async ([address, bytes, stamp]) => { const answer = await fetch(address, { method: 'PUT', headers: { 'X-MatPixel': '1', 'X-Stamp': stamp }, body: new Uint8Array(bytes) }); return { status: answer.status, body: await answer.json().catch(() => null) }; }, [address, [...bytes], stamp]);
  const made = (await call('POST', '/host/save-as', { name: 'Größe & Maß', type: 'png' })).body;
  check(made.name === 'Größe & Maß.png' && made.stamp === '', 'a new file has a name and no stamp');
  const saved = await put('/host/files/' + made.id, '');
  check(saved.status === 200 && saved.body.size === bytes.length, 'it is written');
  const read = await call('GET', '/host/files/' + made.id);
  check(read.body === bytes.length && read.stamp === saved.body.stamp && decodeURIComponent(read.name) === 'Größe & Maß.png', 'and read again');
  await call('POST', '/host/state', { name: 'Größe', pictures: 1, unsaved: 0, busy: false, files: [{ id: made.id, stamp: saved.body.stamp }] });
  check(await program.has((line) => line.startsWith('STATE ') && JSON.parse(line.slice(6)).Name === 'Größe'), 'the program knows what is open');
  writeFileSync(file, 'somebody else');
  check((await told('changed')).data.file.id === made.id, 'a change by somebody else is told');
  check((await put('/host/files/' + made.id, saved.body.stamp)).status === 409, 'and never written over');
  program.say('close');
  await told('close');
  await call('POST', '/host/closed', {});
  check((await program.line('CLOSED')) === 'True', 'the program ends when the page says so');
  await page.evaluate(() => window.line.close());

  // A foreign page gets nothing.
  const stranger = await (await browser.newContext()).newPage();
  check((await stranger.goto(new URL('/Editor', program.address).href)).status() === 403, 'another browser is refused');
  const expected = problems.filter((text) => !/\b409\b/.test(text));
  if (expected.length) console.log(expected.join('\n'));
  check(expected.length === 0, 'the page complains about nothing');

  // The same address after a restart: what the browser has kept is there again.
  await page.evaluate(() => localStorage.setItem('kept', 'yes'));
  const before = new URL(program.address).origin;
  await program.end();
  program = await start(program.data);
  check(new URL(program.address).origin === before, 'the same address after a restart');
  await page.goto(program.address, { waitUntil: 'load' });
  check((await page.evaluate(() => localStorage.getItem('kept'))) === 'yes', 'and the same storage');
  console.log(`ALL GOOD (${checked()})`);
} finally {
  await browser.close();
  await program.end();
  program.clear();
}
