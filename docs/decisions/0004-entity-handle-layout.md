---
number: 0004
title: 엔티티 핸들 배치
status: proposed # proposed | accepted | rejected | superseded by NNNN
date: 2026-12-15
related: ['#21', 'GH-21']
---

# 0004. 엔티티 핸들 배치

## 맥락

- `Entity`는 `(Guid WorldId, int Index, uint Generation)`이다. 크기는 24바이트다. 같음 비교는 24바이트를 비교한다.
- 사용자와 라이브러리는 핸들을 여러 곳에 저장한다: `Query` 결과 배열, 사용자 컴포넌트 안의 대상 핸들(예: 다른 엔티티를 따라가는 컴포넌트의 대상 필드), 명령 버퍼 기록, 앞으로의 월드 이미지(ADR 0005 초안).
- 월드 귀속 검사(다른 월드의 핸들 거부)는 README "핸들 수명" 절의 계약이다. noru-engine `SceneSession`도 `Entity.WorldId`를 비교한다.
- 청크 안의 핸들(`EntityRef`)은 이미 8바이트(슬롯, 세대)다. 핸들 배치를 바꿔도 청크 메모리는 바뀌지 않는다.
- `PendingEntity`는 `(Guid BufferId, ulong Epoch, int Index)`다. 크기는 정렬을 포함해 32바이트로 추정한다(측정하지 않음).
- `World` 생성자의 `capacity` 상한은 1,000,000이다. 슬롯 번호는 20비트로 표현할 수 있다.

## 검토한 대안

- **A. 24바이트를 유지한다**: 깨는 변경이 없다. 크기 비용이 남는다.
- **B. 12바이트: 슬롯(int), 세대(uint), 프로세스 안 월드 번호(int)(추천)**: 월드 번호는 프로세스 안에서 `Interlocked.Increment`로 부여한다. 월드 귀속 검사를 그대로 지킨다. 월드 번호는 2^32개 월드를 만든 뒤에만 겹친다.
- **C. 8바이트: 슬롯 24비트 + 월드 번호 8비트, 세대 32비트**: 크기가 가장 작다. 월드 번호가 256개 월드마다 겹친다. 월드를 자주 다시 만드는 엔진(실패 틱 뒤 월드 재생성)에서 다른 월드 핸들을 놓칠 수 있다.
- **D. 8바이트: 슬롯, 세대만**: 월드 귀속 검사를 버린다. README 계약을 깬다.

## 결정

안 B를 제안한다. 운영자가 채택하기 전까지 이 ADR은 초안이다.

1. `Entity`는 `(int WorldId, int Index, uint Generation)`이 된다. `Unsafe.SizeOf<Entity>()`는 12다.
2. `World`는 프로세스 안에서 1부터 차례로 월드 번호를 받는다. 0은 쓰지 않는다. 그래서 `default(Entity)`는 계속 유효하지 않다.
3. `PendingEntity`의 버퍼 식별자도 프로세스 안 정수 번호로 바꾼다.
4. 월드 번호는 프로세스 밖에서 의미가 없다. 월드 이미지(ADR 0005 초안)는 원본 월드 번호를 핸들 변환용으로만 저장한다. 같은 월드에 복원하면 월드 번호가 그대로다. 새 월드에 복원하면 새 월드 번호를 받는다.
5. 깨는 변경은 1.0 전에 한 번에 한다. `docs/public-api.txt` diff와 README를 같은 커밋에 넣는다. 소비 저장소(noru-engine, noru-motion)의 사용 코드를 `docs/consumers.md` 절차로 함께 고친다.

## 근거

- README의 우선순위는 안정성 > 범용성 > 성능이다. 안 B는 월드 귀속 검사(안정성)를 지키면서 크기를 반으로 줄인다.
- 안 C의 8비트 월드 번호는 noru-engine의 "실패한 틱 뒤 월드 재생성" 흐름에서 겹칠 수 있다.
- `Guid.NewGuid()`는 월드 생성마다 난수를 쓴다. 정수 번호는 결정적이다. 결정적 번호는 재현 시험에 유리하다.

## 영향

- 공개 API가 깨진다: `Entity` 생성자, `Deconstruct`, `WorldId` 형식, `PendingEntity` 생성자·`BufferId` 형식.
- `Query` 결과 배열이 절반으로 준다(결과 하나당 24바이트 → 12바이트).
- 소비 저장소가 `Entity.WorldId`를 `Guid`로 다루는 코드를 고쳐야 한다(noru-engine `SceneSession`).
- 수용 기준: [GH-21 명세](../spec/GH-21-quality-roadmap.md) AC-21, AC-22.
- 운영자 결정 대기: [설계 문서](../design/quality-roadmap.md) 8.1절 의도 질문 I-1(1.0 전 깨는 변경 허용), I-3(12바이트 배치).
