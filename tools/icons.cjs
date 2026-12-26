#!/usr/bin/env node
/*
 * tools/icons.cjs – every icon file of MatPixel Desktop, made from branding/icon.svg (the tile), icon-small.svg (16 to 32 px) and icon-mono.svg (one colour).
 * The three drawings are copies of branding/ in the repository MatPixel: never draw here, copy them again after a change there.
 *
 *   src/MatPixelDesktop/Assets/matpixel.ico      16 20 24 32 40 48 64 256
 *   src/MatPixelDesktop/Assets/logo-256.png      the title bar, About, the tray of Windows
 *   src/MatPixelDesktop/Assets/tray-macos.png    a template image for the menu bar: macOS gives it its colour
 *   branding/matpixel-mac-1024.png               the tile at 824 of 1024 in the middle, as Apple wants it; scripts/package-macos.sh makes the .icns of it
 *
 * Needs the package @resvg/resvg-js, which is no part of this repository:  NODE_PATH=<folder>/node_modules node tools/icons.cjs
 */
'use strict';
const fs = require('fs');
const path = require('path');
const { Resvg } = require('@resvg/resvg-js');

const root = path.resolve(__dirname, '..');
const branding = path.join(root, 'branding');
const assets = path.join(root, 'src', 'MatPixelDesktop', 'Assets');
const read = (name) => fs.readFileSync(path.join(branding, name), 'utf8');
const png = (svg, size) => new Resvg(svg, { fitTo: { mode: 'width', value: size } }).render().asPng();
/** The drawing smaller, in the middle of an empty square. */
const inset = (svg, part) => {
  const box = 256 / part;
  const from = (256 - box) / 2;
  return svg.replace(/viewBox="[^"]+"/, `viewBox="${from} ${from} ${box} ${box}"`);
};

const tile = read('icon.svg');
const small = read('icon-small.svg');
fs.mkdirSync(assets, { recursive: true });

const pictures = [16, 20, 24, 32, 40, 48, 64, 256].map((size) => ({ size, data: png(size <= 32 ? small : tile, size) }));
const head = Buffer.alloc(6 + 16 * pictures.length);
head.writeUInt16LE(1, 2);
head.writeUInt16LE(pictures.length, 4);
let offset = head.length;
pictures.forEach(({ size, data }, at) => {
  const entry = 6 + 16 * at;
  head[entry] = head[entry + 1] = size === 256 ? 0 : size;
  head.writeUInt16LE(1, entry + 4);
  head.writeUInt16LE(32, entry + 6);
  head.writeUInt32LE(data.length, entry + 8);
  head.writeUInt32LE(offset, entry + 12);
  offset += data.length;
});
fs.writeFileSync(path.join(assets, 'matpixel.ico'), Buffer.concat([head, ...pictures.map((picture) => picture.data)]));
fs.writeFileSync(path.join(assets, 'logo-256.png'), png(tile, 256));
fs.writeFileSync(path.join(assets, 'tray-macos.png'), png(read('icon-mono.svg').replace('fill="currentColor"', 'fill="#000000"'), 64));
fs.writeFileSync(path.join(branding, 'matpixel-mac-1024.png'), png(inset(tile, 824 / 1024), 1024));
