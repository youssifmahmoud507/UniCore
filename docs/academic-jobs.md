# Academic Hangfire jobs (Week 22)

All jobs run once a day inside the API process (Hangfire, SQL Server storage), are registered in `UseBackgroundJobs`, are scoped, have no automatic retry
(tomorrow's run does the same work) and only log the `Result` of their service. The services never throw and check no permission (no user is involved).

| Job id | Time (UTC) | Service | What it does | Why a second run changes nothing |
|---|---|---|---|---|
| `attendance-warnings` | 05:00 | `AttendanceWarningRunner` | Sections with a session closed in the last 150 days are passed to `IAttendanceWarningService.EvaluateSectionAsync` | a warning is issued only for a level worse than the student's last one |
| `academic-standing` | 05:30 | `AcademicStandingRecalculationService` | Active students: cumulative GPA -> standing; stored if different (`STUDENT_STANDING_RECALCULATED`) | an equal standing is not written; null standing (no grades) keeps the current one |
| `graduation-eligibility` | 06:00 | `GraduationEligibilityRefreshService` | Submitted graduation applications: `IGraduationEligibilityService.CheckAsync`, stored as `IsEligible` / `EligibilityUpdatedAt` (`GRADUATION_ELIGIBILITY_CHANGED`) | only the first check or a flip is saved |

Expired admission applications (`admission-expiry`, 03:00) and registration completion (04:00) already existed (Dev 2 / Week 9) and are not duplicated.

## Failure behaviour
A failing section, student or application is counted in the outcome (`Failed`) and skipped; the others are still processed. Work is paged (100 per page,
bounded number of pages) and saved per page, so a concurrency conflict loses only that page until the next run.

## Migration
`GraduationApplications` gets two nullable columns: `IsEligible` (bit) and `EligibilityUpdatedAt`. Migration name: `AddGraduationEligibilityRefresh`.

## API
`GraduationApplicationSummary` has two new trailing fields, `IsEligible` and `EligibilityUpdatedAt` (null until the first daily check).

## Notes for Dev 2
- The jobs above write audit entries with no actor (system actions).
- Standing changes do not raise an event today; if students should be told ("you are now on probation"), add a `StandingChanged` event and a handler (see `docs/events.md`).
