// 벤치 전용 내부 접근. 직접 순회 API 형태 비교의 청크 프로토타입과 브라우저 WASM의 페이지 뷰(복사 없는 JS 전달) 프로토타입이
// 내부 저장소(ComponentStore 페이지)를 읽는다. 공개 API는 아니며 라이브러리 동작에 영향이 없다.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Noru.Ecs.Bench")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Noru.Ecs.Bench.Wasm")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Noru.Ecs.Bench.Scenarios")]
