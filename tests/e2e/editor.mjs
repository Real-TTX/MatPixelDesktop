// The editor of MatPixel in a real browser with the service of this program behind it: node editor.mjs [--shots <folder>]
// MATPIXEL_WEB=<checkout of MatPixel> takes the page from there instead of the packed files.
import { existsSync, mkdirSync, readFileSync, readdirSync, statSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import { check, checked, launch, start, watch } from './lib.mjs';

const at = process.argv.indexOf('--shots');
const shots = at > 0 ? path.resolve(process.argv[at + 1]) : null;
if (shots) mkdirSync(shots, { recursive: true });
/** Two by two pixels. */
const picture = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAEElEQVR4nGP4z8AARAwQCgAf7gP9i18U1AAAAABJRU5ErkJggg==', 'base64');
const states = (program) => program.lines.filter((line) => line.startsWith('STATE ')).map((line) => JSON.parse(line.slice(6)));

const browser = await launch();
let program = await start();
try {
  const context = await browser.newContext({ viewport: { width: 1440, height: 860 }, locale: 'de-DE' });
  const page = await context.newPage();
  const problems = watch(page);
  const shot = async (name) => { if (shots) await page.screenshot({ path: path.join(shots, name + '.png') }); };
  const enter = async () => {
    await page.goto(program.address, { waitUntil: 'load' });
    await page.waitForSelector('[data-ready="true"]', { timeout: 30000, state: 'attached' }).catch((error) => { throw new Error([error.message, ...problems].join('\n')); });
  };
  const isGood = (allowed = /^$/) => {
    const left = problems.splice(0).filter((text) => !allowed.test(text));
    if (left.length) console.log(left.join('\n'));
    check(left.length === 0, 'the page complains about nothing');
  };

  console.log('the page comes from ' + program.web);
  await enter();
  check(page.url().endsWith('/Editor'), 'the key does not stay in the address');
  check((await page.evaluate(() => JSON.parse(document.getElementById('mp-config').textContent).host.name)) === 'MatPixel', 'the page knows its host');
  check((await page.evaluate(() => navigator.serviceWorker?.getRegistrations().then((all) => all.length) ?? 0)) === 0, 'no service worker');
  await shot('1-editor');

  // ---- the head, which the window draws ----------------------------------------------------------------------------------------------
  const heads = () => program.lines.filter((line) => line.startsWith('HEAD ')).map((line) => JSON.parse(line.slice(5)));
  const head = (isSo, what) => program.has(() => heads().at(-1) && isSo(heads().at(-1))).then((is) => check(is, what));
  const menus = JSON.parse(await program.line('MENUS'));
  check(menus.Menus.length === 8 && menus.Keys['ctrl+z'] === 'undo', 'the program knows the menus and the keys');
  check((await page.locator('.mp-head').count()) === 0, 'and the page has no header of its own');
  await head((now) => now.Off.includes('save') && now.Pictures.length === 0, 'there is nothing to save yet');
  program.say('run new');
  const asked = await program.question();
  check(asked.Kind === 'dialog' && asked.Fields.every((field) => field.IsWhole) && asked.Buttons[0].Look === 'main', 'an entry of the program asks something, which the window draws');
  await head((now) => now.Typing === 'dialog', 'and nothing else happens meanwhile');
  check((await page.locator('dialog').count()) === 0, 'the page has no dialog of its own');
  program.say(`value ${asked.Id} width 800`);
  check(await program.has(() => program.last('ANSWERS').Answers.at(-1)?.Values.width === 800), 'a value of it');
  await program.answer('ok');
  await program.quiet();
  await head((now) => now.Pictures.length === 1 && now.Active === now.Pictures[0].Id && !now.Off.includes('save'), 'a new picture');
  check((await program.line('SMALL')).startsWith(heads().at(-1).Active), 'and a small one of it');
  program.say('run addLayer');
  await head((now) => now.Pictures[0].Unsaved && !now.Off.includes('undo'), 'a layer from the menu');
  program.say('run undo');
  await head((now) => now.Off.includes('undo') && !now.Off.includes('redo'), 'taken back');
  // ---- the tools, which the window draws, too ---------------------------------------------------------------------------------------
  const tool = (isSo, what) => program.has(() => { const now = program.lines.filter((line) => line.startsWith('TOOL ')).at(-1); return now && isSo(JSON.parse(now.slice(5))); }).then((is) => check(is, what));
  const { Tools: tools } = JSON.parse(await program.line('TOOLS'));
  check(tools.length === 12 && tools.every((one) => one.Options.every((option) => option.IsWhole)), 'the tools come with their options');
  check((await page.locator('.mp-bar--tools, .mp-bar--options, .mp-bar--zoom').count()) === 0, 'and the page has no bars of its own');
  program.say('tool eraser');
  await tool((now) => now.Id === 'eraser' && now.N > 2, 'a tool of the window');
  program.say('set eraser size 321');
  await tool((now) => now.Values.size === 321, 'and a value');
  check((await page.evaluate(() => [matpixel.tool, matpixel.tools.eraser.size].join())) === 'eraser,321', 'both are in the page');
  program.say('run zoomIn');
  await tool((now) => /^\d+ %$/.test(now.Zoom) && now.Zoom !== '100 %', 'the zoom');
  // ---- colour, layers and history ---------------------------------------------------------------------------------------------------
  const last = (word) => { const now = program.lines.filter((line) => line.startsWith(word + ' ')).at(-1); return now && JSON.parse(now.slice(word.length + 1)); };
  const layers = (isSo, what) => program.has(() => { const now = last('LAYERS'); return now && isSo(now); }).then((is) => check(is, what));
  const side = JSON.parse(await program.line('SIDE'));
  check(side.IsWhole !== false && side.Blends.length === 17 && side.Layers.length === 7, 'the column comes with its words and buttons');
  check((await page.locator('#mp-editor.is-sideless').count()) === 1, 'and the page has none of its own');
  program.say('paint fore #12ab34');
  await tool((now) => now.Colours[0].Colour === '#12ab34', 'a colour');
  program.say('run addLayer');
  await layers((now) => now.Rows.length === 2 && now.Active === now.Rows[0].Id, 'a new layer, the topmost first');
  const [upper, lower] = last('LAYERS').Rows.map((row) => row.Id);
  program.say(`mix ${upper} opacity 0.4`);
  await layers((now) => now.Opacity === 0.4 && now.Rows[0].Info.includes('40'), 'its opacity');
  program.say(`move ${upper} ${lower} below`);
  await layers((now) => now.Rows[1].Id === upper, 'one below the other');
  program.say(`layer ${lower} activate`);
  await layers((now) => now.Active === lower, 'the active one');
  program.say('small ' + last('LAYERS').Rows[0].Picture);
  check(Number((await program.line('LAYER')).split(' ')[1]) > 50, 'and what is on it');
  program.say('step 0');
  await layers((now) => now.Rows.length === 1, 'back to the first step');
  check(last('HISTORY').Index === 0 && last('HISTORY').Steps.length === 4, 'which the history shows');
  // ---- the values beside the picture -------------------------------------------------------------------------------------------------
  program.say('run adjustLevels');
  const values = (isSo, what) => program.has(() => { const [card, now] = [last('CARD'), last('VALUES')]; return card && now?.Id === card.Id && isSo(now.Values, card); }).then((is) => check(is, what));
  await values((now, card) => card.Kind === 'adjust' && now.gamma === 1 && card.Fields.every((field) => field.IsWhole), 'the values of an adjustment');
  check(await program.has(() => last('COUNTS')?.Id === last('CARD').Id && last('COUNTS').Heights.all.length === 256), 'and how bright the picture is');
  program.say(`value ${last('CARD').Id} gamma 1.5`);
  await values((now) => now.gamma === 1.5, 'one of them changes');
  check((await page.locator('.mp-card').count()) === 0, 'and the page has no card of its own');
  program.say(`press ${last('CARD').Id} close`);
  check(await program.has(() => last('CARD') === null), 'closed');
  program.say('shut ' + heads().at(-1).Active);
  await program.answer('other', (form) => form.Buttons.length === 3);
  await head((now) => now.Pictures.length === 0, 'closed');

  // ---- the way of a picture through the editor --------------------------------------------------------------------------------------
  check(await page.evaluate(() => !!window.matpixel?.host), 'and works with it');
  const [photo, own] = [path.join(program.data, 'Größe & Maß.png'), path.join(program.data, 'Größe & Maß.matpixel')];
  writeFileSync(photo, picture);
  const state = (isSo, what) => program.has(() => states(program).at(-1) && isSo(states(program).at(-1))).then((is) => check(is, what));
  program.say('open ' + photo);
  await state((now) => now.Pictures === 1 && now.Name === 'Größe & Maß', 'a file of the program opens in the editor');
  program.say('save ' + own);
  await page.keyboard.press('Control+s');
  check((await program.line('SAVE')) === 'matpixel Größe & Maß', 'saving asks for a name');
  check(await program.has(() => existsSync(own)) && readFileSync(own).subarray(0, 2).toString() === 'PK', 'then it lies in the folder');
  await state((now) => now.Pictures === 1 && now.Unsaved === 0, 'and nothing is unsaved');
  await shot('2-saved');

  // Somebody else on the NAS.
  writeFileSync(own, Buffer.concat([readFileSync(own), Buffer.from('x')]));
  await program.question();
  check(true, 'a change by somebody else is a question');
  await shot('3-changed');
  // The question stays: nobody has to answer it before the program can end.
  const began = Date.now();
  program.say('close');
  check((await program.line('CLOSED')) === 'True', `the editor finishes before the program ends, also with a question open (${Date.now() - began} ms)`);
  const size = statSync(own).size;
  // The page goes with its program; left open it would knock at the next one with the old key.
  await page.goto('about:blank');
  await program.end();
  program = await start(program.data);
  await enter();
  await state((now) => now.Pictures === 1, 'after a restart the picture is there again');
  await program.question();
  check(statSync(own).size === size, 'with its file, which nobody has written over');
  await shot('4-again');
  await program.answer('cancel');
  await program.quiet();
  isGood();

  // ---- a photo of MatPhoto on this computer: docs/EDIT.md of MatPixel, "On one computer" ----------------------------------------------------
  const order = path.join(program.data, 'Auftrag'), inOrder = (name) => path.join(order, name);
  mkdirSync(order);
  writeFileSync(inOrder('photo.png'), picture);
  writeFileSync(inOrder('order.mpedit'), JSON.stringify({ version: 1, app: 'MatPhoto', photo: 'photo.png', fileName: 'IMG_2041.CR3', title: 'IMG_2041 (bearbeitet)', place: 'Sommer 2026', saves: ['jpg', 'png'] }));
  program.say('open ' + inOrder('order.mpedit'));
  await state((now) => now.Name === 'IMG_2041', 'the order of MatPhoto opens its photo');
  await head((now) => now.Main.Id === 'give' && now.Main.Text === 'In MatPhoto speichern', 'the first button gives it back');
  await shot('5-order');
  // the program puts a new one in its place: for a moment there may be none
  const result = () => { try { return readFileSync(inOrder('result.json'), 'utf8'); } catch { return null; } };
  const given = async () => {
    const before = result();
    let told;
    program.say('run give');
    await program.has(() => (told = result()) && told !== before);
    await page.waitForFunction(() => !matpixel.busy && !matpixel.isUnsaved(matpixel.picture));
    const { file, at } = JSON.parse(told);
    return { file, at: Date.parse(at), bytes: readFileSync(inOrder(file)) };
  };
  const first = await given();
  check(first.file === 'result.jpg' && first.bytes.subarray(0, 3).toString('hex') === 'ffd8ff', 'the copy lies beside the order');
  await page.evaluate(async () => {
    const { fillWith } = await import('/js/pixel/ui/edit.js');
    matpixel.setColour('fore', { r: 20, g: 90, b: 200 });
    await fillWith(matpixel);
  });
  await state((now) => now.Unsaved === 1, 'somebody goes on');
  const second = await given();
  check(second.file === 'result.jpg' && !second.bytes.equals(first.bytes) && second.at > first.at, 'and saving again is told again');
  check(readFileSync(inOrder('photo.png')).equals(picture) && !readdirSync(order).some((name) => !['order.mpedit', 'photo.png', 'result.jpg', 'result.json'].includes(name)), 'the photo stays as it is, and nothing else is left');
  isGood();

  // ---- what the contract promises, asked by a page of the same origin that is no editor -----------------------------------------------
  await page.goto(new URL('/offline.html', program.address).href);
  const call = (method, address, body, headers = {}) => page.evaluate(async ([method, address, body, headers]) => {
    const answer = await fetch(address, { method, headers: { 'X-MatPixel': '1', ...headers, ...(body && !Array.isArray(body) ? { 'Content-Type': 'application/json' } : {}) }, body: Array.isArray(body) ? new Uint8Array(body) : body ? JSON.stringify(body) : undefined });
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

  const file = path.join(program.data, 'Zwei & zwei.png');
  program.say('save ' + file);
  const put = (id, stamp) => call('PUT', '/host/files/' + id, [...picture], { 'X-Stamp': stamp });
  const made = (await call('POST', '/host/save-as', { name: 'Zwei & zwei', type: 'png' })).body;
  check(made.name === 'Zwei & zwei.png' && made.stamp === '', 'a new file has a name and no stamp');
  const saved = await put(made.id, '');
  check(saved.status === 200 && saved.body.size === picture.length, 'it is written');
  const read = await call('GET', '/host/files/' + made.id);
  check(read.body === picture.length && read.stamp === saved.body.stamp && decodeURIComponent(read.name) === 'Zwei & zwei.png', 'and read again');
  await call('POST', '/host/state', { name: 'Zwei', pictures: 1, unsaved: 0, busy: false, files: [{ id: made.id, stamp: saved.body.stamp }] });
  check(await program.has(() => states(program).at(-1)?.Name === 'Zwei'), 'the program knows what is open');
  writeFileSync(file, 'somebody else');
  check((await told('changed')).data.file.id === made.id, 'a change by somebody else is told');
  check((await put(made.id, saved.body.stamp)).status === 409, 'and never written over');
  program.say('close');
  await told('close');
  await call('POST', '/host/closed', {});
  check((await program.line('CLOSED')) === 'True', 'the program ends when the page says so');
  await page.evaluate(() => window.line.close());
  isGood(/\b409\b/);

  // A foreign page gets nothing.
  const stranger = await (await browser.newContext()).newPage();
  check((await stranger.goto(new URL('/Editor', program.address).href)).status() === 403, 'another browser is refused');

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
