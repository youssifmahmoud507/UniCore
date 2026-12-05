# Domain events (Week 21)

Events are records implementing `IDomainEvent` (`Guid EventId`, `DateTimeOffset OccurredAt`). Aggregates raise them, the outbox stores them
in the same transaction and delivers them **at least once** to every `IDomainEventHandler<T>`. A handler can therefore see the same event twice
and must change nothing the second time. `EventCatalogueTests` enforces the shape of every event and that every event has a handler
(or is listed as "no handler yet").

## Idempotency rule
Key the work by `EventId` (or by the natural key of the effect), check before writing, return `Result.Ok()` when already done, and commit
(with its audit entry) only when something changed.

## Catalogue
Overview written from the handler audit; the Idempotency column is the intended behaviour, and the redelivery tests exist only for the handlers named in the tests (OrphanGrade, StudentAdmittedAudit, GradeCorrectedTranscript). Other rows are candidates for Week 24 tests.

| Event | Raised by | Consumers | Idempotency |
|---|---|---|---|
| StudentAdmitted | Student.Create (admission) | StudentAdmittedAuditHandler | audit once per student |
| AdmissionApplicationAccepted | AdmissionApplication.Accept | AdmissionAcceptedStudentHandler (Dev 2) | student created once per application |
| EnrollmentCreated | Enrollment | Charge (Finance), Notification, AcademicRealtime | notification keyed by user+type+EventId; push is harmless |
| EnrollmentDropped | Enrollment | OrphanGradeHandler, Finance, Notification, AcademicRealtime | second time there is no grade to remove |
| GradePublished | Grade | Notification, AcademicRealtime | keyed by EventId |
| GradeCorrected | Grade | Notification, AcademicRealtime, **GradeCorrectedTranscriptHandler (N-53)** | one note per (transcript, EventId), unique index |
| TranscriptIssued | TranscriptSnapshot.Issue | audit/notification handler | keyed by EventId |
| GraduationApproved | Graduation | Notification | keyed by EventId |
| AttendanceWarningIssued | Attendance | Notification | keyed by EventId |
| AnnouncementPublished | Announcement.Publish | Notification, AcademicRealtime | keyed by EventId |
| Assessment/Exam/Schedule events | respective aggregates | Notification | keyed by EventId |
| Workflow* events | Workflow | StudentServices handlers, Notification | keyed by request state |
| FinancialHold*, PaymentRecorded, RefundProcessed | Finance | Notification | keyed by EventId |
| AssessmentClosed, EmployeeTerminated, SectionScheduled | respective aggregates | none yet | listed in `NoHandlerYet` |

## N-53: corrected grade after an official transcript
`GradeCorrectedTranscriptHandler` finds the student's official transcripts that contain the corrected grade and appends a
`TranscriptCorrectionNotice` (old/new percentage and letter, source event) to each. Transcripts stay frozen.
- Table `transcript.TranscriptCorrectionNotices`, unique index (TranscriptSnapshotId, SourceEventId).
- Audit action `TRANSCRIPT_CORRECTION_NOTED`.
- Read: `GET api/v1/transcripts/snapshots/{id}/corrections` (Transcripts.Read, same scope rule as the transcript). An empty list means the transcript is still current.

## Notes for Dev 2
- A transcript verification endpoint (public code check) should call the same query and show "corrected since issue" when the list is not empty.
- Any new event: add it to a module, give it a handler or add it to `NoHandlerYet` in `EventCatalogueTests`, and make the handler idempotent.
