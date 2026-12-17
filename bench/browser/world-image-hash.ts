import { chromium } from 'playwright';
import { resolve, sep } from 'node:path';

const root = resolve(import.meta.dir, '../../artifacts/world-image-wasm/wwwroot');
const expected = process.argv[2];
if (!expected || !/^[0-9A-F]{64}$/.test(expected)) throw new Error('Expected a SHA-256 argument');
const server = Bun.serve({
  hostname: '127.0.0.1', port: 0,
  async fetch(request) {
    const path = resolve(root, '.' + (new URL(request.url).pathname === '/' ? '/index.html' : new URL(request.url).pathname));
    if (path !== root && !path.startsWith(root + sep)) return new Response('Forbidden', { status: 403 });
    const file = Bun.file(path);
    return (await file.exists()) ? new Response(file) : new Response('Not found', { status: 404 });
  },
});
const browser = await chromium.launch({ channel: 'msedge', headless: true });
try {
  const page = await browser.newPage();
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.goto(`http://127.0.0.1:${server.port}/`);
  await page.waitForFunction(() => typeof (window as any).worldImageHash === 'string', undefined, { timeout: 180000 });
  const actual = await page.evaluate(() => (window as any).worldImageHash as string);
  if (errors.length || actual !== expected) throw new Error(`WASM hash mismatch: ${actual}, expected ${expected}; ${errors.join('; ')}`);
  console.log(`PASS WASM AOT world image SHA-256 ${actual}`);
} finally {
  await browser.close();
  server.stop();
}
