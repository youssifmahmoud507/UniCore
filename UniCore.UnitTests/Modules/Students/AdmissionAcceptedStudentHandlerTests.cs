using UniCore.Application.Common.Abstractions;
using UniCore.Application.Common.Pagination;
using UniCore.Application.Modules.Audit;
using UniCore.Application.Modules.Students;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Admissions;
using UniCore.Domain.Modules.Audit;
using UniCore.Domain.Modules.Calendar;
using UniCore.Domain.Modules.Curriculum;
using UniCore.Domain.Modules.People;
using UniCore.Domain.Modules.Students;
using UniCore.Domain.Modules.University;
using UniCore.UnitTests.Common;
using UniCore.UnitTests.Modules.Admissions;
using UniCore.UnitTests.Modules.University;

namespace UniCore.UnitTests.Modules.Students
{
    // The audit rows are what the handler reads to know it is done, so the reader here looks at the same fake audit writer.
    internal sealed class AuditRowReader(List<AuditEntry> rows) : IAuditLogReader
    {
        public Error? FailWith { get; set; }

        public Task<Result<PagedResult<AuditLogItem>>> ListAsync(AuditLogFilter filter, PaginationQuery paging, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<PagedResult<AuditLogItem>>.Fail(AuditErrors.StorageUnavailable));

        public Task<Result<AuditLogItem>> GetAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<AuditLogItem>.Fail(AuditErrors.LogNotFound));

        public Task<Result<bool>> ExistsAsync(string action, string entityId, CancellationToken cancellationToken = default)
            => Task.FromResult(FailWith is not null
                ? Result<bool>.Fail(FailWith)
                : Result<bool>.Ok(rows.Any(e => e.Action == action && e.EntityId == entityId)));
    }

    public class AdmissionAcceptedStudentHandlerTests
    {
        private sealed class Env
        {
            public StudentsTestEnv Core { get; } = new();
            public FakeAggregateRepository<AdmissionApplication> Applications { get; } = new();
            public FakeAggregateRepository<Applicant> Applicants { get; } = new();
            public FakeEntityRepository<AcademicProgram> Programs { get; } = new();
            public FakeAggregateRepository<AcademicYear> Years { get; } = new();
            public FakeAggregateRepository<StudyPlan> Plans { get; } = new();
            public FakeAggregateRepository<StudyPlanVersion> Versions { get; } = new();
            public FakeAggregateRepository<PersonProfile> People { get; } = new();
            public AuditRowReader Reader { get; }
            public AdmissionAcceptedStudentHandler Handler { get; }

            public Applicant Applicant { get; }
            public AcademicProgram Program { get; }
            public AcademicYear Year { get; }
            public StudyPlan Plan { get; }
            public StudyPlanVersion Version { get; }

            public DateOnly Today => Core.Clock.UtcToday;

            public Env()
            {
                var now = StudentsTestEnv.Start;
                var today = new DateOnly(2026, 10, 12);

                Applicant = ResultAssert.Succeeded(Applicant.Create("Mona Ahmed Hassan", "mona@example.edu", "01012345678", new DateOnly(2008, 5, 1), today, now));
                Program = ResultAssert.Succeeded(AcademicProgram.Create(Guid.NewGuid(), "CS", "Computer Science", DegreeType.Bachelor, 4, 144, now));
                Year = ResultAssert.Succeeded(AcademicYear.Create("2026/2027", new DateOnly(2026, 9, 1), new DateOnly(2027, 8, 31), now));
                Plan = ResultAssert.Succeeded(StudyPlan.Create(Program.Id, "CS-PLAN", "Computer Science plan", null, now));
                Version = NewActiveVersion(Plan, new DateOnly(2026, 1, 1));

                Applicants.Items.Add(Applicant);
                Programs.Items.Add(Program);
                Years.Items.Add(Year);
                Plans.Items.Add(Plan);
                Versions.Items.Add(Version);

                Reader = new AuditRowReader(Core.Rbac.Audit.Entries);
                Handler = new AdmissionAcceptedStudentHandler(
                    Applications, Applicants, Programs, Years, Plans, Versions, People, Core.Students, Core.Admission, Core.Rbac.Uow, Core.Clock, Core.Rbac.Audit, Reader);
            }

            public static StudyPlanVersion NewActiveVersion(StudyPlan plan, DateOnly effectiveFrom)
            {
                var version = ResultAssert.Succeeded(StudyPlanVersion.Create(plan.Id, 1, effectiveFrom, StudentsTestEnv.Start));
                ResultAssert.Succeeded(version.AddCourse(Guid.NewGuid(), null, null, CourseRequirementType.Required, null, StudentsTestEnv.Start));
                ResultAssert.Succeeded(version.Activate(StudentsTestEnv.Start));

                return version;
            }

            public AdmissionApplicationAccepted Accepted(Guid? applicantId = null, Guid? programId = null, Guid? yearId = null)
                => new(Guid.NewGuid(), StudentsTestEnv.Start, Guid.NewGuid(), applicantId ?? Applicant.Id, programId ?? Program.Id, yearId ?? Year.Id, Guid.NewGuid());
        }

        // ---------- the name ----------

        [Theory]
        [InlineData("Mona Ahmed Hassan", "Mona", "Ahmed Hassan")]
        [InlineData("Mona", "Mona", "Mona")]
        [InlineData("  Mona    Ahmed  ", "Mona", "Ahmed")]
        [InlineData("", "", "")]
        [InlineData("   ", "", "")]
        public void A_full_name_is_split_into_first_and_last(string fullName, string first, string last)
        {
            Assert.Equal((first, last), AdmissionAcceptedStudentHandler.SplitName(fullName));
        }

        // ---------- the happy path ----------

        [Fact]
        public async Task An_accepted_applicant_becomes_a_person_a_student_on_the_active_plan_and_gets_an_account()
        {
            var env = new Env();
            var accepted = env.Accepted();

            var result = await env.Handler.HandleAsync(accepted);

            Assert.True(result.IsSuccess, result.Error?.Code);

            var person = Assert.Single(env.People.Items);
            Assert.Equal("Mona", person.FirstName);
            Assert.Equal("Ahmed Hassan", person.LastName);
            Assert.Equal(env.Applicant.DateOfBirth, person.DateOfBirth);
            Assert.Equal(env.Applicant.Email, person.Email);

            var student = Assert.Single(env.Core.Students.Items);
            Assert.Equal(person.Id, student.PersonProfileId);
            Assert.Equal("2026CS0001", student.StudentNumber);
            Assert.Equal(env.Program.Id, student.CurrentProgram!.AcademicProgramId);
            Assert.Equal(env.Version.Id, student.Profile!.CurrentStudyPlanVersionId);
            Assert.Equal(env.Year.Id, student.Profile.AdmissionAcademicYearId);
            Assert.Equal(env.Today, student.AdmissionDate);
            Assert.Equal(env.Today.AddYears(4), student.ExpectedGraduationDate);
            Assert.Equal(env.Core.Accounts.LastUserId, student.UserId);

            Assert.Equal(("2026CS0001", env.Applicant.Email), Assert.Single(env.Core.Accounts.Calls));
            Assert.Equal(env.Applicant.Email, Assert.Single(env.Core.Rbac.Emails.Messages).To);
            Assert.Equal((2026, "CS"), Assert.Single(env.Core.Numbers.Calls));

            var done = Assert.Single(env.Core.Rbac.Audit.Entries, e => e.Action == AuditActions.AdmissionStudentCreated);
            Assert.Null(done.ActorUserId);
            Assert.Equal(AdmissionAcceptedStudentHandler.EntityName, done.EntityName);
            Assert.Equal(accepted.ApplicationId.ToString(), done.EntityId);
            Assert.Contains($"student {student.Id}", done.NewValues);
            Assert.Contains("account created", done.NewValues);
            Assert.DoesNotContain(env.Core.Rbac.Audit.Entries, e => e.Action == AuditActions.AdmissionStudentFailed);
        }

        [Fact]
        public async Task A_second_delivery_of_the_same_event_changes_nothing()
        {
            var env = new Env();
            var accepted = env.Accepted();
            await env.Handler.HandleAsync(accepted);
            var audits = env.Core.Rbac.Audit.Entries.Count;
            var saves = env.Core.Rbac.Uow.SaveCalls;

            var again = await env.Handler.HandleAsync(accepted);

            Assert.True(again.IsSuccess);
            Assert.Single(env.People.Items);
            Assert.Single(env.Core.Students.Items);
            Assert.Single(env.Core.Numbers.Calls);
            Assert.Single(env.Core.Accounts.Calls);
            Assert.Single(env.Core.Rbac.Emails.Messages);
            Assert.Equal(audits, env.Core.Rbac.Audit.Entries.Count);
            Assert.Equal(saves, env.Core.Rbac.Uow.SaveCalls);
        }

        [Fact]
        public async Task The_failed_account_does_not_fail_the_admission_and_is_named_in_the_audit_row()
        {
            var env = new Env();
            env.Core.Accounts.FailWith = StudentErrors.AccountConflict;

            var result = await env.Handler.HandleAsync(env.Accepted());

            Assert.True(result.IsSuccess, result.Error?.Code);
            var student = Assert.Single(env.Core.Students.Items);
            Assert.Null(student.UserId);
            var done = Assert.Single(env.Core.Rbac.Audit.Entries, e => e.Action == AuditActions.AdmissionStudentCreated);
            Assert.Contains($"account {StudentErrors.AccountConflict.Code}", done.NewValues);
        }

        // ---------- an earlier half-finished try ----------

        [Fact]
        public async Task The_person_profile_of_an_earlier_try_is_reused()
        {
            var env = new Env();
            var earlier = ResultAssert.Succeeded(PersonProfile.Create("Mona", "Ahmed Hassan", env.Applicant.DateOfBirth, null, null, env.Applicant.Email, null, env.Today, StudentsTestEnv.Start));
            env.People.Items.Add(earlier);

            var result = await env.Handler.HandleAsync(env.Accepted());

            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Same(earlier, Assert.Single(env.People.Items));
            Assert.Equal(earlier.Id, Assert.Single(env.Core.Students.Items).PersonProfileId);
        }

        [Fact]
        public async Task A_student_of_an_earlier_try_is_not_created_again_only_the_missing_audit_row_is_written()
        {
            var env = new Env();
            var earlier = ResultAssert.Succeeded(PersonProfile.Create("Mona", "Ahmed Hassan", env.Applicant.DateOfBirth, null, null, env.Applicant.Email, null, env.Today, StudentsTestEnv.Start));
            env.People.Items.Add(earlier);
            var existing = ResultAssert.Succeeded(Student.Create(earlier.Id, "2026CS0007", env.Today, null, env.Year.Id, env.Program.Id, env.Version.Id, null, StudentsTestEnv.Start));
            env.Core.Students.Items.Add(existing);
            var accepted = env.Accepted();

            var result = await env.Handler.HandleAsync(accepted);

            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Same(existing, Assert.Single(env.Core.Students.Items));
            Assert.Empty(env.Core.Numbers.Calls);
            Assert.Empty(env.Core.Accounts.Calls);

            var done = Assert.Single(env.Core.Rbac.Audit.Entries, e => e.Action == AuditActions.AdmissionStudentCreated);
            Assert.Equal(accepted.ApplicationId.ToString(), done.EntityId);
            Assert.Contains("already existed", done.NewValues);
        }

        // ---------- permanent problems ----------

        [Fact]
        public async Task A_missing_applicant_program_or_year_is_recorded_and_returned()
        {
            var env = new Env();
            var events = new[]
            {
                env.Accepted(applicantId: Guid.NewGuid()),
                env.Accepted(programId: Guid.NewGuid()),
                env.Accepted(yearId: Guid.NewGuid())
            };

            foreach (var accepted in events)
            {
                var result = await env.Handler.HandleAsync(accepted);

                Assert.Equal("ADMISSION_REFERENCE_NOT_FOUND", result.Error?.Code);
                Assert.Contains(env.Core.Rbac.Audit.Entries, e => e.Action == AuditActions.AdmissionStudentFailed && e.EntityId == accepted.ApplicationId.ToString() && e.NewValues == "ADMISSION_REFERENCE_NOT_FOUND");
            }

            Assert.Empty(env.People.Items);
            Assert.Empty(env.Core.Students.Items);
            Assert.DoesNotContain(env.Core.Rbac.Audit.Entries, e => e.Action == AuditActions.AdmissionStudentCreated);
        }

        [Fact]
        public async Task A_program_without_an_active_plan_cannot_take_students()
        {
            var env = new Env();
            ResultAssert.Succeeded(env.Plan.Deactivate(hasActiveVersion: false, StudentsTestEnv.Start));

            var result = await env.Handler.HandleAsync(env.Accepted());

            Assert.Equal("ADMISSION_NO_ACTIVE_STUDY_PLAN", result.Error?.Code);
            Assert.Empty(env.People.Items);
            Assert.Empty(env.Core.Students.Items);
            Assert.Contains(env.Core.Rbac.Audit.Entries, e => e.Action == AuditActions.AdmissionStudentFailed && e.NewValues == "ADMISSION_NO_ACTIVE_STUDY_PLAN");
        }

        [Fact]
        public async Task A_plan_version_that_is_not_in_effect_yet_is_not_used()
        {
            var env = new Env();
            env.Versions.Items.Clear();
            env.Versions.Items.Add(Env.NewActiveVersion(env.Plan, new DateOnly(2027, 1, 1)));

            var result = await env.Handler.HandleAsync(env.Accepted());

            Assert.Equal("ADMISSION_NO_ACTIVE_STUDY_PLAN", result.Error?.Code);
            Assert.Empty(env.Core.Students.Items);
        }

        [Fact]
        public async Task A_draft_plan_version_is_not_used()
        {
            var env = new Env();
            env.Versions.Items.Clear();
            env.Versions.Items.Add(ResultAssert.Succeeded(StudyPlanVersion.Create(env.Plan.Id, 2, new DateOnly(2026, 1, 1), StudentsTestEnv.Start)));

            var result = await env.Handler.HandleAsync(env.Accepted());

            Assert.Equal("ADMISSION_NO_ACTIVE_STUDY_PLAN", result.Error?.Code);
            Assert.Empty(env.Core.Students.Items);
        }

        [Fact]
        public async Task When_the_admission_is_refused_the_reason_is_recorded_and_the_person_is_kept_for_the_next_try()
        {
            var env = new Env();
            var refusal = Error.BusinessRule("PROGRAM_NOT_ACTIVE", "The program is not active.");
            env.Core.Verifier.AdmissionError = refusal;
            var accepted = env.Accepted();

            var result = await env.Handler.HandleAsync(accepted);

            Assert.Equal(refusal.Code, result.Error?.Code);
            Assert.Empty(env.Core.Students.Items);
            Assert.Single(env.People.Items);
            Assert.Contains(env.Core.Rbac.Audit.Entries, e => e.Action == AuditActions.AdmissionStudentFailed && e.EntityId == accepted.ApplicationId.ToString() && e.NewValues == refusal.Code);
            Assert.DoesNotContain(env.Core.Rbac.Audit.Entries, e => e.Action == AuditActions.AdmissionStudentCreated);
        }

        [Fact]
        public async Task After_a_refusal_the_next_delivery_tries_again_and_succeeds_without_a_second_person()
        {
            var env = new Env();
            env.Core.Verifier.AdmissionError = Error.BusinessRule("PROGRAM_NOT_ACTIVE", "The program is not active.");
            var accepted = env.Accepted();
            await env.Handler.HandleAsync(accepted);
            env.Core.Verifier.AdmissionError = null;

            var retry = await env.Handler.HandleAsync(accepted);

            Assert.True(retry.IsSuccess, retry.Error?.Code);
            Assert.Single(env.People.Items);
            Assert.Single(env.Core.Students.Items);
            Assert.Single(env.Core.Rbac.Audit.Entries, e => e.Action == AuditActions.AdmissionStudentCreated);
        }

        // ---------- problems that may go away ----------

        [Fact]
        public async Task When_the_audit_log_cannot_be_read_nothing_is_done_and_the_event_is_retried()
        {
            var env = new Env();
            env.Reader.FailWith = AuditErrors.StorageUnavailable;

            var result = await env.Handler.HandleAsync(env.Accepted());

            Assert.Equal(AuditErrors.StorageUnavailable.Code, result.Error?.Code);
            Assert.Empty(env.People.Items);
            Assert.Empty(env.Core.Students.Items);
            Assert.Empty(env.Core.Rbac.Audit.Entries);
        }

        [Fact]
        public async Task When_the_person_cannot_be_saved_the_error_comes_back_and_no_student_is_made()
        {
            var env = new Env();
            env.Core.Rbac.Uow.FailWith = CommonErrors.DatabaseUpdateFailed;

            var result = await env.Handler.HandleAsync(env.Accepted());

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, result.Error?.Code);
            Assert.Empty(env.Core.Students.Items);
            Assert.Empty(env.Core.Accounts.Calls);
            Assert.DoesNotContain(env.Core.Rbac.Audit.Entries, e => e.Action == AuditActions.AdmissionStudentCreated);
        }

        // ---------- the event handler ----------

        [Fact]
        public async Task The_event_handler_passes_the_event_to_the_service()
        {
            var env = new Env();
            var handler = new AdmissionAcceptedHandler(env.Handler);

            var result = await handler.HandleAsync(env.Accepted());

            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Single(env.Core.Students.Items);
        }
    }
}
