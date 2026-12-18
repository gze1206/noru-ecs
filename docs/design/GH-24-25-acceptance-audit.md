# GH-24와 GH-25 수용 기준 대조

기준 커밋은 `53e618a`다. [GH-21 명세](../spec/GH-21-quality-roadmap.md)의 AC-5~AC-14를 기존 구현과 대조한다. 계약 시험은 `net11.0` Release에서 실행했다. 시간 기준은 정식 측정 기록이 없으므로 통과로 판정하지 않는다.

| 이슈 | GH-21 기준 | 상태 | 근거 |
| --- | --- | --- | --- |
| #24 | AC-5 | 충족 | `world-disposed-flag` 통과 |
| #24 | AC-6 | 충족 | `reject-message-distinguishes-handles` 통과 |
| #24 | AC-7 | 충족 | `slot-restored-after-oom-create` 통과 |
| #24 | AC-8 | 충족 | `slot-restored-after-oom-create` 통과 |
| #24 | AC-9 | 충족 | `readme-package-targets-match-project` 통과 |
| #24 | AC-10 | 충족 | `readme-unity-distribution` 통과 |
| #25 | AC-11 | 부분 충족, 이월 | `owner-thread-rejects-foreign-readers`가 대표 연산을 확인한다. 전체 공개 연산은 확인하지 않았다. |
| #25 | AC-12 | 부분 충족, 이월 | `owner-thread-rejects-foreign-readers`가 시험한 대표 연산의 Count와 구조 버전을 확인한다. 나머지 공개 연산은 확인하지 않았다. |
| #25 | AC-13 | 미측정, 이월 | 검사 비용의 정식 측정 기록이 없다. |
| #25 | AC-14 | 미측정, 이월 | 검사 비용의 정식 측정 기록이 없다. |

기준 커밋에서 시험에 빠진 예는 `World.Capacity`, `World.TransferOwnership`, `World.QueryEntities`, `World.CopyEntities`, `World.ReadEvents`, `World.CreateCommandBuffer`, 여러 `Query`·`CopyQuery`·`Each` 오버로드, `CommandBuffer.Resolve`, `CommandBuffer.Remove(Entity)`, `CommandBuffer.Destroy(Entity)`, `Scheduler.Add(ISystem)`이다. 이후 `owner-thread-rejects-foreign-readers`가 열거한 연산, Spawn 오버로드, 월드 이미지 연산과 소유 스레드에서 만든 쿼리의 열거 시작을 추가했다. 각 연산을 단독 호출할 때 전후 상태를 비교한다. 별도로 스레드 8개의 반복 호출을 확인한다. 표의 상태는 기준 커밋의 감사 결과를 보존한다.

후속 측정은 [계획 초안](../perf/GH-25-owner-thread-measurement-draft.md)을 확정하고 사전 등록한 뒤 진행한다. 초안은 사전 등록이 아니다.
