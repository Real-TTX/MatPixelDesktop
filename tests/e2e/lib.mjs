// The service of the program (tests/EditorHost) and the headless shell of Playwright, never the installed Edge or Chrome.
import { spawn } from 'node:child_process';
import { existsSync, mkdtempSync, readdirSync, rmSync } from 'node:fs';
import { homedir, tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright-core';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');

function shell() {
  if (process.env.CHROMIUM) return process.env.CHROMIUM;
  const base = { win32: path.join(process.env.LOCALAPPDATA ?? '', 'ms-playwright'), darwin: path.join(homedir(), 'Library/Caches/ms-playwright'), linux: path.join(homedir(), '.cache/ms-playwright') }[process.platform];
  for (const folder of readdirSync(base).filter((name) => name.startsWith('chromium_headless_shell-')).sort((a, b) => b.split('-')[1] - a.split('-')[1]))
    for (const inner of readdirSync(path.join(base, folder), { withFileTypes: true }).filter((entry) => entry.isDirectory()))
      for (const name of ['chrome-headless-shell.exe', 'chrome-headless-shell', 'headless_shell.exe', 'headless_shell']) {
        const file = path.join(base, folder, inner.name, name);
        if (existsSync(file)) return file;
      }
  throw new Error(`No headless shell in ${base}: npx playwright-core install chromium-headless-shell`);
}

export const launch = () => chromium.launch({ executablePath: shell(), args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist'] });

/** The program without its window. `data`: a folder that outlives it. */
export async function start(data = mkdtempSync(path.join(tmpdir(), 'matpixel-e2e-'))) {
  const bin = path.join(root, 'tests/EditorHost/bin', process.env.CONFIGURATION ?? 'Debug');
  const program = readdirSync(bin).map((target) => path.join(bin, target, 'EditorHost.dll')).find(existsSync);
  if (!program) throw new Error('dotnet build tests/EditorHost');
  const host = spawn('dotnet', [program, data], { stdio: ['pipe', 'pipe', 'inherit'] });
  const lines = [];
  let rest = '';
  host.stdout.setEncoding('utf8').on('data', (text) => {
    const parts = (rest + text).split(/\r?\n/);
    rest = parts.pop();
    lines.push(...parts);
  });
  const line = async (word, seconds = 20) => {
    for (const end = Date.now() + seconds * 1000; Date.now() < end; await new Promise((go) => setTimeout(go, 40))) {
      const found = lines.find((text) => text.startsWith(word + ' '));
      if (found) return found.slice(word.length + 1);
      if (host.exitCode !== null) break;
    }
    throw new Error(`No line ${word}, only:\n${lines.join('\n')}`);
  };
  return {
    data, lines, line, address: await line('ENTER'), web: await line('WEB'),
    async has(isIt, seconds = 10) {
      for (const end = Date.now() + seconds * 1000; Date.now() < end; await new Promise((go) => setTimeout(go, 40))) if (lines.some(isIt)) return true;
      return false;
    },
    say: (text) => host.stdin.write(text + '\n'),
    /** What came last with this word. */
    last(word) {
      const found = lines.findLast((text) => text.startsWith(word + ' '));
      return found && JSON.parse(found.slice(word.length + 1));
    },
    /** The question on top, as soon as there is one like this and it can be answered. */
    async question(isIt = () => true, seconds = 15) {
      for (const end = Date.now() + seconds * 1000; Date.now() < end; await new Promise((go) => setTimeout(go, 40))) {
        const form = this.last('DIALOGS')?.Dialogs.at(-1), answer = this.last('ANSWERS')?.Answers.at(-1);
        if (form && answer?.Id === form.Id && !answer.Busy && isIt(form)) return { ...form, Values: answer.Values };
      }
      throw new Error('No such question, only: ' + JSON.stringify(this.last('DIALOGS')));
    },
    /** Presses a button of the question on top. */
    async answer(button, isIt) {
      const { Id } = await this.question(isIt);
      host.stdin.write(`press ${Id} ${button}\n`);
    },
    async quiet(seconds = 10) {
      for (const end = Date.now() + seconds * 1000; Date.now() < end; await new Promise((go) => setTimeout(go, 40))) if (this.last('DIALOGS')?.Dialogs.length === 0) return;
      throw new Error('Still asked: ' + JSON.stringify(this.last('DIALOGS')));
    },
    async end() { const ended = new Promise((go) => host.once('exit', go)); host.stdin.end(); await ended; },
    clear() { rmSync(data, { recursive: true, force: true, maxRetries: 20, retryDelay: 200 }); }
  };
}

/** Everything the page complains about ends up in `problems`. */
export function watch(page) {
  const problems = [];
  // Without somebody who listens all the time playwright now and then misses the dialog of the first test.
  page.on('filechooser', () => {});
  page.on('console', (message) => { if (message.type() === 'error') problems.push('console: ' + message.text()); });
  page.on('pageerror', (error) => problems.push('error: ' + error.message));
  page.on('response', (answer) => { if (answer.status() >= 400) problems.push(`${answer.status()} ${answer.url()}`); });
  return problems;
}

let count = 0;
export function check(isSo, what) {
  if (!isSo) throw new Error('WRONG: ' + what);
  count++;
  console.log('good: ' + what);
}
export const checked = () => count;
