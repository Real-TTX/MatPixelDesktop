// The web editor of external/MatPixel in Playwright's headless shell with the real graphics card, served by tests/EditorHost.
import { createRequire } from 'node:module';
import { start } from '../../tests/e2e/lib.mjs';

const require = createRequire(new URL('../../tests/e2e/lib.mjs', import.meta.url));
const { chromium } = require('playwright-core');
const { existsSync, readdirSync } = require('node:fs'), path = require('node:path'), { homedir } = require('node:os');

function shell() {
  const mac = process.platform === 'darwin', base = mac ? path.join(homedir(), 'Library/Caches/ms-playwright') : path.join(process.env.LOCALAPPDATA, 'ms-playwright');
  for (const folder of readdirSync(base).filter((name) => name.startsWith('chromium_headless_shell-')).sort((a, b) => b.split('-')[1] - a.split('-')[1]))
    for (const file of ['chrome-headless-shell-win64/chrome-headless-shell.exe', 'chrome-headless-shell-mac-arm64/chrome-headless-shell', 'chrome-win/headless_shell.exe', 'chrome-mac/headless_shell'])
      if (existsSync(path.join(base, folder, file))) return path.join(base, folder, file);
  throw new Error('npx playwright-core install chromium-headless-shell');
}

export async function open() {
  const program = await start();
  const browser = await chromium.launch({ executablePath: shell(), args: ['--ignore-gpu-blocklist', '--enable-gpu', `--use-angle=${process.platform === 'darwin' ? 'metal' : 'd3d11'}`] });
  const page = await (await browser.newContext({ viewport: { width: 1920, height: 1080 } })).newPage();
  await page.goto(program.address);
  await page.waitForSelector('#mp-editor[data-ready]', { timeout: 60000 });
  return { page, close: async () => { await browser.close(); await program.stop?.(); await program.end?.(); } };
}
