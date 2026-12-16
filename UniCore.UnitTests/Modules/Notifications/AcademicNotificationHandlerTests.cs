using UniCore.Application.Modules.Courses;
using UniCore.Application.Modules.Notifications;
using UniCore.Application.Modules.Offerings;
using UniCore.Application.Modules.Registrations;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Assessments;
using UniCore.Domain.Modules.Attendance;
using UniCore.Domain.Modules.Courses;
using UniCore.Domain.Modules.Examination;
using UniCore.Domain.Modules.Graduation;
using UniCore.Domain.Modules.Grading;
using UniCore.Domain.Modules.Offerings;
using UniCore.Domain.Modules.Registrations;
using UniCore.Domain.Modules.Transcripts;
using UniCore.UnitTests.Modules.Communication;
using UniCore.UnitTests.Modules.Offerings;
using UniCore.UnitTests.Modules.Scheduling;
using UniCore.UnitTests.Modules.StudentServices;

namespace UniCore.UnitTests.Modules.Notifications
{
    // The academic events and what the student is told (AcademicNotificationHandlers): the right type, a readable text with the course
    // name, the event id (so a retry is ignored by the publisher) and nobody is told when there is nobody to tell.
    public class AcademicNotificationHandlerTests
    {
        private static readonly DateTimeOffset Now = new(2027, 1, 20, 9, 0, 0, TimeSpan.Zero);

        private sealed class Roster : IEnrollmentReadService
        {
            public Dictionary<Guid, List<Guid>> Students { get; } = [];

            public Task<Result<IReadOnlyList<EnrollmentInfo>>> GetStudentEnrollmentsAsync(Guid studentId, Guid semesterId, CancellationToken cancellationToken = default)
                => Task.FromResult(Result<IReadOnlyList<EnrollmentInfo>>.Ok([]));

            public Task<Result<IReadOnlyList<SectionRosterEntry>>> GetRosterAsync(Guid courseSectionId, CancellationToken cancellationToken = default)
            {
                IReadOnlyList<SectionRosterEntry> list = Students.TryGetValue(courseSectionId, out var ids)
                    ? [.. ids.Select(id => new SectionRosterEntry(Guid.NewGuid(), id, EnrollmentStatus.Registered))]
                    : [];

                return Task.FromResult(Result<IReadOnlyList<SectionRosterEntry>>.Ok(list));
            }
        }

        private sealed class Env
        {
            public StudentServicesTestEnv Services { get; } = new();
            public FakeNotificationPublisher Publisher { get; } = new();
            public Roster Enrollments { get; } = new();
            public FakeSchedulingOfferings Offerings { get; } = new();
            public FakeCourseCatalog Catalog { get; } = new();
            public AcademicNotifier Notifier { get; }

            public Env() => Notifier = new AcademicNotifier(new StudentNotifier(Publisher, Services.Students), Enrollments, Offerings, Catalog);

            // A section whose course the catalog knows: "CS101 Introduction to computing".
            public Guid KnownSection()
            {
                var sectionId = Guid.NewGuid();
                var versionId = Guid.NewGuid();
                var courseId = Guid.NewGuid();

                Offerings.Sections[sectionId] = new SectionInfo(sectionId, Guid.NewGuid(), versionId, courseId, Guid.NewGuid(), "A", 30, CourseSectionStatus.Open, CourseOfferingStatus.Open, 3, true);
                Catalog.Versions[versionId] = new CourseVersionInfo(versionId, courseId, "CS101", Guid.NewGuid(), 1, "Introduction to computing", 3, 2, 2, CourseVersionStatus.Active, new DateOnly(2026, 1, 1), null);

                return sectionId;
            }
        }

        private static NotificationRequest Single(Env env)
        {
            var sent = Assert.Single(env.Publisher.Sent);

            return sent;
        }

        [Fact]
        public async Task A_published_grade_tells_the_student_the_letter_and_percentage_with_the_course()
        {
            var env = new Env();
            var student = env.Services.SeedStudent();
            var section = env.KnownSection();
            var e = new GradePublished(Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), student.Id, section, Guid.NewGuid(), Guid.NewGuid(), 3, 88.5m, "A-", 3.7m, true);

            var result = await new GradePublishedNotificationHandler(env.Notifier).HandleAsync(e);

            Assert.True(result.IsSuccess, result.Error?.Code);
            var sent = Single(env);
            Assert.Equal(student.UserId, sent.UserId);
            Assert.Equal(NotificationTypes.GradePublished, sent.Type);
            Assert.Equal("Your grade in CS101 Introduction to computing is published: A- (88.5 percent).", sent.Content);
            Assert.Equal(e.EventId, sent.SourceEventId);
        }

        [Fact]
        public async Task A_corrected_grade_tells_the_old_and_the_new_result()
        {
            var env = new Env();
            var student = env.Services.SeedStudent();
            var e = new GradeCorrected(Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), student.Id, env.KnownSection(), Guid.NewGuid(), Guid.NewGuid(), 3, 70m, "C-", 88m, "B+", 3.3m, true);

            Assert.True((await new GradeCorrectedNotificationHandler(env.Notifier).HandleAsync(e)).IsSuccess);

            var sent = Single(env);
            Assert.Equal(NotificationTypes.GradeCorrected, sent.Type);
            Assert.Contains("from C- (70 percent) to B+ (88 percent)", sent.Content);
        }

        [Fact]
        public async Task When_the_course_cannot_be_read_the_notification_still_goes_out_as_your_course()
        {
            var env = new Env();
            var student = env.Services.SeedStudent();
            var e = new GradePublished(Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), student.Id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, 90m, "A", 4m, true);

            Assert.True((await new GradePublishedNotificationHandler(env.Notifier).HandleAsync(e)).IsSuccess);

            Assert.Contains("Your grade in your course is published", Single(env).Content);
        }

        [Fact]
        public async Task A_student_without_a_login_account_is_skipped_without_an_error()
        {
            var env = new Env();
            var student = env.Services.SeedStudent();
            var noAccount = Student_WithoutAccount(env);
            var e = new GradePublished(Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), noAccount, env.KnownSection(), Guid.NewGuid(), Guid.NewGuid(), 3, 90m, "A", 4m, true);

            var result = await new GradePublishedNotificationHandler(env.Notifier).HandleAsync(e);

            Assert.True(result.IsSuccess);
            Assert.Empty(env.Publisher.Sent);
            Assert.NotNull(student.UserId);
        }

        [Fact]
        public async Task An_unknown_student_is_skipped_without_an_error()
        {
            var env = new Env();
            var e = new GradePublished(Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, 90m, "A", 4m, true);

            Assert.True((await new GradePublishedNotificationHandler(env.Notifier).HandleAsync(e)).IsSuccess);
            Assert.Empty(env.Publisher.Sent);
        }

        [Theory]
        [InlineData(WarningLevel.Warning, false, "Attendance warning", "Please attend your next sessions.")]
        [InlineData(WarningLevel.Critical, true, "Critical attendance warning", "below the level required to sit the exam")]
        public async Task An_attendance_warning_says_how_serious_it_is(WarningLevel level, bool blocksExam, string title, string textPart)
        {
            var env = new Env();
            var student = env.Services.SeedStudent();
            var e = new AttendanceWarningIssued(Guid.NewGuid(), Now, Guid.NewGuid(), student.Id, env.KnownSection(), 72.5m, level, blocksExam);

            Assert.True((await new AttendanceWarningNotificationHandler(env.Notifier).HandleAsync(e)).IsSuccess);

            var sent = Single(env);
            Assert.Equal(NotificationTypes.AttendanceWarning, sent.Type);
            Assert.Equal(title, sent.Title);
            Assert.Contains("72.5 percent", sent.Content);
            Assert.Contains(textPart, sent.Content);
        }

        [Fact]
        public async Task Enrolling_and_dropping_tell_the_student_with_the_right_words()
        {
            var env = new Env();
            var student = env.Services.SeedStudent();
            var section = env.KnownSection();

            Assert.True((await new EnrollmentCreatedNotificationHandler(env.Notifier).HandleAsync(
                new EnrollmentCreated(Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), student.Id, section, Guid.NewGuid(), Guid.NewGuid(), 3))).IsSuccess);
            Assert.True((await new EnrollmentDroppedNotificationHandler(env.Notifier).HandleAsync(
                new EnrollmentDropped(Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), student.Id, section, Guid.NewGuid(), Guid.NewGuid(), 3, IsWithdrawal: false))).IsSuccess);
            Assert.True((await new EnrollmentDroppedNotificationHandler(env.Notifier).HandleAsync(
                new EnrollmentDropped(Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), student.Id, section, Guid.NewGuid(), Guid.NewGuid(), 3, IsWithdrawal: true))).IsSuccess);

            Assert.Equal(3, env.Publisher.Sent.Count);
            Assert.Equal(NotificationTypes.EnrollmentConfirmed, env.Publisher.Sent[0].Type);
            Assert.Equal("You are registered in CS101 Introduction to computing (3 credits).", env.Publisher.Sent[0].Content);
            Assert.Equal("Registration removed", env.Publisher.Sent[1].Title);
            Assert.Equal("Withdrawal confirmed", env.Publisher.Sent[2].Title);
            Assert.Equal("You withdrew from CS101 Introduction to computing.", env.Publisher.Sent[2].Content);
        }

        [Fact]
        public async Task A_transcript_and_a_graduation_tell_the_student()
        {
            var env = new Env();
            var student = env.Services.SeedStudent();

            Assert.True((await new TranscriptIssuedNotificationHandler(env.Notifier).HandleAsync(
                new TranscriptIssued(Guid.NewGuid(), Now, Guid.NewGuid(), student.Id, "VERIFY1", 3.5m))).IsSuccess);
            Assert.True((await new GraduationApprovedNotificationHandler(env.Notifier).HandleAsync(
                new GraduationApproved(Guid.NewGuid(), Now, Guid.NewGuid(), student.Id, Guid.NewGuid(), Guid.NewGuid(), 3.456m, 140, null, new DateOnly(2027, 6, 30), Guid.NewGuid()))).IsSuccess);

            Assert.Equal(NotificationTypes.TranscriptIssued, env.Publisher.Sent[0].Type);
            Assert.Equal(NotificationTypes.GraduationApproved, env.Publisher.Sent[1].Type);
            Assert.Contains("2027-06-30 with 140 credits and a cumulative GPA of 3.46", env.Publisher.Sent[1].Content);
        }

        [Fact]
        public async Task An_exam_and_a_grading_scheme_tell_everyone_on_the_roster_once()
        {
            var env = new Env();
            var first = env.Services.SeedStudent();
            var second = env.Services.SeedStudent();
            var section = env.KnownSection();
            env.Enrollments.Students[section] = [first.Id, second.Id, first.Id];

            Assert.True((await new ExamPublishedNotificationHandler(env.Notifier).HandleAsync(
                new ExamPublished(Guid.NewGuid(), Now, Guid.NewGuid(), section, ExamType.Final, new DateOnly(2027, 1, 25), new TimeOnly(9, 0), new TimeOnly(12, 0)))).IsSuccess);

            Assert.Equal(2, env.Publisher.Sent.Count);
            Assert.All(env.Publisher.Sent, n => Assert.Equal(NotificationTypes.ExamPublished, n.Type));
            Assert.All(env.Publisher.Sent, n => Assert.Equal("The Final exam of CS101 Introduction to computing is on 2027-01-25 from 09:00 to 12:00.", n.Content));
            Assert.Equal(new[] { first.UserId!.Value, second.UserId!.Value }.OrderBy(x => x).ToArray(), env.Publisher.Sent.Select(n => n.UserId).OrderBy(x => x).ToArray());

            env.Publisher.Sent.Clear();

            Assert.True((await new AssessmentPublishedNotificationHandler(env.Notifier).HandleAsync(
                new AssessmentPublished(Guid.NewGuid(), Now, Guid.NewGuid(), section, 4))).IsSuccess);
            Assert.True((await new AssessmentCancelledNotificationHandler(env.Notifier).HandleAsync(
                new AssessmentCancelled(Guid.NewGuid(), Now, Guid.NewGuid(), section))).IsSuccess);
            Assert.True((await new ExamCancelledNotificationHandler(env.Notifier).HandleAsync(
                new ExamCancelled(Guid.NewGuid(), Now, Guid.NewGuid(), section, ExamType.Midterm))).IsSuccess);

            Assert.Equal(6, env.Publisher.Sent.Count);
            Assert.Contains(env.Publisher.Sent, n => n.Type == NotificationTypes.AssessmentPublished && n.Content.Contains("(4 components)"));
            Assert.Contains(env.Publisher.Sent, n => n.Type == NotificationTypes.AssessmentCancelled);
            Assert.Contains(env.Publisher.Sent, n => n.Type == NotificationTypes.ExamCancelled && n.Content.Contains("Midterm exam"));
        }

        [Fact]
        public async Task A_section_with_nobody_on_the_roster_notifies_nobody()
        {
            var env = new Env();

            Assert.True((await new ExamPublishedNotificationHandler(env.Notifier).HandleAsync(
                new ExamPublished(Guid.NewGuid(), Now, Guid.NewGuid(), env.KnownSection(), ExamType.Final, new DateOnly(2027, 1, 25), new TimeOnly(9, 0), new TimeOnly(12, 0)))).IsSuccess);

            Assert.Empty(env.Publisher.Sent);
        }

        // A student of the fake repository that has no login account.
        private static Guid Student_WithoutAccount(Env env)
        {
            var created = UniCore.Domain.Modules.Students.Student.Create(
                Guid.NewGuid(), "2023CS" + Random.Shared.Next(1000, 9999), new DateOnly(2023, 9, 1), null, Guid.NewGuid(), env.Services.Program.Id, Guid.NewGuid(), null, Now);
            Assert.True(created.TryGetValue(out var student));
            env.Services.Students.Items.Add(student!);

            return student!.Id;
        }
    }
}
