# 소비 프로젝트와 버전 반영 규칙

**규칙:** `noru-ecs`가 안정 상태로 버전업(커밋 고정 또는 태그)되면, 이 라이브러리를 서브모듈로 쓰는 모든 소비 프로젝트의 핀을 그 버전에 맞추고 검증까지 마친다. 반영하지 않은 소비 프로젝트를 남기지 않는다.

"안정 상태"는 다음을 모두 만족할 때다.
- 계약 테스트가 `net11.0`과 `netstandard2.1`(`scripts/test-docker-net8.sh`)에서 모두 통과한다.
- 공개 API를 바꿨다면 `docs/public-api.txt`와 README가 같은 커밋에서 갱신돼 있다.
- 작업 트리가 깨끗하고 커밋돼 있다.

## 소비 프로젝트

| 프로젝트 | 서브모듈 경로 | 반영 뒤 검증 | 핀 선언 |
|---|---|---|---|
| tiny-loop-jam | `libraries/noru-ecs` | `mise run build`, `mise run verify` | 없음(서브모듈 인덱스만) |
| market-ccg | `libraries/noru-ecs` | `mise run skills:check`, `mise run test:ecs` | `docs/conventions/harness.md`의 `harness:submodule` 블록 |

새 소비 프로젝트가 생기면 이 표에 먼저 추가한다.

## 절차

1. 위 "안정 상태" 조건을 확인한다.
2. 소비 프로젝트마다 `scripts/bump-consumer.ps1`로 핀을 올리고 검증한다(커밋은 하지 않는다).
3. 검증이 통과하면 소비 프로젝트에서 서브모듈 변경과 핀 선언 줄을 한 커밋으로 묶는다.
4. 공개 API가 바뀌었으면(`docs/public-api.txt` diff) 소비 프로젝트의 사용 코드를 새 API에 맞춘다. 컴파일되더라도 계약이 바뀐 것(예: 예외·수명 규칙)은 코드와 문서를 함께 점검한다.
5. 검증이 실패하면 핀을 올리지 않은 채 원인을 보고한다.
