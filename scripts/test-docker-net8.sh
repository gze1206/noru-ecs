#!/usr/bin/env bash
# 실제 .NET 8 런타임(mcr.microsoft.com/dotnet/sdk:8.0)에서 net8.0·netstandard2.1 산출물을 계약 테스트로 검증한다.
# 사용: scripts/test-docker-net8.sh  (Docker 필요, 저장소 루트에서 실행)
set -euo pipefail
export MSYS_NO_PATHCONV=1
root="$(cd "$(dirname "$0")/.." && pwd)"
for tfm in net8.0 netstandard2.1; do
  echo "== $tfm"
  docker run --rm -v "$root:/src:ro" mcr.microsoft.com/dotnet/sdk:8.0 bash -c "
    set -e; mkdir /w; cd /src
    tar --exclude=bin --exclude=obj --exclude=.git --exclude=global.json --exclude=browser --exclude=EngineComparison -cf - . | tar -xf - -C /w
    cd /w
    dotnet build tests/ContractTests -c Release -p:TestTfm=net8.0 -p:NoruEcsTfm=$tfm -v:q
    dotnet tests/ContractTests/bin/Release/net8.0/ContractTests.dll"
done
