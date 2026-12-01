# Academic live signals (Week 20)

- `AcademicHub` at `/hubs/academic` (JWT; the browser sends it as `?access_token=`, accepted only for this hub and `/hubs/notifications`). One group per person; every open tab gets the signal.
- The client method is `academic` with `{ kind, referenceType, referenceId, occurredAt }`. It is a "something changed" signal: no marks, no names. The page reads the details from the REST API, which checks the permissions. A lost signal loses nothing (the database is the truth); the notifications of Developer 2 stay the reliable channel.
- Kinds: `registration.enrolled`, `registration.dropped`, `registration.withdrawn` (from `EnrollmentCreated` / `EnrollmentDropped`), `grade.published`, `grade.corrected` (from `GradePublished` / `GradeCorrected`), `announcement.published` (from `AnnouncementPublished`, same audience as the announcement notification, without the author), `message.received` (from `MessageSent`, the other participants of the thread).
- The handlers are `IDomainEventHandler`s next to the notification ones. Events are delivered at-least-once: a repeated signal only refreshes a page twice.
- Not covered yet: signals for instructors (roster changes), and attendance warnings (they are notifications today).
