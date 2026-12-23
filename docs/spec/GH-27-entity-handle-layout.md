---
issue: GH-27
title: 엔티티 핸들 배치 변경
status: done # draft | approved | in-progress | done
decisions: [0004]
---

# GH-27 — 엔티티 핸들 배치 변경

> 이슈: https://github.com/gze1206/noru-ecs/issues/27

## 목표

엔티티 핸들의 크기를 줄이면서 월드 귀속과 세대 검사를 유지한다. 이 명세는 PR #38에서 병합한 구현을 소급해 기록한다. [GH-21 명세](GH-21-quality-roadmap.md)의 AC-21과 AC-22를 따른다. [ADR 0004](../decisions/0004-entity-handle-layout.md)는 핸들 배치를 채택했다.

소비 저장소의 이전과 핀 검증은 이 명세의 범위 밖이다. 소비 저장소 이전은 이슈 #27의 남은 작업이다.

## 입력 / 출력

입력은 월드가 발급한 `Entity`와 명령 버퍼가 발급한 `PendingEntity`다. 출력은 핸들의 식별자와 `World.IsAlive`의 판정이다. 월드 식별자와 버퍼 식별자는 프로세스 안에서만 의미가 있다.

## 동작 / 상태 전이

`Entity`는 `int WorldId`, `int Index`, `uint Generation`을 가진다. `PendingEntity`는 `ulong Epoch`, `int BufferId`, `int Index`를 가진다. 월드와 버퍼는 0이 아닌 식별자를 발급한다. 식별자 공간이 소진되면 발급은 예외를 낸다.

## 성공 / 실패 조건

살아 있는 엔티티의 소유 월드는 `IsAlive`에 true를 돌려준다. 다른 월드의 핸들, 낡은 세대와 기본값은 false를 돌려준다. 다른 버퍼가 발급한 지연 엔티티를 명령 기록에 사용하면 버퍼는 예외를 낸다.

## 엣지 케이스

서로 다른 월드의 엔티티가 같은 슬롯과 세대를 가질 수 있다. 월드 식별자는 음수일 수 있다. 0은 기본값을 구분하는 예약 식별자다.

## 결정

배치와 공개 API의 깨는 변경은 ADR 0004를 따른다. 소비 저장소의 사용 코드와 핀은 별도로 갱신한다.

## 수용 기준

- **AC-1** `Unsafe.SizeOf<Entity>()`는 12를 돌려준다. `WorldId`, `Index`, `Generation`의 바이트 오프셋은 각각 0, 4, 8이다. GH-21 AC-21에 대응한다.
- **AC-2** `IsAlive`는 다른 월드 핸들, 낡은 세대 핸들, 기본값 핸들에 false를 돌려준다. GH-21 AC-22에 대응한다.
- **AC-3** `Unsafe.SizeOf<PendingEntity>()`는 16을 돌려준다.
- **AC-4** 다른 버퍼가 발급한 `PendingEntity`를 명령 기록에 사용하면 `ArgumentException`이 발생한다.
- **AC-5** 병렬 식별자 발급은 0이 아닌 서로 다른 식별자를 발급한다. 식별자 공간 소진 후 발급은 `InvalidOperationException`을 낸다.

## 검증 방법

계약 시험 `entity-layout-and-foreign-identical-slot`은 AC-1과 AC-2를 확인한다. `entity-size-and-handle-isolation`은 GH-21 AC-21과 AC-22를 확인한다. `handle-identity-allocation`은 AC-3~AC-5를 확인한다. 작업자는 두 대상 프레임워크의 계약 시험과 생성기 시험을 실행한다.

## 구현 계획

PR #38의 구현을 유지한다. 작업자는 핸들 배치와 같은 슬롯·세대의 다른 월드 핸들에 대한 계약 시험을 보강한다.

## 완료 조건

AC-1~AC-5의 계약 시험과 저장소 검증 명령이 통과한다. 이슈 #27의 소비 저장소 이전과 핀 검증은 별도로 추적한다.
