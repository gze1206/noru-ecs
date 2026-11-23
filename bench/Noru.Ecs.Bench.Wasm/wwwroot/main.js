// 시간 표시는 모두 performance.now()(navigation 시작 기준 ms)다.
const tScript = performance.now();
import { dotnet } from './_framework/dotnet.js';
const { getAssemblyExports, getConfig, runMain } = await dotnet.create();
const tCreated = performance.now();
const exports = await getAssemblyExports(getConfig().mainAssemblyName);
await runMain();
const tReady = performance.now();
const api = exports.BenchApi;
const canvas = document.querySelector('canvas'), ctx = canvas.getContext('2d');
const status = document.querySelector('#status');

function paint(data, n) {
  ctx.fillStyle = '#10151d'; ctx.fillRect(0, 0, canvas.width, canvas.height);
  ctx.fillStyle = '#61d8cc';
  for (let i = 0; i < n * 2; i += 2) ctx.fillRect((data[i] + 1) * 400, (data[i + 1] + 1) * 250, 2, 2);
}

function stats(values) {
  const sorted = [...values].sort((a, b) => a - b);
  const rank = p => sorted[Math.max(0, Math.ceil(sorted.length * p) - 1)];
  const mean = values.reduce((a, b) => a + b, 0) / values.length;
  return { count: values.length, mean, p50: rank(.5), p95: rank(.95), max: sorted.at(-1) };
}

window.noruBench = {
  api,
  startup: { scriptMs: tScript, runtimeCreatedMs: tCreated, readyMs: tReady },
  runtimeInfo: () => JSON.parse(api.RuntimeInfo()),
  matrix: () => api.Matrix(),
  runScenario: (name, n, opts = {}) => JSON.parse(api.RunScenario(name, n,
    opts.warmupSamples ?? 5, opts.samples ?? 30, opts.minSampleMs ?? 10, opts.minWarmupMs ?? 300)),
  /**
   * 렌더 경로: 프레임마다 Step(시뮬레이션) → Pack(관리 쪽 위치 배열 채우기) → 배열 꺼내기(연동) → Canvas2D(렌더링). rAF에 맞춰 돈다.
   * transfer='copy'는 double[] 반환(JS 배열로 복사), 'view'는 MemoryView에서 Float64Array로 복사(slice)해 쓴다.
   */
  async render(n, frames = 120, warmup = 30, transfer = 'copy') {
    api.RenderReset(n);
    const sim = [], pack = [], xfer = [], draw = [], raf = [];
    let prior;
    for (let i = 0; i < frames + warmup; i++) {
      const stamp = await new Promise(requestAnimationFrame);
      const t0 = performance.now();
      api.RenderStep();
      const t1a = performance.now();
      api.RenderPack();
      const t1 = performance.now();
      let data;
      if (transfer === 'view') { const view = api.RenderReadView(); data = view.slice(); view.dispose(); }
      else data = api.RenderReadPacked();
      const t2 = performance.now();
      paint(data, n);
      const t3 = performance.now();
      if (i >= warmup) { sim.push(t1a - t0); pack.push(t1 - t1a); xfer.push(t2 - t1); draw.push(t3 - t2); raf.push(stamp - prior); }
      prior = stamp;
    }
    api.RenderDispose();
    return { n, frames, warmup, transfer, simMs: stats(sim), packMs: stats(pack), transferMs: stats(xfer), renderMs: stats(draw), rafIntervalMs: stats(raf) };
  },
};
status.textContent = 'Ready. window.noruBench';
window.noruBenchReady = true;
