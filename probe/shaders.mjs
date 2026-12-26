// The programs of the graphics card come unchanged from the web editor: node probe/shaders.mjs writes them into NativeCanvas/Core/shaders.json.
import { writeFileSync } from 'node:fs';

const core = new URL('../external/MatPixel/src/MatPixel/wwwroot/js/pixel/core/', import.meta.url);
const glsl = await import(new URL('shaders.js', core)), { MODES } = await import(new URL('blend.js', core));
const programs = Object.fromEntries(['normal', 'blend', 'normal+', 'blend+'].map((name) => [name, [glsl.TILE_VS, glsl.LAYER_FS[name]]]));
programs.piece = [glsl.PIECE_VS, glsl.PIECE_FS];
programs.screen = [glsl.FULL_VS, glsl.SCREEN_FS];
writeFileSync(new URL('NativeCanvas/Core/shaders.json', import.meta.url), JSON.stringify({ units: glsl.UNITS, modes: MODES, programs }, null, 1) + '\n');
