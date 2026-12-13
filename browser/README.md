# .NET 브라우저 시각 데이터 샘플

샘플은 범용 ECS를 실제 .NET WebAssembly 런타임에서 호출하는 최소 연결 검증이다. 샘플은 게임 규칙, 렌더러 추상화, 파이프라인, 프로덕션 성능 보장을 포함하지 않는다.

## 실행

작업자는 저장소 루트에서 다음 명령을 실행한다(`global.json`의 .NET SDK 11.0.100 필요):

```sh
dotnet run --project browser/Contracts
dotnet publish browser/VisualSample -c Release
```

headless 브라우저에서 publish 결과를 띄워 검사하는 스크립트는 샘플을 submodule로 쓰는 소비 프로젝트에 있다. 저장소에는 브라우저 검사 스크립트가 없다. "계약과 검증" 절의 브라우저 항목은 소비 프로젝트의 스크립트로 확인한 내용이다.

샘플은 .NET SDK 11.0.100과 headless Microsoft Edge를 사용한다. 호스트는 Microsoft.NET.Sdk.WebAssembly, browser-wasm, WasmBuildNative=false 구성이다. 작업자는 wasm-tools/AOT를 설치하지 않았다. 샘플은 publish의 native optimization 미적용 경고를 숨기지 않는다. 호스트는 실행 시 127.0.0.1:4197을 사용한다.

## 계약과 검증

- JSExport Reset(count, seed), Step(dt), ReadPacked(), Dispose().
- count 1~50,000, 유한 dt 0~0.05. 고정 dt 1/60과 seed 42.
- 샘플은 World에 unmanaged Point를 저장한다. 샘플은 각 엔티티를 검증하며 읽기/쓰기를 수행한다.
- 샘플은 고정 엔티티 목록을 순회한다. 샘플은 쿼리와 생성/파괴 churn을 벤치마크하지 않는다.
- 출력은 x/y 교차 배열 double[]이다. 샘플은 관리 배열을 재사용한다. 그러나 JSExport의 JS 배열 마샬링은 복사다. 출력은 zero-copy가 아니다.
- Canvas2D는 동일 packed 좌표를 소비한다. JS reference는 동일 PRNG·수치·이동 규칙과 재사용 JS 배열을 사용한다. JS reference에는 ECS의 핸들 검증이나 런타임 간 복사 비용이 없다.
- native 실행형 계약은 결정성, 경계, packed 길이, 잘못된 입력, 폐기를 확인한다. 브라우저 검사는 다음을 확인한다: 실제 WASM 로딩, 64개 엔티티의 1,200스텝 JS reference exact 일치와 반사 경계, 재실행 결정성, 폐기. 브라우저 검사는 반환된 원본 JS 배열이 후속 호출에 덮이지 않는지와 JS 배열 수정이 관리 저장소에 전파되지 않는지도 확인한다. 브라우저 검사는 입력 범위와 실제 frames 수에 맞는 percentile metadata를 검증한다.

## 측정 해석

샘플은 측정 원본과 스크린샷을 git이 무시하는 경로 `artifacts/browser-dotnet`(저장소 루트 기준)에 생성한다.

- 매 실행 워밍업 30프레임, 측정 120프레임. 측정은 탐색 측정이다. 측정 결과는 장기 안정성이나 신뢰구간 결과가 아니다.
- p50/p95/p99는 정렬 후 ceil(n*p) 번째 값(nearest-rank)이다. 샘플은 최대값도 함께 기록한다. p99는 120개 중 119번째 관측치일 뿐이며 꼬리 분포의 정밀 추정이 아니다. 워밍업은 정수 1~3,600만 허용한다.
- updateMs는 JSExport 호출을 포함한 관리 update 시간이다.
- packAndTransferMs는 관리 packing과 배열 마샬링을 함께 포함한다. 작업자는 순수 전송 시간을 분리하지 않았다.
- canvasSubmitMs는 JS/Canvas 호출 제출 시간이다. 작업자는 GPU 완료 시간을 측정하지 않았다.
- rafIntervalMs는 rAF 타임스탬프 간격이다. 화면 표시 지연 또는 60Hz 보장이 아니다.
- startup은 navigation 이후 runtime과 export 준비 시점까지다. startup은 첫 그림 완료 시간이 아니다. 측정은 새 브라우저 컨텍스트 3회와 no-store HTTP를 사용한다. 그러나 측정은 OS 디스크 캐시·네트워크 cold-start를 보장하지 않는다.
- nominalPayloadBytes는 좌표 수 × 8의 산술값이다. nominalPayloadBytes는 실제 전체 메모리/통신 할당량이 아니다.
- 작업자는 GC 횟수와 관리/네이티브 할당 바이트를 측정하지 않았다.
- 기존 Three.js 벤치마크와 렌더링·데이터·churn 조건이 다르다. 그래서 독자는 두 결과의 순위를 직접 비교하면 안 된다.

참조: [Microsoft .NET WebAssembly JS interop](https://learn.microsoft.com/en-us/aspnet/core/client-side/dotnet-interop/wasm-browser-app).
