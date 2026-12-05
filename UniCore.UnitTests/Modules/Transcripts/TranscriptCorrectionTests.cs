using UniCore.Application.Modules.Grading;
using UniCore.Application.Modules.Transcripts;
using UniCore.Domain.Modules.Grading;
using UniCore.Domain.Modules.Transcripts;
using UniCore.UnitTests.Common;

namespace UniCore.UnitTests.Modules.Transcripts
{
    // N-53: a correction after issue leaves the official transcript frozen but leaves a note on it; a redelivered event leaves no second note.
    public class TranscriptCorrectionTests
    {
        private static GradeCorrectedTranscriptHandler HandlerOf(TranscriptsTestEnv env)
            => new(env.Snapshots, env.Notices, env.Rbac.Uow, env.Rbac.Audit, env.Clock);

        private static GradeCorrected CorrectionOf(Guid studentId, GradeRecordInfo grade, Guid? eventId = null)
            => new(eventId ?? Guid.NewGuid(), DateTimeOffset.UtcNow, grade.GradeId, grade.EnrollmentId, studentId, grade.CourseSectionId, grade.AcademicSemesterId,
                grade.CourseId, grade.Credits, grade.Percentage, grade.Letter, 92m, "A-", 3.7m, true);

        private static async Task<(TranscriptsTestEnv Env, Domain.Modules.Students.Student Student, Guid SnapshotId)> IssuedAsync()
        {
            var env = new TranscriptsTestEnv();
            var student = env.SeedStudent();
            var fall = env.SeedSemester(new DateOnly(2026, 9, 1));
            env.AddGrade(env.SeedCourse("CS101"), fall.Id, 3, 3.3m);
            env.AsRegistrar();

            var issued = (await env.Issue.IssueAsync(student.Id, TranscriptsTestEnv.Request)).Value!;
            return (env, student, issued.SnapshotId!.Value);
        }

        [Fact]
        public async Task A_correction_adds_a_note_to_the_transcript_that_contains_the_grade_and_audits_it()
        {
            var (env, student, snapshotId) = await IssuedAsync();
            var grade = env.Grades.Records[0];
            var saves = env.Rbac.Uow.SaveCalls;

            ResultAssert.Succeeded(await HandlerOf(env).HandleAsync(CorrectionOf(student.Id, grade)));

            var notice = Assert.Single(env.Notices.Items);
            Assert.Equal(snapshotId, notice.TranscriptSnapshotId);
            Assert.Equal(grade.GradeId, notice.GradeId);
            Assert.Equal("B+", notice.OldLetter);
            Assert.Equal("A-", notice.NewLetter);
            Assert.Equal(saves + 1, env.Rbac.Uow.SaveCalls);
            Assert.Single(env.Rbac.Audit.Entries, e => e.Action == TranscriptAuditActions.CorrectionNoted);
        }

        [Fact]
        public async Task The_official_transcript_itself_is_not_changed_by_the_note()
        {
            var (env, student, snapshotId) = await IssuedAsync();
            var before = (await env.Query.GetSnapshotAsync(snapshotId)).Value!;

            ResultAssert.Succeeded(await HandlerOf(env).HandleAsync(CorrectionOf(student.Id, env.Grades.Records[0])));

            var after = (await env.Query.GetSnapshotAsync(snapshotId)).Value!;
            Assert.Equal(before.Cumulative.Gpa, after.Cumulative.Gpa);
            Assert.Equal(before.Semesters[0].Courses[0].Letter, after.Semesters[0].Courses[0].Letter);
        }

        [Fact]
        public async Task A_redelivered_event_adds_no_second_note_and_no_second_audit()
        {
            var (env, student, _) = await IssuedAsync();
            var handler = HandlerOf(env);
            var evt = CorrectionOf(student.Id, env.Grades.Records[0]);

            ResultAssert.Succeeded(await handler.HandleAsync(evt));
            var saves = env.Rbac.Uow.SaveCalls;
            ResultAssert.Succeeded(await handler.HandleAsync(evt));

            Assert.Single(env.Notices.Items);
            Assert.Equal(saves, env.Rbac.Uow.SaveCalls);
            Assert.Single(env.Rbac.Audit.Entries, e => e.Action == TranscriptAuditActions.CorrectionNoted);
        }

        [Fact]
        public async Task A_second_correction_of_the_same_grade_is_a_second_note()
        {
            var (env, student, _) = await IssuedAsync();
            var handler = HandlerOf(env);

            ResultAssert.Succeeded(await handler.HandleAsync(CorrectionOf(student.Id, env.Grades.Records[0])));
            ResultAssert.Succeeded(await handler.HandleAsync(CorrectionOf(student.Id, env.Grades.Records[0])));

            Assert.Equal(2, env.Notices.Items.Count);
        }

        [Fact]
        public async Task A_grade_that_is_on_no_official_transcript_changes_nothing()
        {
            var (env, student, _) = await IssuedAsync();
            var other = env.AddGrade(env.SeedCourse("CS102"), env.Grades.Records[0].AcademicSemesterId, 3, 2.0m);
            var saves = env.Rbac.Uow.SaveCalls;

            ResultAssert.Succeeded(await HandlerOf(env).HandleAsync(CorrectionOf(student.Id, other)));

            Assert.Empty(env.Notices.Items);
            Assert.Equal(saves, env.Rbac.Uow.SaveCalls);
        }

        [Fact]
        public async Task Another_students_transcript_is_never_noted()
        {
            var (env, _, _) = await IssuedAsync();
            var stranger = env.SeedStudent();

            ResultAssert.Succeeded(await HandlerOf(env).HandleAsync(CorrectionOf(stranger.Id, env.Grades.Records[0])));

            Assert.Empty(env.Notices.Items);
        }

        [Fact]
        public async Task The_notes_of_a_transcript_are_listed_for_someone_who_may_read_it()
        {
            var (env, student, snapshotId) = await IssuedAsync();
            ResultAssert.Succeeded(await HandlerOf(env).HandleAsync(CorrectionOf(student.Id, env.Grades.Records[0])));

            var list = (await env.Query.ListCorrectionsAsync(snapshotId)).Value!;

            var info = Assert.Single(list);
            Assert.Equal("A-", info.NewLetter);
        }

        [Fact]
        public void A_note_needs_its_source_event()
        {
            var result = TranscriptCorrectionNotice.Record(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, 80m, "B", 90m, "A-", DateTimeOffset.UtcNow);

            Assert.True(result.IsFailure);
            Assert.Equal(TranscriptErrors.CorrectionNoticeInvalid.Code, result.Error?.Code);
        }
    }
}
