// 벤치·테스트 전용 내부 접근. 공개 API는 아니며 라이브러리 동작에 영향이 없다.
// - 벤치: 방문자(A2) 프로토타입, 청크 크기 조정용 내부 생성자, 브라우저 WASM의 청크 직접 전달 프로토타입이 내부 저장소(아키타입 청크)를 읽는다.
// - 계약 테스트: 퍼즈가 매 단계 저장 불변식(World.ValidateStorage)을 검사하고 작은 청크 크기로 청크 경계를 자주 지나게 한다.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Noru.Ecs.Bench")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Noru.Ecs.Bench.Wasm")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Noru.Ecs.Bench.Scenarios")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ContractTests")]
