# 기여 안내

Noru.Ecs는 초기 alpha이고 한 사람이 관리한다. 공개 API와 계약이 아직 바뀔 수 있다.

## 라이선스

이 저장소는 Apache License 2.0(`LICENSE`)과 Caffeineware License(`LICENSE-CAFFEINEWARE`) 중 하나를 골라 쓰는 이중 허용이다. PR을 보내면 그 기여물을 두 라이선스 모두의 조건으로 제공하는 데 동의한 것으로 본다. 제3자 코드를 넣을 때는 출처와 라이선스를 PR에 적는다.

## 이슈

- 버그: 재현 코드, 기대 동작과 실제 동작, 대상 프레임워크(`net11.0`, `netstandard2.1`)를 적는다.
- 기능 제안: README의 "의도적으로 제공하지 않는 것"에 해당하는지 먼저 확인한다. 해당하면 필요한 게임 요구를 함께 적는다.
- 보안 문제는 이슈로 올리지 않는다. [SECURITY.md](SECURITY.md)를 따른다.

## 변경 전 확인

`global.json`의 .NET SDK가 필요하다. 저장소 루트에서 다음이 모두 통과해야 한다.

```sh
dotnet run --project tests/ContractTests -c Release
dotnet run --project tests/GeneratorTests -c Release
```

- `netstandard2.1` 동작을 바꿨으면 `scripts/test-docker-net8.sh`(Docker 필요)로 .NET 8 런타임에서도 확인한다.
- 공개 API를 의도적으로 바꿨으면 `NORU_ECS_UPDATE_API=1`로 계약 테스트를 한 번 실행해 `docs/public-api.txt`를 다시 만들고, README와 같은 커밋에 넣는다.
- 성능에 영향을 주는 변경은 `bench/README.md`의 측정 절차로 전후 수치를 남긴다.

## 커밋과 PR

- 커밋 메시지는 `종류: :gitmoji: 한국어 요약` 형식이다(예: `fix: :bug: 빈 청크에서 Each가 예외를 던지는 문제를 고친다`). 종류는 `feat`, `fix`, `docs`, `test`, `perf`, `refactor`, `chore`를 쓴다.
- PR 하나에는 한 가지 목적만 담는다. 관련 이슈가 있으면 본문에 `Closes #번호`를 적는다.
- 문서와 주석은 평서체(`-다`)로 쓴다.
