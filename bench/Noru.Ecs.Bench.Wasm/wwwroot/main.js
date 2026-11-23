// 시간 표시는 모두 performance.now()(navigation 시작 기준 ms)다.
const tScript = performance.now();
import { dotnet } from './_framework/dotnet.js';
const runtime = await dotnet.create();
const { getAssemblyExports, getConfig, runMain, setModuleImports } = runtime;
const canvas = document.querySelector('canvas'), ctx = canvas.getContext('2d');
// RenderDrawPages가 Position 열(3단계: 아키타입 청크)마다 부른다. positions/present는 WASM 선형 메모리 바이트 주소이고 이 동기 호출 동안만 유효하다(C# fixed).
// present가 0이면 존재 마스크 없이 count개가 모두 유효하다(아키타입 청크).
// 힙 뷰는 메모리가 자라면 새 버퍼를 가리켜야 하므로 호출마다 다시 얻는다.
setModuleImports('main.js', {
  paintPage(positions, present, count) {
    const f = runtime.localHeapViewF32(), u = runtime.localHeapViewU8();
    const base = positions >> 2;
    for (let i = 0; i < count; i++) if (present === 0 || u[present + i]) ctx.fillRect((f[base + 2 * i] + 1) * 400, (f[base + 2 * i + 1] + 1) * 250, 2, 2);
  },
});
const tCreated = performance.now();
const exports = await getAssemblyExports(getConfig().mainAssemblyName);
await runMain();
const tReady = performance.now();
const api = exports.BenchApi;
const status = document.querySelector('#status');

function clear() {
  ctx.fillStyle = '#10151d'; ctx.fillRect(0, 0, canvas.width, canvas.height);
  ctx.fillStyle = '#61d8cc';
}

function paint(data, n) {
  clear();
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
  runScenario: (backend, name, n, opts = {}) => JSON.parse(api.RunScenario(backend, name, n,
    opts.warmupSamples ?? 5, opts.samples ?? 30, opts.minSampleMs ?? 10, opts.minWarmupMs ?? 300)),
  /**
   * 렌더 경로: 프레임마다 Step(시뮬레이션) → Pack(관리 쪽 위치 배열 채우기) → 배열 꺼내기(연동) → Canvas2D(렌더링). rAF에 맞춰 돈다.
   * transfer='copy'는 double[] 반환(JS 배열로 복사), 'view'는 MemoryView에서 Float64Array로 복사(slice)해 쓴다.
   * 'pinned'는 POH 고정 배열에 packing하고 JS가 힙 뷰(subarray, 복사 없음)로 바로 읽는다.
   * 'pages'는 packing 없이 Position 값 페이지를 페이지마다 주소로 넘겨 그대로 그린다. 연동과 그리기가 한 구간이라
   *   transferMs에 그리기까지 들어가고 renderMs는 배경 지우기만이다. packMs는 0에 가깝다.
   * step='each'면 시뮬레이션과 packing을 직접 순회 API(World.Each)로 한다. 'pinned'와 'pages'는 항상 Each다.
   */
  async render(n, frames = 120, warmup = 30, transfer = 'copy', step = 'copyquery') {
    api.RenderReset(n);
    const each = step === 'each' || transfer === 'pinned' || transfer === 'pages';
    const sim = [], pack = [], xfer = [], draw = [], raf = [];
    let prior;
    for (let i = 0; i < frames + warmup; i++) {
      const stamp = await new Promise(requestAnimationFrame);
      const t0 = performance.now();
      if (each) api.RenderStepEach(); else api.RenderStep();
      const t1a = performance.now();
      if (transfer === 'pinned') api.RenderPackPinned();
      else if (transfer !== 'pages') { if (each) api.RenderPackEach(); else api.RenderPack(); }
      const t1 = performance.now();
      let t2, t3;
      if (transfer === 'pages') {
        clear();
        const tClear = performance.now();
        api.RenderDrawPages();
        t3 = performance.now();
        // 구간 배치를 다른 경로와 맞춘다: 연동 = 페이지 호출+그리기, 렌더링 = 배경 지우기.
        t2 = t1 + (t3 - tClear);
        t3 = t2 + (tClear - t1);
      } else {
        let data;
        if (transfer === 'view') { const view = api.RenderReadView(); data = view.slice(); view.dispose(); }
        else if (transfer === 'pinned') { const addr = api.RenderPinnedAddress(); data = runtime.localHeapViewF64().subarray(addr >> 3, (addr >> 3) + n * 2); }
        else data = api.RenderReadPacked();
        t2 = performance.now();
        paint(data, n);
        t3 = performance.now();
      }
      if (i >= warmup) { sim.push(t1a - t0); pack.push(t1 - t1a); xfer.push(t2 - t1); draw.push(t3 - t2); raf.push(stamp - prior); }
      prior = stamp;
    }
    api.RenderDispose();
    return { n, frames, warmup, transfer, step: each ? 'each' : 'copyquery', simMs: stats(sim), packMs: stats(pack), transferMs: stats(xfer), renderMs: stats(draw), rafIntervalMs: stats(raf) };
  },
};
status.textContent = 'Ready. window.noruBench';
window.noruBenchReady = true;
