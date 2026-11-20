# .NET 브라우저 시각 데이터 샘플

범용 ECS를 실제 .NET WebAssembly 런타임에서 호출하는 최소 연결 검증이다. 게임 규칙, 렌더러 추상화, 파이프라인 또는 프로덕션 성능 보장은 포함하지 않는다.

## 실행

market-ccg 저장소 루트에서(이 저장소를 `libraries/noru-ecs` submodule로 둔 상태):

```powershell
mise run test:ecs:browser
```

개별 단계(market-ccg 루트 기준):

```powershell
$dotnet = mise which dotnet
& $dotnet run --project libraries/noru-ecs/browser/Contracts
& $dotnet publish libraries/noru-ecs/browser/VisualSample -c Release
mise exec -- bun tests/browser-dotnet-visual.ts
```

.NET SDK 11.0.100과 headless Microsoft Edge를 사용한다. 호스트는 Microsoft.NET.Sdk.WebAssembly, browser-wasm, WasmBuildNative=false 구성이다. wasm-tools/AOT를 설치하지 않았다. publish의 native optimization 미적용 경고는 숨기지 않는다. 호스트 실행 시 127.0.0.1:4197을 사용한다.

## 계약과 검증

- JSExport Reset(count, seed), Step(dt), ReadPacked(), Dispose().
- count 1~50,000, 유한 dt 0~0.05. 고정 dt 1/60과 seed 42.
- World에 unmanaged Point를 저장하고 각 엔티티를 검증하며 읽기/쓰기를 수행한다.
- 이 샘플은 고정 엔티티 목록을 순회한다. 쿼리와 생성/파괴 churn을 벤치마크하지 않는다.
- 출력은 x/y 교차 배열 double[]이다. 관리 배열은 재사용하지만 JSExport의 JS 배열 마샬링은 복사다. zero-copy가 아니다.
- Canvas2D는 동일 packed 좌표를 소비한다. JS reference는 동일 PRNG·수치·이동 규칙과 재사용 JS 배열을 사용하지만 ECS의 핸들 검증이나 런타임 간 복사 비용은 없다.
- native 실행형 계약은 결정성, 경계, packed 길이, 잘못된 입력, 폐기를 확인한다. 브라우저는 실제 WASM 로딩, 64개 엔티티의 1,200스텝 JS reference exact 일치와 반사 경계, 재실행 결정성, 폐기를 확인한다. 반환된 원본 JS 배열이 후속 호출에 덮이지 않고 JS 배열 수정이 관리 저장소에 전파되지 않는 것도 확인한다. 입력 범위와 실제 frames 수에 맞는 percentile metadata를 검증한다.

## 측정 해석

측정 원본과 스크린샷은 ignored 경로 `artifacts/browser-dotnet`(이 저장소 루트 기준)에 생성한다.

- 매 실행 워밍업 30프레임, 측정 120프레임. 탐색 측정이며 장기 안정성 또는 신뢰구간 결과가 아니다.
- p50/p95/p99는 정렬 후 ceil(n*p) 번째 값(nearest-rank), 최대값도 함께 기록한다. p99는 120개 중 119번째 관측치일 뿐이며 꼬리 분포의 정밀 추정이 아니다. 워밍업은 정수 1~3,600만 허용한다.
- updateMs는 JSExport 호출을 포함한 관리 update 시간이다.
- packAndTransferMs는 관리 packing과 배열 마샬링을 함께 포함한다. 순수 전송 시간으로 분리하지 않았다.
- canvasSubmitMs는 JS/Canvas 호출 제출 시간이다. GPU 완료 시간은 측정하지 않았다.
- rafIntervalMs는 rAF 타임스탬프 간격이다. 화면 표시 지연 또는 60Hz 보장이 아니다.
- startup은 navigation 이후 runtime과 export 준비 시점까지다. 첫 그림 완료 시간은 아니다. 새 브라우저 컨텍스트 3회와 no-store HTTP를 사용하지만 OS 디스크 캐시·네트워크 cold-start를 보장하지 않는다.
- nominalPayloadBytes는 좌표 수 × 8의 산술값이며 실제 전체 메모리/통신 할당량이 아니다.
- GC 횟수와 관리/네이티브 할당 바이트는 측정하지 않았다.
- 기존 Three.js 벤치마크와 렌더링·데이터·churn 조건이 다르므로 순위를 직접 비교하면 안 된다.

참조: [Microsoft .NET WebAssembly JS interop](https://learn.microsoft.com/en-us/aspnet/core/client-side/dotnet-interop/wasm-browser-app).
