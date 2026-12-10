# EF performance (Week 23)

Rule of the week: the number of database round trips of an operation must not grow with the size of the data it handles. Nothing in the
behaviour changed; the same answers come back with fewer queries. Specifications already read with `AsNoTracking` by default (tracking is opt-in with
`UseTracking()`), so the read paths were already untracked.

## Method
The numbers below are **counted from the code** (each repository call is one SQL query). To measure on a real database, set
`Logging:LogLevel:Microsoft.EntityFrameworkCore.Database.Command` to `Information` in `appsettings.Development.json`, call the endpoint once and count the
`Executed DbCommand` lines. `QueryCountTests` proves the shape (round trips independent of N) with counting fakes.

## N+1 removed
| Operation | Before | After | Where |
|---|---|---|---|
| Registration, section reached through a newer course version (plan of N courses) | 4 + 2N queries (plan loaded twice, then a version and its course per plan course) | 4 | `RegistrationPipeline.IsInStudyPlanAsync` |
| Graduation eligibility, R required courses | 2 + 2R | 4 | `GraduationEligibilityService.RequiredCoursesAsync` |
| Transcript / academic history, C distinct courses | C course lookups | 1 | `AcademicHistoryBuilder` |
| Registration, schedule conflict check | 2 queries (candidate, then held sections) | 1 query, and 0 when the student holds nothing yet | `ScheduleConflictService` |

Example: a plan of 40 courses: 84 queries -> 4 for one registration attempt that goes through the newer-version path (the direct path was already 2 -> 2).

New contract methods (Courses -> everyone): `ICourseCatalogReadService.GetVersionsAsync(ids)` and `GetCoursesAsync(ids)`: two queries however many ids; missing ids are absent from the result.
Anyone implementing `ICourseCatalogReadService` (fakes in tests) must add the two methods.

## Indexes (migration `AddPerformanceIndexes`)
| Table | New index | Query it serves |
|---|---|---|
| `grading.Grades` | (AcademicSemesterId, Status) | grades of a semester that are not published yet |
| `attendance.AttendanceSessions` | (Status, ClosedAt) | the daily attendance-warning job (sessions closed since a date) |

Checked and already covered: enrollments (RegistrationId+CourseSectionId, CourseSectionId+Status), registrations (StudentId+SemesterId), section meetings
(CourseSectionId+ScheduleSlotId leads with the section), grades by student/semester/enrollment, attendance records by student, students by status,
transcript snapshots by student, graduation applications by status.

## Not changed on purpose
- Every `GetByIdAsync` read in the read services stays; each is one indexed primary-key lookup.
- Projections: the read services already map to small records (`*Info`) in memory; moving the mapping into SQL would only help for wide aggregates and was not worth the risk this week.

## Notes for Dev 2
- Prefer the batch methods when you need many courses or versions (reports, notifications for a whole section).
- Anything new that filters by a column not at the front of an existing index needs its own index; say so in the PR.
