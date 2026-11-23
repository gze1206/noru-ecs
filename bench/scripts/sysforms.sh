#!/usr/bin/env bash
# 소스 생성기 비교(sys-hand/sys-gen/sys-gen-ai/sys-each)를 형태마다 별도 프로세스로, 라운드마다 순서를 돌려 가며 잰다.
# 같은 프로세스에서 형태를 차례로 재면 앞 형태의 JIT·PGO·캐시 상태가 뒤 형태에 섞이는 것을 피하기 위함이다.
# 사용: bench/scripts/sysforms.sh <실행 명령(공백 포함 가능, 끝에 결과 경로·모드 두 인자가 붙는다)> <출력 폴더> [라운드 수]
# 예(JIT):       bench/scripts/sysforms.sh "dotnet bench/Noru.Ecs.Bench.Aot/bin/Release/net11.0/Noru.Ecs.Bench.Aot.dll" artifacts/bench/gen/jit 5
# 예(NativeAOT): bench/scripts/sysforms.sh "artifacts/bench/aot/publish/Noru.Ecs.Bench.Aot.exe" artifacts/bench/gen/aot 5
set -euo pipefail
cmd="$1"; out="$2"; rounds="${3:-5}"
mkdir -p "$out"
forms=(hand gen gen-ai each hand-call)
export BENCH_BACKEND=archetype
for ((r = 1; r <= rounds; r++)); do
  for ((k = 0; k < ${#forms[@]}; k++)); do
    f="${forms[$(((k + r) % ${#forms[@]}))]}"
    # 정규식 앞에 / 를 두지 않는다(Git Bash가 / 로 시작하는 값을 Windows 경로로 바꾼다).
    BENCH_FILTER="sys-$f\$" $cmd "$out/r$r-$f.json" sysforms > /dev/null
  done
done
echo "done $out"
