/* The pictures of "NativeCanvas pixels", drawn by the web editor in its own page: every one as base64. */
async function pictures() {
  const app = window.matpixel, { engine } = app, { gpu } = engine, { gl } = gpu;
  const [d, { Snapshot }, { tileRect, allTiles }, { MODES }] = await Promise.all(['document', 'snapshot', 'tiles', 'blend'].map((n) => import(`/js/pixel/core/${n}.js`)));
  const noise = (width, height, layers, modes) => d.makeDocument(width, height, Array.from({ length: layers }, (_, l) => {
    const tiles = new Map();
    for (const key of allTiles(width, height)) {
      const r = tileRect(key, width, height), bytes = new Uint8Array(r.w * r.h * 4), words = new Uint32Array(bytes.buffer);
      let x = (key + 1) * 7919 + l * 104729;
      for (let i = 0; i < words.length; i++) { x = (Math.imul(x, 1664525) + 1013904223) >>> 0; words[i] = l ? 0x80000000 | (x & 0x7f7f7f) : 0xff000000 | (x & 0xffffff); }
      tiles.set(key, Snapshot.from(r.w, r.h, bytes));
    }
    return d.makeLayer({ name: `Ebene ${l + 1}`, tiles, blend: modes[l % modes.length] });
  }));
  const out = {}, all = (parts) => { const bytes = new Uint8Array(parts.reduce((n, p) => n + p.length, 0)); let at = 0; for (const p of parts) { bytes.set(p, at); at += p.length; } return bytes; };
  const text = async (bytes) => (await new Promise((done) => { const reader = new FileReader(); reader.onload = () => done(reader.result); reader.readAsDataURL(new Blob([bytes])); })).split(',')[1];
  const flat = async (doc) => { const parts = []; const work = gpu.tiles(doc, (_, bytes) => { parts.push(bytes); }); const more = setInterval(() => gpu.poll(), 1); await work; clearInterval(more); return all(parts); };
  const made = noise(1500, 1100, 5, ['normal', 'multiply', 'overlay', 'softLight', 'colorBurn']), doc = { ...made, active: made.layers[2].id };
  await app.add(doc, 'Vergleich', { text: 'Vergleich', icon: 'file-new' });
  engine.resize(900, 660);
  engine.setView({ z: 0.6, x: 0, y: 0 });
  engine.frame();
  const point = (i) => ({ x: 100 + i * 32, y: 550 + 300 * Math.sin(i / 4), pressure: 0.2 + 0.8 * Math.abs(Math.sin(i / 7)) });
  engine.beginStroke({ erase: false, colour: [1, 0.33, 0.44], size: 90, hardness: 0.6, opacity: 0.8, pressure: true }, point(0));
  for (let i = 1; i <= 40; i++) { engine.moveStroke([point(i)]); if (i % 5 === 0) { engine.frame(); } }
  const view = gpu.target('view', 900, 660), painting = new Uint8Array(900 * 660 * 4);
  gl.bindFramebuffer(gl.FRAMEBUFFER, view.fbo);
  gl.readPixels(0, 0, 900, 660, gl.RGBA, gl.UNSIGNED_BYTE, painting);
  out.painting = await text(painting);
  engine.show(engine.endStroke().doc);
  engine.beginStroke({ erase: true, colour: [0, 0, 0], size: 60, hardness: 1, opacity: 1, pressure: false }, { x: 200, y: 900 });
  engine.moveStroke([{ x: 700, y: 300 }, { x: 1300, y: 800 }]);
  const { doc: done } = engine.endStroke();
  engine.settle();
  out.layer = await text(all(allTiles(1500, 1100).map((key) => d.activeLayer(done).tiles.get(key).now())));
  out.picture = await text(await flat(done));
  for (const mode of MODES) { out[`mode-${mode}`] = await text(await flat(noise(300, 200, 2, ['normal', mode]))); }
  out.card = gpu.name;
  return out;
}

if (typeof module !== "undefined") { module.exports = { pictures }; }
