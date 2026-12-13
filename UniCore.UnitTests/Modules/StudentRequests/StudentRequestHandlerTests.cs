using UniCore.Application.Modules.StudentRequests;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Registrations;
using UniCore.Domain.Modules.StudentRequests;

namespace UniCore.UnitTests.Modules.StudentRequests
{
    public class StudentRequestHandlerTests
    {
        private static SubmitLeaveCommand Leave(Guid studentId, DateOnly? start = null, DateOnly? back = null, string? reason = "Family matter")
            => new(studentId, start ?? new DateOnly(2026, 9, 10), back ?? new DateOnly(2027, 2, 1), reason);

        // ---------- withdrawal: submitting ----------

        [Fact]
        public async Task Submitting_a_withdrawal_stores_it_starts_the_workflow_and_audits()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            var saves = env.Reg.Rbac.Uow.SaveCalls;

            var dto = await env.SubmitWithdrawalOkAsync(student, registrationId, enrollmentId);

            Assert.Equal(AcademicRequestStatus.Pending, dto.Status);
            Assert.Equal(student.Id, dto.StudentId);
            Assert.Equal(enrollmentId, dto.EnrollmentId);
            Assert.Equal(student.UserId, dto.RequestedByUserId);
            Assert.Equal(env.Workflows.LastInstanceId, dto.WorkflowInstanceId);

            var started = Assert.Single(env.Workflows.Started);
            Assert.Equal(StudentRequestHandler.WithdrawalWorkflowCode, started.DefinitionCode);
            Assert.Equal(StudentRequestHandler.WithdrawalReferenceType, started.ReferenceType);
            Assert.Equal(dto.Id, started.ReferenceId);
            Assert.Equal(student.Id, started.SubjectStudentId);

            Assert.Equal(2, env.Reg.Rbac.Uow.SaveCalls - saves);
            var entry = Assert.Single(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.WithdrawalRequested);
            Assert.Equal(student.UserId, entry.ActorUserId);
            Assert.Equal(dto.Id.ToString(), entry.EntityId);
        }

        [Fact]
        public async Task The_enrollment_itself_is_not_touched_until_the_workflow_completes()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();

            await env.SubmitWithdrawalOkAsync(student, registrationId, enrollmentId);

            var enrollment = env.Reg.Registrations.Items.Single().Enrollments.Single(e => e.Id == enrollmentId);
            Assert.Equal(EnrollmentStatus.Registered, enrollment.Status);
        }

        [Fact]
        public async Task A_signed_out_caller_is_unauthorized()
        {
            var env = new StudentRequestsTestEnv();
            var (_, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            env.SignOut();

            var result = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "reason"), StudentRequestsTestEnv.Request);

            Assert.Equal(ErrorType.Unauthorized, result.Error?.ErrorType);
            Assert.Empty(env.Withdrawals.Items);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task Without_the_submit_permission_nothing_is_stored()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            env.AsUserWithoutSubmit(student);

            var result = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "reason"), StudentRequestsTestEnv.Request);

            Assert.True(result.IsFailure);
            Assert.Empty(env.Withdrawals.Items);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task Another_students_registration_looks_like_it_is_not_yours()
        {
            var env = new StudentRequestsTestEnv();
            var (_, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            env.AsStranger();

            var result = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "reason"), StudentRequestsTestEnv.Request);

            Assert.Equal(StudentRequestErrors.NotYourRequest.Code, result.Error?.Code);
            Assert.Empty(env.Withdrawals.Items);
            Assert.Empty(env.Workflows.Started);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task A_missing_id_is_a_validation_error(bool missingRegistration)
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            env.AsStudent(student);

            var command = missingRegistration
                ? new SubmitWithdrawalCommand(null, enrollmentId, "reason")
                : new SubmitWithdrawalCommand(registrationId, Guid.Empty, "reason");
            var result = await env.Handler.SubmitWithdrawalAsync(command, StudentRequestsTestEnv.Request);

            Assert.Equal(StudentRequestErrors.WithdrawalDataInvalid.Code, result.Error?.Code);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task An_unknown_registration_or_enrollment_is_not_found()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, _) = await env.SeedEnrolledAsync();
            env.AsStudent(student);

            var noRegistration = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(Guid.NewGuid(), Guid.NewGuid(), "reason"), StudentRequestsTestEnv.Request);
            var noEnrollment = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, Guid.NewGuid(), "reason"), StudentRequestsTestEnv.Request);

            Assert.Equal(RegistrationsErrors.RegistrationNotFound.Code, noRegistration.Error?.Code);
            Assert.Equal(RegistrationsErrors.EnrollmentNotFound.Code, noEnrollment.Error?.Code);
            Assert.Empty(env.Withdrawals.Items);
        }

        [Fact]
        public async Task A_blank_reason_is_refused_before_anything_is_stored()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            env.AsStudent(student);

            var result = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "  "), StudentRequestsTestEnv.Request);

            Assert.Equal(StudentRequestErrors.WithdrawalDataInvalid.Code, result.Error?.Code);
            Assert.Empty(env.Withdrawals.Items);
            Assert.Empty(env.Workflows.Started);
        }

        [Theory]
        [InlineData(2026, 9, 15)]
        [InlineData(2026, 9, 20)]
        [InlineData(2026, 11, 16)]
        public async Task Outside_the_withdrawal_window_the_request_is_refused(int year, int month, int day)
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            env.Reg.AcademicClock.Today = new DateOnly(year, month, day);
            env.AsStudent(student);

            var result = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "reason"), StudentRequestsTestEnv.Request);

            Assert.Equal(RegistrationsErrors.WithdrawalDeadlinePassed.Code, result.Error?.Code);
            Assert.Empty(env.Withdrawals.Items);
            Assert.Empty(env.Workflows.Started);
        }

        [Theory]
        [InlineData(2026, 9, 21)]
        [InlineData(2026, 11, 15)]
        public async Task On_the_edges_of_the_window_the_request_is_accepted(int year, int month, int day)
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            env.Reg.AcademicClock.Today = new DateOnly(year, month, day);

            var dto = await env.SubmitWithdrawalOkAsync(student, registrationId, enrollmentId);

            Assert.Equal(AcademicRequestStatus.Pending, dto.Status);
        }

        [Fact]
        public async Task An_enrollment_that_is_no_longer_registered_cannot_be_withdrawn()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            var registration = env.Reg.Registrations.Items.Single();
            Assert.True(registration.Withdraw(enrollmentId, env.Reg.Clock.UtcNow).IsSuccess);
            env.AsStudent(student);

            var result = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "reason"), StudentRequestsTestEnv.Request);

            Assert.Equal(RegistrationsErrors.EnrollmentInvalidState.Code, result.Error?.Code);
            Assert.Empty(env.Withdrawals.Items);
        }

        [Fact]
        public async Task A_student_who_is_not_active_cannot_ask()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            env.Reg.Suspend(student);
            env.AsStudent(student);

            var result = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "reason"), StudentRequestsTestEnv.Request);

            Assert.Equal(RegistrationsErrors.StudentInactive.Code, result.Error?.Code);
            Assert.Empty(env.Withdrawals.Items);
        }

        [Fact]
        public async Task A_second_request_for_the_same_enrollment_is_refused_while_the_first_is_pending()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            await env.SubmitWithdrawalOkAsync(student, registrationId, enrollmentId);

            var again = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "again"), StudentRequestsTestEnv.Request);

            Assert.Equal(StudentRequestErrors.WithdrawalAlreadyPending.Code, again.Error?.Code);
            Assert.Single(env.Withdrawals.Items);
            Assert.Single(env.Workflows.Started);
        }

        [Fact]
        public async Task The_unique_index_losing_a_race_is_reported_as_already_pending()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            env.AsStudent(student);
            env.Reg.Rbac.Uow.FailWith = CommonErrors.DuplicateResource;

            var result = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "reason"), StudentRequestsTestEnv.Request);

            Assert.Equal(StudentRequestErrors.WithdrawalAlreadyPending.Code, result.Error?.Code);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task A_database_failure_on_save_is_returned_and_no_workflow_starts()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            env.AsStudent(student);
            env.Reg.Rbac.Uow.FailWith = CommonErrors.DatabaseUpdateFailed;

            var result = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "reason"), StudentRequestsTestEnv.Request);

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, result.Error?.Code);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task When_the_workflow_cannot_start_the_request_is_cancelled_and_does_not_block_a_new_one()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            env.AsStudent(student);
            env.Workflows.StartError = CommonErrors.DatabaseUpdateFailed;

            var failed = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "reason"), StudentRequestsTestEnv.Request);

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, failed.Error?.Code);
            Assert.Equal(AcademicRequestStatus.Cancelled, Assert.Single(env.Withdrawals.Items).Status);
            Assert.DoesNotContain(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.WithdrawalRequested);

            env.Workflows.StartError = null;
            var retry = await env.Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, "reason"), StudentRequestsTestEnv.Request);

            Assert.True(retry.IsSuccess, retry.Error?.Code);
            Assert.Equal(2, env.Withdrawals.Items.Count);
        }

        // ---------- withdrawal: reading ----------

        [Fact]
        public async Task The_student_and_the_registrar_can_read_a_withdrawal_but_a_stranger_cannot()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            var dto = await env.SubmitWithdrawalOkAsync(student, registrationId, enrollmentId);

            var own = await env.Handler.GetWithdrawalAsync(dto.Id);
            env.AsStranger();
            var stranger = await env.Handler.GetWithdrawalAsync(dto.Id);
            env.Reg.AsRegistrar();
            var registrar = await env.Handler.GetWithdrawalAsync(dto.Id);
            env.SignOut();
            var anonymous = await env.Handler.GetWithdrawalAsync(dto.Id);

            Assert.True(own.IsSuccess);
            Assert.Equal(StudentRequestErrors.WithdrawalNotFound.Code, stranger.Error?.Code);
            Assert.True(registrar.IsSuccess);
            Assert.Equal(StudentRequestErrors.WithdrawalNotFound.Code, anonymous.Error?.Code);
        }

        [Fact]
        public async Task An_unknown_withdrawal_is_not_found()
        {
            var env = new StudentRequestsTestEnv();
            env.AsStranger();

            var result = await env.Handler.GetWithdrawalAsync(Guid.NewGuid());

            Assert.Equal(StudentRequestErrors.WithdrawalNotFound.Code, result.Error?.Code);
        }

        [Fact]
        public async Task My_withdrawals_lists_only_my_own()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            var first = await env.SubmitWithdrawalOkAsync(student, registrationId, enrollmentId);
            env.Reg.Clock.Advance(TimeSpan.FromDays(1));
            var firstStored = env.Withdrawals.Items.Single(w => w.Id == first.Id);
            Assert.True(firstStored.MarkCancelled(env.Reg.Clock.UtcNow).IsSuccess);
            var newer = await env.SubmitWithdrawalOkAsync(student, registrationId, enrollmentId, "Again");

            var mine = await env.Handler.MyWithdrawalsAsync();
            env.AsStranger();
            var theirs = await env.Handler.MyWithdrawalsAsync();

            Assert.Equal(new[] { newer.Id, first.Id }.Order(), mine.Value!.Select(w => w.Id).Order());
            Assert.Empty(theirs.Value!);
        }

        [Fact]
        public async Task My_lists_need_a_signed_in_user()
        {
            var env = new StudentRequestsTestEnv();
            env.SignOut();

            Assert.Equal(ErrorType.Unauthorized, (await env.Handler.MyWithdrawalsAsync()).Error?.ErrorType);
            Assert.Equal(ErrorType.Unauthorized, (await env.Handler.MyLeavesAsync()).Error?.ErrorType);
        }

        // ---------- leave: submitting ----------

        [Fact]
        public async Task Submitting_a_leave_stores_it_starts_the_workflow_and_audits()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();

            var dto = await env.SubmitLeaveOkAsync(student);

            Assert.Equal(AcademicRequestStatus.Pending, dto.Status);
            Assert.Equal(student.Id, dto.StudentId);
            Assert.Equal(new DateOnly(2026, 9, 10), dto.StartDate);
            Assert.Equal(env.Workflows.LastInstanceId, dto.WorkflowInstanceId);

            var started = Assert.Single(env.Workflows.Started);
            Assert.Equal(StudentRequestHandler.LeaveWorkflowCode, started.DefinitionCode);
            Assert.Equal(StudentRequestHandler.LeaveReferenceType, started.ReferenceType);
            Assert.Equal(dto.Id, started.ReferenceId);

            var entry = Assert.Single(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.LeaveRequested);
            Assert.Equal(student.UserId, entry.ActorUserId);
        }

        [Fact]
        public async Task A_leave_can_start_today_but_not_in_the_past()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            env.AsStudent(student);

            var today = await env.Handler.SubmitLeaveAsync(Leave(student.Id, start: new DateOnly(2026, 9, 2)), StudentRequestsTestEnv.Request);
            Assert.True(today.IsSuccess, today.Error?.Code);

            var other = env.Reg.SeedStudent();
            env.AsStudent(other);
            var past = await env.Handler.SubmitLeaveAsync(Leave(other.Id, start: new DateOnly(2026, 9, 1)), StudentRequestsTestEnv.Request);

            Assert.Equal(StudentRequestErrors.LeaveStartInPast.Code, past.Error?.Code);
        }

        [Fact]
        public async Task A_leave_must_return_after_it_starts()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            env.AsStudent(student);

            var result = await env.Handler.SubmitLeaveAsync(Leave(student.Id, start: new DateOnly(2026, 10, 1), back: new DateOnly(2026, 10, 1)), StudentRequestsTestEnv.Request);

            Assert.Equal(StudentRequestErrors.LeaveDataInvalid.Code, result.Error?.Code);
            Assert.Empty(env.Leaves.Items);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task A_leave_with_missing_fields_is_a_validation_error()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            env.AsStudent(student);

            var noStudent = await env.Handler.SubmitLeaveAsync(new SubmitLeaveCommand(null, new DateOnly(2026, 10, 1), new DateOnly(2027, 1, 1), "reason"), StudentRequestsTestEnv.Request);
            var noStart = await env.Handler.SubmitLeaveAsync(new SubmitLeaveCommand(student.Id, null, new DateOnly(2027, 1, 1), "reason"), StudentRequestsTestEnv.Request);
            var noReturn = await env.Handler.SubmitLeaveAsync(new SubmitLeaveCommand(student.Id, new DateOnly(2026, 10, 1), null, "reason"), StudentRequestsTestEnv.Request);
            var noReason = await env.Handler.SubmitLeaveAsync(Leave(student.Id, reason: null), StudentRequestsTestEnv.Request);

            Assert.All(new[] { noStudent, noStart, noReturn, noReason }, r => Assert.Equal(StudentRequestErrors.LeaveDataInvalid.Code, r.Error?.Code));
            Assert.Empty(env.Leaves.Items);
        }

        [Fact]
        public async Task A_leave_can_only_be_asked_for_your_own_record()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            env.AsStranger();

            var result = await env.Handler.SubmitLeaveAsync(Leave(student.Id), StudentRequestsTestEnv.Request);

            Assert.Equal(StudentRequestErrors.NotYourRequest.Code, result.Error?.Code);
            Assert.Empty(env.Leaves.Items);
        }

        [Fact]
        public async Task A_signed_out_caller_cannot_ask_for_a_leave()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            env.SignOut();

            var result = await env.Handler.SubmitLeaveAsync(Leave(student.Id), StudentRequestsTestEnv.Request);

            Assert.Equal(ErrorType.Unauthorized, result.Error?.ErrorType);
        }

        [Fact]
        public async Task A_student_who_is_not_active_cannot_ask_for_a_leave()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            env.Reg.Suspend(student);
            env.AsStudent(student);

            var result = await env.Handler.SubmitLeaveAsync(Leave(student.Id), StudentRequestsTestEnv.Request);

            Assert.Equal(RegistrationsErrors.StudentInactive.Code, result.Error?.Code);
            Assert.Empty(env.Leaves.Items);
        }

        [Fact]
        public async Task Only_one_leave_can_be_pending_per_student()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            await env.SubmitLeaveOkAsync(student);

            var again = await env.Handler.SubmitLeaveAsync(Leave(student.Id), StudentRequestsTestEnv.Request);

            Assert.Equal(StudentRequestErrors.LeaveAlreadyPending.Code, again.Error?.Code);
            Assert.Single(env.Leaves.Items);
        }

        [Fact]
        public async Task The_unique_index_losing_a_race_is_reported_as_a_pending_leave()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            env.AsStudent(student);
            env.Reg.Rbac.Uow.FailWith = CommonErrors.DuplicateResource;

            var result = await env.Handler.SubmitLeaveAsync(Leave(student.Id), StudentRequestsTestEnv.Request);

            Assert.Equal(StudentRequestErrors.LeaveAlreadyPending.Code, result.Error?.Code);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task When_the_workflow_cannot_start_the_leave_is_cancelled_and_a_new_one_is_possible()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            env.AsStudent(student);
            env.Workflows.StartError = CommonErrors.DatabaseUpdateFailed;

            var failed = await env.Handler.SubmitLeaveAsync(Leave(student.Id), StudentRequestsTestEnv.Request);

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, failed.Error?.Code);
            Assert.Equal(AcademicRequestStatus.Cancelled, Assert.Single(env.Leaves.Items).Status);

            env.Workflows.StartError = null;
            var retry = await env.Handler.SubmitLeaveAsync(Leave(student.Id), StudentRequestsTestEnv.Request);

            Assert.True(retry.IsSuccess, retry.Error?.Code);
        }

        // ---------- leave: reading ----------

        [Fact]
        public async Task The_student_and_the_registrar_can_read_a_leave_but_a_stranger_cannot()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            var dto = await env.SubmitLeaveOkAsync(student);

            var own = await env.Handler.GetLeaveAsync(dto.Id);
            env.AsStranger();
            var stranger = await env.Handler.GetLeaveAsync(dto.Id);
            env.Reg.AsRegistrar();
            var registrar = await env.Handler.GetLeaveAsync(dto.Id);

            Assert.True(own.IsSuccess);
            Assert.Equal(StudentRequestErrors.LeaveNotFound.Code, stranger.Error?.Code);
            Assert.True(registrar.IsSuccess);
            Assert.Equal(StudentRequestErrors.LeaveNotFound.Code, (await env.Handler.GetLeaveAsync(Guid.NewGuid())).Error?.Code);
        }

        [Fact]
        public async Task My_leaves_lists_only_my_own()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            var dto = await env.SubmitLeaveOkAsync(student);

            var mine = await env.Handler.MyLeavesAsync();
            env.AsStranger();
            var theirs = await env.Handler.MyLeavesAsync();

            Assert.Equal(dto.Id, Assert.Single(mine.Value!).Id);
            Assert.Empty(theirs.Value!);
        }
    }
}
