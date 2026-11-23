#!/usr/bin/env python3
"""3단계 비교표: 러너 JSON(두 백엔드 나란히)을 (시나리오, N)마다 legacy / archetype / 비율로 묶어 마크다운 표로 낸다.

사용: python bench/scripts/step3-compare.py <runner.json> [시나리오 정규식]
여러 파일을 주면(예: JIT, NativeAOT, WASM) 열을 플랫폼별로 나란히 둔다: python step3-compare.py a.json b.json -- '^move'
"""
import json, re, sys


def load(path):
    with open(path, encoding='utf-8') as f:
        data = json.load(f)
    rows = data['results'] if 'results' in data else data['scenarios']
    out = {}
    for r in rows:
        out[(r['backend'], r['scenario'], r['n'])] = r
    return out


def main():
    args = sys.argv[1:]
    pattern = None
    if '--' in args:
        i = args.index('--')
        pattern = args[i + 1] if i + 1 < len(args) else None
        args = args[:i]
    elif len(args) == 2 and not args[1].endswith('.json'):
        pattern = args[1]
        args = args[:1]
    tables = [load(p) for p in args]
    keys = []
    for t in tables:
        for (b, s, n) in t:
            if (s, n) not in keys:
                keys.append((s, n))
    header = '| 시나리오 | N |' + ''.join(f' {p.split("/")[-1]} 이전 | 이후 | 이후/이전 |' for p in args)
    print(header)
    print('|---|---:|' + '---:|---:|---:|' * len(args))
    for (s, n) in keys:
        if pattern and not re.search(pattern, s):
            continue
        cells = []
        for t in tables:
            l = t.get(('legacy', s, n))
            a = t.get(('archetype', s, n))
            fl = f"{l['meanMs']:.4f}" if l else '-'
            fa = f"{a['meanMs']:.4f}" if a else '-'
            ratio = f"{a['meanMs'] / l['meanMs']:.2f}" if l and a else '-'
            alloc = ''
            if a and a['allocBytesPerOp'] > 0.5:
                alloc = f" ({a['allocBytesPerOp']:.0f}B)"
            cells.append(f' {fl} | {fa}{alloc} | {ratio} |')
        print(f'| {s} | {n:,} |' + ''.join(cells))


if __name__ == '__main__':
    main()
