#!/usr/bin/env bash
# 소스 생성기 비교를 브라우저 WASM(publish된 변형, 기본 aot)에서 형태마다 새 페이지로, 라운드마다 순서를 돌려 가며 잰다.
# 먼저: pwsh -NoProfile -File bench/scripts/wasm-publish.ps1 -Variants aot
# 사용: bench/scripts/sysforms-wasm.sh [라운드 수] [변형]   결과: artifacts/bench/wasm/gen-wasm/r<라운드>-<형태>/<변형>.json
set -euo pipefail
rounds="${1:-5}"; variant="${2:-aot}"
cd "$(dirname "$0")/../browser"
bun install --frozen-lockfile > /dev/null
forms=(hand gen gen-ai each hand-call)
export BENCH_BACKEND=archetype BENCH_SKIP_RENDER=1
for ((r = 1; r <= rounds; r++)); do
  for ((k = 0; k < ${#forms[@]}; k++)); do
    f="${forms[$(((k + r) % ${#forms[@]}))]}"
    # 정규식 앞에 / 를 두지 않는다(Git Bash가 / 로 시작하는 값을 Windows 경로로 바꾼다).
    BENCH_OUT="gen-wasm/r$r-$f" BENCH_FILTER="sys-$f\$" bun run run.ts "$variant" > /dev/null
  done
done
echo "done artifacts/bench/wasm/gen-wasm"
