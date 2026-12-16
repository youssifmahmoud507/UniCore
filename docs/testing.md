# Unit tests (Week 24)

How the unit tests are built, what Week 24 added, and what is still not covered. Numbers are from the runs on the developer machine.

| Run | Unit tests |
|---|---|
| Before Week 24 | 1677 |
| After Week 24 | 1873 |

## How a test is built

Every module has a `*TestEnv` class. It wires the real handler (or service) to in-memory fakes of the repositories, the unit of work, the audit writer, the clock and the current user, and it uses the **real** `PermissionAuthorizer`, so permission and scope rules are tested, not bypassed.

- `FakeAggregateRepository<T>` and `FakeEntityRepository<T>` evaluate the specification's criteria on a list. They do **not** apply ordering, paging or includes. A test that needs ordering must test the specification itself.
- `Rbac.Uow.FailWith` makes the next save fail (use `CommonErrors.DatabaseUpdateFailed` or `CommonErrors.DuplicateResource`). `Rbac.Uow.SaveCalls` counts saves. `Rbac.Audit.Entries` holds what was audited.
- A fake can only roll back what it can model: after a failed save the in-memory object keeps its changes. A test that checks "retry later works" must not depend on rolled-back state.
- Cross-module services owned by someone else (the workflow engine, the course catalogue, placement checks, account provisioning) are fakes (`FakeWorkflowService`, `FakeCourseCatalog`, `FakePlacementVerifier`, `FakeAccountProvisioner`).

## What every handler test covers

1. The happy path, including the audit row (actor, entity, old and new values).
2. Signed out, missing permission, wrong scope, someone else's record.
3. Every validation error, and that nothing was stored or audited.
4. A failed save: the error comes back and no audit row is written.
5. For event handlers: **a second delivery of the same event changes nothing** (no second row, no second audit entry, no second email).
6. For event handlers: a permanent problem is recorded and the event is finished; a problem that may go away is returned so the event is retried.

## Added in Week 24

| Area | Tests | What it covers |
|---|---|---|
| Student requests (`StudentRequests/`) | withdrawal and leave requests: domain, `StudentRequestHandler`, workflow reactions | window edges (21 Sep to 15 Nov), one pending request per enrollment or student, lost race on the unique index, workflow that cannot start cancels the request, late events after a request is closed |
| Grade changes (`Grading/GradeChange*`) | domain, `GradeChangeHandler`, `GradeChangeWorkflowHandlers` | score range checked at request time, only final grades, one pending request per grade, approver recorded from the last approval, grade corrected through `GradeCorrectionService` |
| Students (`Students/`) | `StudentAdmissionService`, `StudentManagementHandler` | number generated only after validation, account failure keeps the student, status and program rules, staff need a Global scope |
| Admission to student (`Students/AdmissionAcceptedStudentHandlerTests`) | `AdmissionAcceptedStudentHandler` | redelivery, reuse of a person or student from an earlier half-finished try, missing references, no active plan |

## Defect found while writing the tests (fixed in Week 26)

`StudentRequestWorkflowHandlers` withdraws the enrollment (commit 1) and then marks the request applied (commit 2). If commit 2 failed and the event was redelivered, the second attempt found the enrollment already withdrawn and the request was marked **Failed** although the withdrawal had happened. The handler now checks whether the enrollment is already withdrawn before it treats the refusal as permanent, and finishes the request as applied. Covered by `A_retry_after_the_enrollment_was_already_withdrawn_finishes_the_request_as_applied`.

## Not covered yet (Developer 1 code)

- `ExpiredRequestsService`
- `AcademicNotificationHandlers` and `AcademicRealtimeHandlers`
- `MyNotificationsHandler`

Finance, documents and the workflow engine belong to Developer 2.

## Adding a test

Put it next to the module's other tests, reuse that module's `*TestEnv`, name the test after the behaviour (`A_second_delivery_of_the_completed_event_changes_nothing`), and keep one behaviour per test.
