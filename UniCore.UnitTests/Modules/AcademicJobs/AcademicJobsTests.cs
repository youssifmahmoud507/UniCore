using UniCore.Application.Modules.AcademicJobs;
using UniCore.Application.Modules.Attendance;
using UniCore.Application.Modules.Graduation;
using UniCore.Application.Modules.Transcripts;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Attendance;
using UniCore.Domain.Modules.Graduation;
using UniCore.Domain.Modules.Students;
using UniCore.Domain.Modules.Transcripts;
using UniCore.UnitTests.Common;
using UniCore.UnitTests.Modules.Admissions;
using UniCore.UnitTests.Modules.Identity;
using UniCore.UnitTests.Modules.Transcripts;

namespace UniCore.UnitTests.Modules.AcademicJobs
{
    internal sealed class FakeWarningService : IAttendanceWarningService
    {
        public List<Guid> Calls { get; } = [];
        public HashSet<Guid> Failing { get; } = [];
        public int PerSection { get; set; } = 1;

        public Task<Result<int>> EvaluateSectionAsync(Guid courseSectionId, CancellationToken cancellationToken = default)
        {
            Calls.Add(courseSectionId);
            return Task.FromResult(Failing.Contains(courseSectionId) ? Result<int>.Fail(AttendanceErrors.SectionNotFound) : Result<int>.Ok(PerSection));
        }
    }

    internal sealed class FakeGpa : IGpaCalculationService
    {
        public Dictionary<Guid, AcademicStanding?> Standings { get; } = [];
        public HashSet<Guid> Failing { get; } = [];

        public Task<Result<StudentGpaInfo>> GetCumulativeAsync(Guid studentId, CancellationToken cancellationToken = default)
            => Task.FromResult(Failing.Contains(studentId)
                ? Result<StudentGpaInfo>.Fail(TranscriptErrors.NoGrades)
                : Result<StudentGpaInfo>.Ok(new StudentGpaInfo(studentId, new GpaFigures(2.5m, 30, 30, Standings.GetValueOrDefault(studentId)), 0)));

        public Task<Result<SemesterGpaInfo>> GetSemesterAsync(Guid studentId, Guid semesterId, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<SemesterGpaInfo>.Fail(TranscriptErrors.NoGrades));

        public Task<Result<IReadOnlyList<Guid>>> GetPassedCourseIdsAsync(Guid studentId, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<IReadOnlyList<Guid>>.Ok([]));
    }

    internal sealed class FakeEligibility : IGraduationEligibilityService
    {
        public Dictionary<Guid, bool> Eligible { get; } = [];
        public HashSet<Guid> Failing { get; } = [];

        public Task<Result<GraduationEligibility>> CheckAsync(Guid studentId, CancellationToken cancellationToken = default)
            => Task.FromResult(Failing.Contains(studentId)
                ? Result<GraduationEligibility>.Fail(GraduationErrors.NotEligible)
                : Result<GraduationEligibility>.Ok(new GraduationEligibility(studentId, Eligible.GetValueOrDefault(studentId), new GpaFigures(3m, 100, 100, null), [], [])));
    }

    public class AcademicJobsTests
    {
        private static readonly DateTimeOffset Now = new(2027, 3, 1, 5, 0, 0, TimeSpan.Zero);

        private static AttendanceSession ClosedSession(Guid sectionId, DateTimeOffset closedAt)
        {
            var session = ResultAssert.Succeeded(AttendanceSession.Open(sectionId, new DateOnly(2027, 2, 1), new TimeOnly(9, 0), null, closedAt.AddHours(-1)));
            ResultAssert.Succeeded(session.Close(closedAt));
            return session;
        }

        // ---------- attendance warnings ----------

        private sealed class AttendanceJobEnv
        {
            public FakeClock Clock { get; } = new(Now);
            public FakeAggregateRepository<AttendanceSession> Sessions { get; } = new();
            public FakeWarningService Warnings { get; } = new();
            public AttendanceWarningRunner Runner => new(Sessions, Warnings, Clock);
        }

        [Fact]
        public async Task Each_section_with_a_recently_closed_session_is_evaluated_once()
        {
            var env = new AttendanceJobEnv();
            var a = Guid.NewGuid();
            var b = Guid.NewGuid();
            env.Sessions.Items.AddRange([ClosedSession(a, Now.AddDays(-1)), ClosedSession(a, Now.AddDays(-2)), ClosedSession(b, Now.AddDays(-3))]);

            var outcome = ResultAssert.Succeeded(await env.Runner.RunAsync());

            Assert.Equal(2, outcome.Sections);
            Assert.Equal(2, outcome.Warnings);
            Assert.Equal(0, outcome.Failed);
            Assert.Equal(2, env.Warnings.Calls.Count);
        }

        [Fact]
        public async Task Open_sessions_and_old_sessions_are_not_evaluated()
        {
            var env = new AttendanceJobEnv();
            var open = ResultAssert.Succeeded(AttendanceSession.Open(Guid.NewGuid(), new DateOnly(2027, 2, 1), new TimeOnly(9, 0), null, Now));
            env.Sessions.Items.AddRange([open, ClosedSession(Guid.NewGuid(), Now.AddDays(-(AttendanceWarningRunner.LookbackDays + 5)))]);

            var outcome = ResultAssert.Succeeded(await env.Runner.RunAsync());

            Assert.Equal(0, outcome.Sections);
            Assert.Empty(env.Warnings.Calls);
        }

        [Fact]
        public async Task A_failing_section_is_counted_and_the_next_section_still_runs()
        {
            var env = new AttendanceJobEnv();
            var bad = Guid.NewGuid();
            var good = Guid.NewGuid();
            env.Warnings.Failing.Add(bad);
            env.Sessions.Items.AddRange([ClosedSession(bad, Now.AddDays(-1)), ClosedSession(good, Now.AddDays(-1))]);

            var outcome = ResultAssert.Succeeded(await env.Runner.RunAsync());

            Assert.Equal(1, outcome.Failed);
            Assert.Equal(1, outcome.Warnings);
            Assert.Contains(good, env.Warnings.Calls);
        }

        // ---------- academic standing ----------

        private sealed class StandingEnv
        {
            public TranscriptsTestEnv Base { get; } = new();
            public FakeGpa Gpa { get; } = new();
            public AcademicStandingRecalculationService Service => new(Base.Students, Gpa, Base.Rbac.Uow, Base.Clock, Base.Rbac.Audit);
        }

        [Fact]
        public async Task A_changed_standing_is_stored_and_audited_and_the_second_run_changes_nothing()
        {
            var env = new StandingEnv();
            var student = env.Base.SeedStudent();
            env.Gpa.Standings[student.Id] = AcademicStanding.Probation;

            var first = ResultAssert.Succeeded(await env.Service.RunAsync());

            Assert.Equal(1, first.Changed);
            Assert.Equal(AcademicStanding.Probation, student.Profile!.AcademicStanding);
            Assert.Single(env.Base.Rbac.Audit.Entries, e => e.Action == AcademicJobAuditActions.StandingRecalculated);

            var saves = env.Base.Rbac.Uow.SaveCalls;
            var second = ResultAssert.Succeeded(await env.Service.RunAsync());

            Assert.Equal(0, second.Changed);
            Assert.Equal(saves, env.Base.Rbac.Uow.SaveCalls);
            Assert.Single(env.Base.Rbac.Audit.Entries, e => e.Action == AcademicJobAuditActions.StandingRecalculated);
        }

        [Fact]
        public async Task A_student_with_no_calculated_standing_keeps_the_one_they_have()
        {
            var env = new StandingEnv();
            var student = env.Base.SeedStudent();
            var before = student.Profile!.AcademicStanding;

            var outcome = ResultAssert.Succeeded(await env.Service.RunAsync());

            Assert.Equal(0, outcome.Changed);
            Assert.Equal(before, student.Profile!.AcademicStanding);
        }

        [Fact]
        public async Task A_failing_student_is_counted_and_the_others_are_still_updated()
        {
            var env = new StandingEnv();
            var bad = env.Base.SeedStudent();
            var good = env.Base.SeedStudent();
            env.Gpa.Failing.Add(bad.Id);
            env.Gpa.Standings[good.Id] = AcademicStanding.Honors;

            var outcome = ResultAssert.Succeeded(await env.Service.RunAsync());

            Assert.Equal(1, outcome.Failed);
            Assert.Equal(1, outcome.Changed);
            Assert.Equal(AcademicStanding.Honors, good.Profile!.AcademicStanding);
        }

        // ---------- graduation eligibility ----------

        private sealed class GraduationEnv
        {
            public FakeClock Clock { get; } = new(Now);
            public RbacTestEnv Rbac { get; } = new();
            public FakeAggregateRepository<GraduationApplication> Applications { get; } = new();
            public FakeEligibility Eligibility { get; } = new();
            public GraduationEligibilityRefreshService Service => new(Applications, Eligibility, Rbac.Uow, Clock, Rbac.Audit);

            public GraduationApplication Submitted(Guid studentId)
            {
                var application = ResultAssert.Succeeded(GraduationApplication.Submit(studentId, Guid.NewGuid(), Guid.NewGuid(), Now));
                Applications.Items.Add(application);
                return application;
            }
        }

        [Fact]
        public async Task The_first_check_is_stored_and_a_repeat_with_the_same_answer_changes_nothing()
        {
            var env = new GraduationEnv();
            var studentId = Guid.NewGuid();
            var application = env.Submitted(studentId);
            env.Eligibility.Eligible[studentId] = true;

            var first = ResultAssert.Succeeded(await env.Service.RunAsync());

            Assert.Equal(1, first.Changed);
            Assert.True(application.IsEligible);
            Assert.Single(env.Rbac.Audit.Entries, e => e.Action == GraduationAuditActions.EligibilityChanged);

            var saves = env.Rbac.Uow.SaveCalls;
            var second = ResultAssert.Succeeded(await env.Service.RunAsync());

            Assert.Equal(0, second.Changed);
            Assert.Equal(saves, env.Rbac.Uow.SaveCalls);
        }

        [Fact]
        public async Task A_student_who_stops_being_eligible_is_recorded_as_a_change()
        {
            var env = new GraduationEnv();
            var studentId = Guid.NewGuid();
            var application = env.Submitted(studentId);
            env.Eligibility.Eligible[studentId] = true;
            ResultAssert.Succeeded(await env.Service.RunAsync());

            env.Eligibility.Eligible[studentId] = false;
            var outcome = ResultAssert.Succeeded(await env.Service.RunAsync());

            Assert.Equal(1, outcome.Changed);
            Assert.False(application.IsEligible);
            Assert.Equal(2, env.Rbac.Audit.Entries.Count(e => e.Action == GraduationAuditActions.EligibilityChanged));
        }

        [Fact]
        public async Task Applications_that_are_not_submitted_are_left_alone()
        {
            var env = new GraduationEnv();
            var application = env.Submitted(Guid.NewGuid());
            ResultAssert.Succeeded(application.Cancel(Now));

            var outcome = ResultAssert.Succeeded(await env.Service.RunAsync());

            Assert.Equal(0, outcome.Checked);
            Assert.Null(application.IsEligible);
        }

        [Fact]
        public async Task A_failing_check_is_counted_and_the_other_applications_are_still_refreshed()
        {
            var env = new GraduationEnv();
            var bad = Guid.NewGuid();
            var good = Guid.NewGuid();
            env.Submitted(bad);
            var ok = env.Submitted(good);
            env.Eligibility.Failing.Add(bad);
            env.Eligibility.Eligible[good] = true;

            var outcome = ResultAssert.Succeeded(await env.Service.RunAsync());

            Assert.Equal(1, outcome.Failed);
            Assert.Equal(1, outcome.Changed);
            Assert.True(ok.IsEligible);
        }

        [Fact]
        public void Recording_eligibility_on_a_cancelled_application_is_refused()
        {
            var application = ResultAssert.Succeeded(GraduationApplication.Submit(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Now));
            ResultAssert.Succeeded(application.Cancel(Now));

            var result = application.RecordEligibility(true, Now);

            Assert.True(result.IsFailure);
            Assert.Equal(GraduationErrors.InvalidState.Code, result.Error?.Code);
        }
    }
}
