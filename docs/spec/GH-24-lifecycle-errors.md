---
issue: GH-24
title: '수명과 오류 처리 보강'
status: approved
decisions: []
---

# GH-24 — 수명과 오류 처리 보강

> 이슈: https://github.com/gze1206/noru-ecs/issues/24

## 목표

월드의 폐기 상태와 잘못된 핸들의 거부 이유를 공개한다. 청크 할당 실패 뒤 슬롯을 복구한다. README의 패키지 대상과 Unity 지원을 명확히 한다. 범위는 [GH-21](GH-21-quality-roadmap.md) AC-5~AC-10이다. 스레드 검사와 성능 측정은 범위 밖이다.

## 입력 / 출력

입력은 월드 연산, 엔티티 핸들, 청크 할당 실패다. 출력은 폐기 상태, 예외 메시지, 보존된 슬롯과 README다.

## 동작 / 상태 전이

월드 소유 스레드는 폐기 전후에 `IsDisposed`를 읽는다. `Set`과 `Get`은 잘못된 핸들을 거부한다. 청크 할당 실패 시 월드는 확보한 슬롯을 되돌린다.

## 성공 / 실패 조건과 엣지 케이스

수용 기준을 모두 통과하면 성공이다. 실패 주입 뒤에도 빈 슬롯의 수가 줄면 실패다. 기본값, 다른 월드, 낡은 세대, 범위 밖 슬롯은 각각 다른 거부 이유를 가진다.

## 결정

새 ADR 후보는 없다. 기존 구현과 GH-21의 기준을 소급해 기록한다. 코디네이터가 2026-12-18에 명세를 승인했다.

## 수용 기준

- **AC-1** `World.IsDisposed`는 폐기 전 false, 폐기 뒤 true를 반환한다. GH-21 AC-5에 대응한다.
- **AC-2** `Set`과 `Get`은 다른 월드, 낡은 세대, 범위 밖 슬롯, 기본값 핸들에 각각 다른 예외 메시지를 낸다. GH-21 AC-6에 대응한다.
- **AC-3** 주입한 청크 할당 실패로 `Create`가 `OutOfMemoryException`을 던진 뒤 `Count`는 실패 전과 같다. GH-21 AC-7에 대응한다.
- **AC-4** 청크 할당 실패 뒤 `Capacity - Count`번의 `Create`가 모두 성공한다. GH-21 AC-8에 대응한다.
- **AC-5** README의 패키지 대상 프레임워크는 프로젝트의 `TargetFrameworks`와 같다. GH-21 AC-9에 대응한다.
- **AC-6** README는 Unity에서 패키지 또는 DLL 참조만 지원하고 C# 9 제한으로 소스 포함을 지원하지 않는다고 밝힌다. GH-21 AC-10에 대응한다.

## 검증 방법

계약 테스트의 `world-disposed-flag`, `reject-message-distinguishes-handles`, `slot-restored-after-oom-create`, `readme-package-targets-match-project`, `readme-unity-distribution`을 실행한다. Spawn 실패 복구 시험도 실행한다.

## 구현 계획 / 완료 조건

기존 PR #35의 구현을 수용 기준과 대조한다. 수용 기준을 확인하고 명세 승인을 받으면 완료다.
