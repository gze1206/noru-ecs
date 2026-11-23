# sysforms.sh 결과 폴더(들)를 요약한다. 시나리오·N별로 라운드 평균의 중앙값(µs)과 손 A4(sys-hand) 대비 비율, 최대 할당을 낸다.
# 사용: python bench/scripts/sysforms-summary.py artifacts/bench/gen/jit [더 많은 폴더 ...]
import collections, glob, json, os, statistics, sys

for folder in sys.argv[1:]:
    times = collections.defaultdict(list); alloc = collections.defaultdict(float)
    for f in sorted(glob.glob(os.path.join(folder, "**", "*.json"), recursive=True)):
        doc = json.load(open(f, encoding="utf-8-sig"))
        for r in doc.get("results") or doc.get("scenarios") or []:   # 러너 JSON은 results, 브라우저(run.ts)는 scenarios
            shape, form = r["scenario"].split("/")
            shape = "dense" if shape == "move" else shape[len("move-"):]
            times[(shape, r["n"], form)].append(r["meanMs"] * 1000)
            alloc[(shape, r["n"], form)] = max(alloc[(shape, r["n"], form)], r["allocBytesPerOp"])
    print(f"## {folder}")
    print("| shape | N | hand A4 (µs) | gen (µs) | gen/hand | gen+AI/hand | A1/hand | hand-call/hand | max alloc B/op | rounds |")
    print("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|")
    keys = sorted({(s, n) for (s, n, _) in times}, key=lambda k: (["dense", "frag50", "run4"].index(k[0]), k[1]))
    for s, n in keys:
        med = {form: statistics.median(times[(s, n, form)]) for form in ("sys-hand", "sys-gen", "sys-gen-ai", "sys-each", "sys-hand-call") if times[(s, n, form)]}
        h = med["sys-hand"]
        a = max(alloc[(s, n, form)] for form in med)
        print(f"| {s} | {n:,} | {h:.2f} | {med['sys-gen']:.2f} | {med['sys-gen']/h:.2f} | {med['sys-gen-ai']/h:.2f} | {med['sys-each']/h:.2f} | {(med['sys-hand-call']/h if 'sys-hand-call' in med else float('nan')):.2f} | {a:g} | {len(times[(s, n, 'sys-hand')])} |")
    print()
