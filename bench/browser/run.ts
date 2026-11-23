// 브라우저 WASM 벤치 드라이버. 변형(publish 결과)마다 로딩 크기·시간, 시나리오 매트릭스, 렌더 경로를 잰다.
// 사용: bun run bench/browser/run.ts [변형 이름...]   (기본: artifacts/bench/wasm/publish 아래 전부)
// 환경 변수: BROWSER_CHANNEL(기본 msedge), BENCH_QUICK=1(매트릭스 축소, 동작 확인용), BENCH_OUT(결과 폴더 이름),
//   BENCH_LOAD_ONLY=1(로딩 시간만 7회. 응답 본문 수집을 하지 않아 수집 비용이 시간에 섞이지 않는다)
import { chromium } from 'playwright';
import { resolve, sep, join } from 'node:path';
import { readdir, mkdir, writeFile, stat } from 'node:fs/promises';
import { gzipSync, brotliCompressSync } from 'node:zlib';

const repo = resolve(import.meta.dir, '..', '..');
const publishRoot = join(repo, 'artifacts', 'bench', 'wasm', 'publish');
const outRoot = join(repo, 'artifacts', 'bench', 'wasm', process.env.BENCH_OUT ?? 'results');
const quick = process.env.BENCH_QUICK === '1';
const port = Number(process.env.BENCH_PORT ?? 4310);
const loadOnly = process.env.BENCH_LOAD_ONLY === '1';

async function exists(p: string) { try { await stat(p); return true; } catch { return false; } }

function serve(root: string) {
  return Bun.serve({
    hostname: '127.0.0.1', port, async fetch(req) {
      const pathname = decodeURIComponent(new URL(req.url).pathname);
      const file = resolve(root, '.' + (pathname === '/' ? '/index.html' : pathname));
      if (file !== root && !file.startsWith(root + sep)) return new Response('Forbidden', { status: 403 });
      const blob = Bun.file(file);
      if (!(await blob.exists())) return new Response('Not found', { status: 404 });
      // no-store: 매 컨텍스트가 네트워크(루프백)에서 다시 받는다. COOP/COEP: performance.now 해상도를 높인다(crossOriginIsolated).
      return new Response(blob, { headers: {
        'Cache-Control': 'no-store',
        'Cross-Origin-Opener-Policy': 'same-origin',
        'Cross-Origin-Embedder-Policy': 'require-corp',
      } });
    },
  });
}

const variants = process.argv.slice(2).length ? process.argv.slice(2)
  : (await readdir(publishRoot, { withFileTypes: true })).filter(d => d.isDirectory()).map(d => d.name).sort();

await mkdir(outRoot, { recursive: true });
const browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL ?? 'msedge', headless: true });
try {
  for (const variant of variants) {
    const root = join(publishRoot, variant, 'wwwroot');
    if (!(await exists(join(root, 'index.html')))) { console.error(`skip ${variant}: no wwwroot`); continue; }
    const server = serve(root);
    try {
      console.log(`== ${variant}`);
      const errors: string[] = [];
      // 1) 로딩: 새 컨텍스트 3회. 응답 본문 크기를 합하고 파일별로 gzip/brotli(기본 수준)로 압축해 본다.
      const loads: any[] = [];
      if (loadOnly) {
        for (let trial = 0; trial < 7; trial++) {
          const context = await browser.newContext({ viewport: { width: 1000, height: 800 } });
          const page = await context.newPage();
          page.on('pageerror', e => errors.push(e.message));
          const t0 = Date.now();
          await page.goto(`http://127.0.0.1:${port}/`);
          await page.waitForFunction(() => Boolean((window as any).noruBenchReady), undefined, { timeout: 180000, polling: 10 });
          const wallMs = Date.now() - t0;
          const startup = await page.evaluate(() => (window as any).noruBench.startup);
          loads.push({ trial, wallMs, ...startup });
          console.log(`load-only ${trial}: ready ${startup.readyMs.toFixed(0)} ms, wall ${wallMs} ms`);
          await context.close();
        }
        if (errors.length) throw Error(errors.join('; '));
        await writeFile(join(outRoot, `${variant}.json`), JSON.stringify({ variant, recordedAt: new Date().toISOString(), browser: browser.version(), headless: true, loadOnly: true,
          notes: ['Load timing only, no response-body capture. readyMs = performance.now() after runMain (navigation start based).'], loads }, null, 2));
        continue;
      }
      for (let trial = 0; trial < 3; trial++) {
        const context = await browser.newContext({ viewport: { width: 1000, height: 800 } });
        const page = await context.newPage();
        page.on('pageerror', e => errors.push(e.message));
        const files: { url: string, raw: number, gzip: number, brotli: number }[] = [];
        const pending: Promise<void>[] = [];
        page.on('response', r => pending.push(r.body().then(b => {
          files.push({ url: new URL(r.url()).pathname, raw: b.length, gzip: gzipSync(b).length, brotli: brotliCompressSync(b).length });
        }, () => {})));
        const t0 = Date.now();
        await page.goto(`http://127.0.0.1:${port}/`);
        await page.waitForFunction(() => Boolean((window as any).noruBenchReady), undefined, { timeout: 180000 });
        const wallMs = Date.now() - t0;
        await Promise.all(pending);
        const startup = await page.evaluate(() => (window as any).noruBench.startup);
        const isolated = await page.evaluate(() => crossOriginIsolated);
        const sum = (k: 'raw' | 'gzip' | 'brotli') => files.reduce((a, f) => a + f[k], 0);
        loads.push({ trial, wallMs, ...startup, crossOriginIsolated: isolated, files: files.length, raw: sum('raw'), gzip: sum('gzip'), brotli: sum('brotli'),
          byFile: trial === 0 ? files.sort((a, b) => b.raw - a.raw) : undefined });
        console.log(`load ${trial}: ready ${startup.readyMs.toFixed(0)} ms, ${files.length} files raw ${sum('raw')} gzip ${sum('gzip')} br ${sum('brotli')}`);
        if (trial < 2) await context.close();
        else {
          // 2) 같은 페이지에서 시나리오와 렌더 경로를 잰다.
          const runtimeInfo = await page.evaluate(() => (window as any).noruBench.runtimeInfo());
          let matrix: string[] = await page.evaluate(() => (window as any).noruBench.matrix());
          // 매트릭스 항목은 "백엔드|이름|N"이다(3단계: legacy, archetype을 붙여 둠).
          if (quick) matrix = matrix.filter(m => m.endsWith('|1000'));
          // BENCH_FILTER: 시나리오 이름 정규식(일부만 잴 때). BENCH_N: 쉼표로 나눈 N 목록. BENCH_BACKEND: legacy 또는 archetype.
          if (process.env.BENCH_FILTER) { const re = new RegExp(process.env.BENCH_FILTER); matrix = matrix.filter(m => re.test(m.split('|')[1])); }
          if (process.env.BENCH_N) { const ns = process.env.BENCH_N.split(','); matrix = matrix.filter(m => ns.includes(m.split('|')[2])); }
          if (process.env.BENCH_BACKEND) matrix = matrix.filter(m => m.split('|')[0] === process.env.BENCH_BACKEND);
          // 프로세스 첫 측정 보정(네이티브 러너와 같게): 두 백엔드를 한 번씩 돌리고 버린다.
          await page.evaluate(() => (window as any).noruBench.runScenario('legacy', 'move/copyquery', 10000, { minWarmupMs: 1000 }));
          await page.evaluate(() => (window as any).noruBench.runScenario('archetype', 'move/copyquery', 10000, { minWarmupMs: 1000 }));
          const scenarios: any[] = [];
          for (const m of matrix) {
            const [backend, name, n] = m.split('|');
            const r = await page.evaluate(([backend, name, n]) => (window as any).noruBench.runScenario(backend, name, Number(n)), [backend, name, n]);
            scenarios.push(r);
            console.log(`${backend.padEnd(9)} ${name.padEnd(28)} ${String(n).padStart(7)} mean ${r.meanMs.toFixed(4)} p50 ${r.p50Ms.toFixed(4)} p95 ${r.p95Ms.toFixed(4)} alloc ${r.allocBytesPerOp.toFixed(0)}`);
          }
          const renders: any[] = [];
          // [transfer, step]: 기존 두 경로 + 2단계 경로(직접 순회 Each, POH 고정 배열 힙 뷰, 값 페이지 직접 전달).
          const modes = process.env.BENCH_RENDER_BASE === '1' ? [['copy', 'copyquery'], ['view', 'copyquery']]
            : [['copy', 'copyquery'], ['view', 'copyquery'], ['copy', 'each'], ['view', 'each'], ['pinned', 'each'], ['pages', 'each']];
          for (const n of quick ? [1000] : [1000, 10000, 100000]) {
            if (process.env.BENCH_SKIP_RENDER === '1') break;
            for (const [transfer, step] of modes) {
              const r = await page.evaluate(([n, t, st]) => (window as any).noruBench.render(n, 120, 30, t, st), [n, transfer, step] as const);
              renders.push(r);
              console.log(`render ${n} ${transfer}/${r.step ?? step}: sim p50 ${r.simMs.p50.toFixed(3)} pack p50 ${r.packMs.p50.toFixed(3)} transfer p50 ${r.transferMs.p50.toFixed(3)} render p50 ${r.renderMs.p50.toFixed(3)}`);
            }
          }
          await page.screenshot({ path: join(outRoot, `${variant}.png`) });
          await context.close();
          if (errors.length) throw Error(errors.join('; '));
          await writeFile(join(outRoot, `${variant}.json`), JSON.stringify({
            variant, recordedAt: new Date().toISOString(), browser: browser.version(), headless: true, quick,
            notes: [
              'Loopback HTTP, Cache-Control: no-store, fresh browser context per load trial. Not a cold OS/network cache.',
              'raw = response body bytes as served (uncompressed); gzip/brotli = per-file compression of those bytes with Node zlib defaults, summed.',
              'Scenario times are measured inside WASM with Stopwatch (batched; see opsPerSample). Render times are JS performance.now around each JSExport call.',
            ],
            loads, runtimeInfo, scenarios, renders,
          }, null, 2));
        }
      }
    } finally { server.stop(true); }
  }
} finally { await browser.close(); }
