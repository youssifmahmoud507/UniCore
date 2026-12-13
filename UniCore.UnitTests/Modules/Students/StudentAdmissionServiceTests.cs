using UniCore.Application.Common.Abstractions;
using UniCore.Application.Modules.Students;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Audit;
using UniCore.Domain.Modules.Identity;
using UniCore.Domain.Modules.Students;

namespace UniCore.UnitTests.Modules.Students
{
    public class StudentAdmissionServiceTests
    {
        private static async Task<AdmissionOutcome> AdmitOkAsync(StudentsTestEnv env, AdmitStudentCommand command)
        {
            var result = await env.Admission.AdmitAsync(command, StudentsTestEnv.Request);
            Assert.True(result.IsSuccess, result.Error?.Code);

            return result.Value!;
        }

        // ---------- admitting ----------

        [Fact]
        public async Task An_admitted_student_gets_a_number_a_program_an_account_and_an_email()
        {
            var env = new StudentsTestEnv();
            var staff = env.AsStaff(Permissions.Students.Manage);
            var command = env.Command(email: "  mona@example.edu  ");

            var outcome = await AdmitOkAsync(env, command);

            var student = Assert.Single(env.Students.Items);
            Assert.Equal("2026CS0001", student.StudentNumber);
            Assert.Equal("2026CS0001", outcome.Student.Summary.StudentNumber);
            Assert.Equal(StudentAcademicStatus.Active, student.AcademicStatus);
            Assert.Equal(command.PersonProfileId, student.PersonProfileId);
            Assert.Equal(env.ProgramId, student.CurrentProgram!.AcademicProgramId);
            Assert.Equal(env.PlanVersionId, student.Profile!.CurrentStudyPlanVersionId);
            Assert.Contains(student.DomainEvents, e => e is StudentAdmitted { StudentNumber: "2026CS0001" });

            Assert.True(outcome.AccountProvisioned);
            Assert.Null(outcome.AccountErrorCode);
            Assert.Equal(env.Accounts.LastUserId, student.UserId);
            Assert.Equal(("2026CS0001", "mona@example.edu"), Assert.Single(env.Accounts.Calls));

            var message = Assert.Single(env.Rbac.Emails.Messages);
            Assert.Equal("mona@example.edu", message.To);
            Assert.Contains("2026CS0001", message.TextBody);

            Assert.Equal((2026, "CS"), Assert.Single(env.Numbers.Calls));
            var placement = Assert.Single(env.Verifier.Admissions);
            Assert.Equal(env.ProgramId, placement.AcademicProgramId);
            Assert.Equal(env.PlanVersionId, placement.StudyPlanVersionId);
            Assert.Equal(env.YearId, placement.AdmissionAcademicYearId);
            Assert.Equal(2026, placement.AdmissionYear);

            var created = Assert.Single(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentCreated);
            Assert.Equal(staff, created.ActorUserId);
            Assert.Equal(student.Id.ToString(), created.EntityId);
            Assert.Equal("2026CS0001", created.NewValues);
            Assert.Single(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentAccountCreated);
            Assert.Equal(2, env.Rbac.Uow.SaveCalls);
        }

        [Fact]
        public async Task Without_an_account_nothing_is_provisioned_and_no_email_goes_out()
        {
            var env = new StudentsTestEnv();
            env.AsStaff(Permissions.Students.Manage);

            var outcome = await AdmitOkAsync(env, env.Command(email: null, createAccount: false));

            Assert.False(outcome.AccountProvisioned);
            Assert.Null(outcome.AccountErrorCode);
            Assert.Null(Assert.Single(env.Students.Items).UserId);
            Assert.Empty(env.Accounts.Calls);
            Assert.Empty(env.Rbac.Emails.Messages);
            Assert.Equal(1, env.Rbac.Uow.SaveCalls);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("not-an-email")]
        public async Task An_account_needs_a_valid_email_and_no_number_is_spent_without_one(string? email)
        {
            var env = new StudentsTestEnv();

            var result = await env.Admission.AdmitAsync(env.Command(email: email), StudentsTestEnv.Request);

            Assert.Equal(IdentityErrors.UserEmailInvalid.Code, result.Error?.Code);
            Assert.Empty(env.Numbers.Calls);
            Assert.Empty(env.Verifier.Admissions);
            Assert.Empty(env.Students.Items);
        }

        [Fact]
        public async Task Invalid_student_data_is_rejected_before_a_number_is_spent()
        {
            var env = new StudentsTestEnv();
            var command = env.Command() with { AcademicProgramId = Guid.Empty };

            var result = await env.Admission.AdmitAsync(command, StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.DataInvalid.Code, result.Error?.Code);
            Assert.Empty(env.Numbers.Calls);
            Assert.Empty(env.Verifier.Admissions);
            Assert.Empty(env.Students.Items);
        }

        [Fact]
        public async Task A_graduation_date_before_the_admission_date_is_rejected()
        {
            var env = new StudentsTestEnv();
            var command = env.Command() with { ExpectedGraduationDate = new DateOnly(2026, 8, 1) };

            var result = await env.Admission.AdmitAsync(command, StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.DataInvalid.Code, result.Error?.Code);
            Assert.Empty(env.Numbers.Calls);
        }

        [Fact]
        public async Task A_person_who_is_already_a_student_is_a_conflict_and_no_number_is_spent()
        {
            var env = new StudentsTestEnv();
            var first = env.Command(createAccount: false, email: null);
            await AdmitOkAsync(env, first);
            var numbers = env.Numbers.Calls.Count;

            var again = await env.Admission.AdmitAsync(first, StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.AlreadyExists.Code, again.Error?.Code);
            Assert.Equal(numbers, env.Numbers.Calls.Count);
            Assert.Single(env.Students.Items);
        }

        [Fact]
        public async Task A_placement_the_academic_side_refuses_stops_the_admission()
        {
            var env = new StudentsTestEnv();
            var refusal = Error.BusinessRule("PROGRAM_NOT_ACTIVE", "The program is not active.");
            env.Verifier.AdmissionError = refusal;

            var result = await env.Admission.AdmitAsync(env.Command(), StudentsTestEnv.Request);

            Assert.Equal(refusal.Code, result.Error?.Code);
            Assert.Empty(env.Numbers.Calls);
            Assert.Empty(env.Students.Items);
            Assert.Empty(env.Accounts.Calls);
        }

        [Fact]
        public async Task A_student_number_that_cannot_be_generated_stops_the_admission()
        {
            var env = new StudentsTestEnv();
            env.Numbers.FailWith = StudentErrors.NumberGenerationFailed;

            var result = await env.Admission.AdmitAsync(env.Command(), StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.NumberGenerationFailed.Code, result.Error?.Code);
            Assert.Empty(env.Students.Items);
            Assert.Empty(env.Accounts.Calls);
            Assert.DoesNotContain(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentCreated);
        }

        [Fact]
        public async Task When_the_student_cannot_be_saved_there_is_no_audit_row_and_no_account()
        {
            var env = new StudentsTestEnv();
            env.Rbac.Uow.FailWith = CommonErrors.DatabaseUpdateFailed;

            var result = await env.Admission.AdmitAsync(env.Command(), StudentsTestEnv.Request);

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, result.Error?.Code);
            Assert.Empty(env.Rbac.Audit.Entries);
            Assert.Empty(env.Accounts.Calls);
            Assert.Empty(env.Rbac.Emails.Messages);
        }

        // ---------- the account ----------

        [Fact]
        public async Task A_failed_account_keeps_the_student_and_reports_the_reason()
        {
            var env = new StudentsTestEnv();
            env.AsStaff(Permissions.Students.Manage);
            env.Accounts.FailWith = StudentErrors.AccountConflict;

            var outcome = await AdmitOkAsync(env, env.Command());

            Assert.False(outcome.AccountProvisioned);
            Assert.Equal(StudentErrors.AccountConflict.Code, outcome.AccountErrorCode);
            Assert.Null(Assert.Single(env.Students.Items).UserId);
            Assert.Empty(env.Rbac.Emails.Messages);

            var failed = Assert.Single(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentAccountFailed);
            Assert.Equal(StudentErrors.AccountConflict.Code, failed.NewValues);
            Assert.DoesNotContain(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentAccountCreated);
        }

        [Fact]
        public async Task A_full_email_queue_is_audited_but_the_account_still_counts()
        {
            var env = new StudentsTestEnv();
            env.Rbac.Emails.Full = true;

            var outcome = await AdmitOkAsync(env, env.Command());

            Assert.True(outcome.AccountProvisioned);
            Assert.Empty(env.Rbac.Emails.Messages);
            Assert.Contains(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentAccountCreated);
            Assert.Contains(env.Rbac.Audit.Entries, e => e.Action == AuditActions.EmailEnqueueFailed);
        }

        [Fact]
        public async Task A_failed_account_can_be_provisioned_again_later()
        {
            var env = new StudentsTestEnv();
            env.Accounts.FailWith = StudentErrors.AccountConflict;
            await AdmitOkAsync(env, env.Command());
            var student = env.Students.Items.Single();
            env.Accounts.FailWith = null;

            var retry = await env.Admission.ProvisionAccountAsync(student, "mona@example.edu", StudentsTestEnv.Request);

            Assert.True(retry.IsSuccess, retry.Error?.Code);
            Assert.Equal(env.Accounts.LastUserId, student.UserId);
            Assert.Equal("mona@example.edu", Assert.Single(env.Rbac.Emails.Messages).To);
            Assert.Single(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentAccountCreated);
        }

        [Fact]
        public async Task A_student_with_an_account_is_not_provisioned_again()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent(userId: Guid.NewGuid());

            var result = await env.Admission.ProvisionAccountAsync(student, "mona@example.edu", StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.AccountAlreadyLinked.Code, result.Error?.Code);
            Assert.Empty(env.Accounts.Calls);
            Assert.Empty(env.Rbac.Emails.Messages);
        }

        [Theory]
        [InlineData("")]
        [InlineData("not-an-email")]
        public async Task Provisioning_needs_a_valid_email(string email)
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();

            var result = await env.Admission.ProvisionAccountAsync(student, email, StudentsTestEnv.Request);

            Assert.Equal(IdentityErrors.UserEmailInvalid.Code, result.Error?.Code);
            Assert.Empty(env.Accounts.Calls);
            Assert.Null(student.UserId);
        }

        [Fact]
        public async Task When_linking_cannot_be_saved_the_failure_is_audited_and_no_email_is_sent()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.Rbac.Uow.FailWith = CommonErrors.DatabaseUpdateFailed;

            var result = await env.Admission.ProvisionAccountAsync(student, "mona@example.edu", StudentsTestEnv.Request);

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, result.Error?.Code);
            Assert.Empty(env.Rbac.Emails.Messages);
            var failed = Assert.Single(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentAccountFailed);
            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, failed.NewValues);
        }
    }
}
