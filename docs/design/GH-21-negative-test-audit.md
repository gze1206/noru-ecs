# GH-21 AC-5~AC-12 부정 시험 검출력 점검

## 목적과 방법

작업자는 [GH-21 명세](../spec/GH-21-quality-roadmap.md)의 AC-5~AC-12 시험이 대표 결함을 검출하는지 확인했다. 기준 커밋은 `6db01b0`다. 작업자는 각 결함을 로컬에 하나씩 임시로 넣었다. 작업자는 대응 시험만 실행했다. 작업자는 임시 결함과 시험 선택 코드를 모두 복구했다. 결함을 넣은 코드는 커밋하지 않았다.

시험 명령은 `dotnet run --project tests/ContractTests -c Release`다. 임시 시험 선택 코드는 `NORU_AUDIT_TEST`와 같은 이름의 시험만 실행했다. 선택 코드는 시험 본문을 바꾸지 않았다. 선택 실행의 전체 시험 수 출력은 실행하지 않은 시험을 포함하므로 성공 개수로 해석하지 않는다.

## 결과

| GH-21 기준 | 임시 결함 | 대응 시험 | 결과 |
| --- | --- | --- | --- |
| AC-5 | `World.IsDisposed`가 항상 false를 반환한다. | `world-disposed-flag` | 실패: 폐기 뒤 상태 검사 |
| AC-6 | 다른 월드 핸들의 메시지를 기본값 핸들과 같게 한다. | `reject-message-distinguishes-handles` | 실패: `Set` 메시지 검사 |
| AC-6 | `Get`의 모든 무효 핸들이 같은 메시지를 낸다. | `reject-message-distinguishes-handles` | 실패: `Get` 메시지 검사 |
| AC-7 | `Create`의 할당 실패 처리에서 Count를 늘린다. | `slot-restored-after-oom-create` | 실패: Count 검사 |
| AC-8 | `Create`의 할당 실패 처리에서 슬롯 반환을 뺀다. | `slot-restored-after-oom-create` | 실패: 남은 슬롯 생성 중 용량 소진 예외 |
| AC-9 | README의 대상 목록에서 `netstandard2.1`을 뺀다. | `readme-package-targets-match-project` | 실패: 대상 목록 검사 |
| AC-10 | README의 Unity 지원 문장에서 소스 포함도 지원한다고 쓴다. | `readme-unity-distribution` | 실패: 지원 방식 문장 검사 |
| AC-11 | `World.Capacity`의 소유 스레드 검사를 뺀다. | `owner-thread-rejects-foreign-readers` | 실패: 거부 예외 검사 |
| AC-11 | `CommandBuffer.Count`의 소유 스레드 검사를 뺀다. | `owner-thread-rejects-foreign-readers` | 실패: 거부 예외 검사 |
| AC-11 | `Scheduler.Count`의 소유 스레드 검사를 뺀다. | `owner-thread-rejects-foreign-readers` | 실패: 거부 예외 검사 |
| AC-12 | 비소유 스레드 거부 전에 Count를 늘린다. | `owner-thread-rejects-foreign-readers` | 실패: 호출 전후 Count 검사 |
| AC-12 | 비소유 스레드의 `SendEvent`가 거부 전에 쓰기 버퍼에 이벤트를 넣는다. | `owner-thread-rejects-foreign-readers` | 실패: 호출 전후 이벤트 쓰기 버퍼 검사 |

모든 임시 결함을 대응 시험이 검출했다. 작업자는 시험 보강이 필요한 결함을 발견하지 못했다. 이 결과는 표의 결함에 한정한다. 이 결과는 가능한 모든 결함의 검출을 보장하지 않는다.
