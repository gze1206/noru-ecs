# AGENTS.md

## 개발 하네스

- 이 저장소는 noru-skills 개발 하네스를 따른다. 작업은 `dev-flow` 스킬로 시작한다(대상 판별 → 규모 → 단계). 설정 `.github/noru-harness.json`.
- 명세(`docs/spec/GH-N-*.md`)와 ADR(`docs/decisions/`)은 `spec-adr` 스킬의 템플릿과 상태 규칙을 따른다.
- 명세·ADR·설계 문서·이슈·PR 본문은 `doc-writing` 스킬(noru-skills)의 문서 작성 규칙과 자기완결 점검 목록을 따른다.

## 계약과 구현

- 공개 API 목록 `docs/public-api.txt`가 계약이다. 의도한 변경만 `NORU_ECS_UPDATE_API=1`로 다시 만들고 README와 같은 커밋에 넣는다(`CONTRIBUTING.md`).
- `net11.0`과 `netstandard2.1`은 같은 공개 API와 같은 관측 결과를 낸다. 타깃별 구현은 `#if`로 나누되 타깃 간 동치 시험을 함께 둔다.
- 성능 주장은 `bench/README.md`의 측정 절차로 남긴 기록이 있어야 한다. 기록이 없으면 가설로 적는다.

## 공개 문체

- 공개 산출물(커밋, 이슈·PR, 문서, 주석)은 평서체(~한다)로 쓴다. 봇의 호칭이나 말투(하오체)를 쓰지 않고, 사람은 '운영자'처럼 중립어로 가리킨다.
- 공개 문서에 로컬 절대 경로와 개인 사용자명을 쓰지 않는다. 저장소 상대 경로나 공개 URL을 쓴다.
- 확인하지 못한 사실은 **확실하지 않음**으로 표시한다.

## 이슈 워크플로

- 일감은 GitHub 이슈 워크플로를 따른다: `gh-issue-flow` 스킬(noru-skills), 설정 `.github/noru-harness.json`.
