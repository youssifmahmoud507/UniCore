using UniCore.Application.Modules.StudentRequests;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Audit;
using UniCore.Domain.Modules.Registrations;
using UniCore.Domain.Modules.StudentRequests;
using UniCore.Domain.Modules.Students;

namespace UniCore.UnitTests.Modules.StudentRequests
{
    // What happens when the workflow of a withdrawal or leave ends. Events are delivered at least once, so every case
    // also checks that a second delivery changes nothing.
    public class StudentRequestWorkflowHandlerTests
    {
        private const string WithdrawalType = StudentRequestHandler.WithdrawalReferenceType;
        private const string LeaveType = StudentRequestHandler.LeaveReferenceType;

        private static async Task<(StudentRequestsTestEnv Env, Student Student, WithdrawalRequestDto Dto, Guid EnrollmentId)> PendingWithdrawalAsync()
        {
            var env = new StudentRequestsTestEnv();
            var (student, registrationId, enrollmentId) = await env.SeedEnrolledAsync();
            var dto = await env.SubmitWithdrawalOkAsync(student, registrationId, enrollmentId);

            return (env, student, dto, enrollmentId);
        }

        private static EnrollmentStatus EnrollmentStatusOf(StudentRequestsTestEnv env, Guid enrollmentId)
            => env.Reg.Registrations.Items.Single().Enrollments.Single(e => e.Id == enrollmentId).Status;

        // ---------- withdrawal completed ----------

        [Fact]
        public async Task A_completed_withdrawal_workflow_withdraws_the_enrollment_and_marks_the_request_applied()
        {
            var (env, student, dto, enrollmentId) = await PendingWithdrawalAsync();
            var (instance, lastApprover) = env.SeedApprovedInstance("WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value);

            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, "WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value, student.Id), default);

            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Equal(EnrollmentStatus.Withdrawn, EnrollmentStatusOf(env, enrollmentId));

            var stored = env.StoredWithdrawal(dto.Id);
            Assert.Equal(AcademicRequestStatus.Applied, stored.Status);
            Assert.Equal(lastApprover, stored.ApprovedByUserId);
            Assert.NotNull(stored.ResolvedAt);

            var entry = Assert.Single(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.WithdrawalApplied);
            Assert.Equal(lastApprover, entry.ActorUserId);
            Assert.Equal(dto.Id.ToString(), entry.EntityId);
            Assert.Contains(env.Reg.Rbac.Audit.Entries, e => e.Action == RegistrationsAuditActions.EnrollmentWithdrawn);
        }

        [Fact]
        public async Task A_second_delivery_of_the_completed_event_changes_nothing()
        {
            var (env, student, dto, _) = await PendingWithdrawalAsync();
            var (instance, _) = env.SeedApprovedInstance("WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value);
            var evt = env.Completed(instance.Id, "WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value, student.Id);
            await env.Reactions.CompletedAsync(evt, default);
            var audits = env.Reg.Rbac.Audit.Entries.Count;
            var saves = env.Reg.Rbac.Uow.SaveCalls;
            var resolvedAt = env.StoredWithdrawal(dto.Id).ResolvedAt;

            var again = await env.Reactions.CompletedAsync(evt, default);

            Assert.True(again.IsSuccess);
            Assert.Equal(audits, env.Reg.Rbac.Audit.Entries.Count);
            Assert.Equal(saves, env.Reg.Rbac.Uow.SaveCalls);
            Assert.Equal(resolvedAt, env.StoredWithdrawal(dto.Id).ResolvedAt);
        }

        [Fact]
        public async Task A_late_completed_event_does_not_apply_a_cancelled_request()
        {
            var (env, student, dto, enrollmentId) = await PendingWithdrawalAsync();
            await env.Reactions.CancelledAsync(env.Cancelled(WithdrawalType, dto.Id, student.UserId!.Value), default);
            var (instance, _) = env.SeedApprovedInstance("WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value);

            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, "WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value, student.Id), default);

            Assert.True(result.IsSuccess);
            Assert.Equal(AcademicRequestStatus.Cancelled, env.StoredWithdrawal(dto.Id).Status);
            Assert.Equal(EnrollmentStatus.Registered, EnrollmentStatusOf(env, enrollmentId));
        }

        [Fact]
        public async Task Without_any_approval_on_record_the_event_fails_and_the_request_stays_pending()
        {
            var (env, student, dto, enrollmentId) = await PendingWithdrawalAsync();

            var result = await env.Reactions.CompletedAsync(env.Completed(Guid.NewGuid(), "WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value, student.Id), default);

            Assert.Equal(StudentRequestErrors.WithdrawalNotFound.Code, result.Error?.Code);
            Assert.Equal(AcademicRequestStatus.Pending, env.StoredWithdrawal(dto.Id).Status);
            Assert.Equal(EnrollmentStatus.Registered, EnrollmentStatusOf(env, enrollmentId));
        }

        [Fact]
        public async Task A_refusal_that_will_repeat_marks_the_request_failed_and_finishes_the_event()
        {
            var (env, student, dto, enrollmentId) = await PendingWithdrawalAsync();
            var (instance, lastApprover) = env.SeedApprovedInstance("WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value);
            env.Reg.Suspend(student);

            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, "WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value, student.Id), default);

            Assert.True(result.IsSuccess, result.Error?.Code);
            var stored = env.StoredWithdrawal(dto.Id);
            Assert.Equal(AcademicRequestStatus.Failed, stored.Status);
            Assert.Equal(RegistrationsErrors.StudentInactive.Code, stored.FailureCode);
            Assert.Equal(EnrollmentStatus.Registered, EnrollmentStatusOf(env, enrollmentId));

            var entry = Assert.Single(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.WithdrawalFailed);
            Assert.Equal(lastApprover, entry.ActorUserId);
            Assert.Contains(RegistrationsErrors.StudentInactive.Code, entry.NewValues);
            Assert.DoesNotContain(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.WithdrawalApplied);
        }

        [Fact]
        public async Task A_failure_that_may_work_next_time_is_returned_so_the_event_is_retried()
        {
            var (env, student, dto, _) = await PendingWithdrawalAsync();
            var (instance, _) = env.SeedApprovedInstance("WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value);
            env.Reg.Rbac.Uow.FailWith = CommonErrors.DatabaseUpdateFailed;

            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, "WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value, student.Id), default);

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, result.Error?.Code);
            Assert.Equal(AcademicRequestStatus.Pending, env.StoredWithdrawal(dto.Id).Status);
            Assert.DoesNotContain(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.WithdrawalFailed);
        }

        [Fact]
        public async Task A_retry_after_the_enrollment_was_already_withdrawn_finishes_the_request_as_applied()
        {
            var (env, student, dto, enrollmentId) = await PendingWithdrawalAsync();
            var (instance, lastApprover) = env.SeedApprovedInstance("WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value);

            // First delivery: the enrollment was withdrawn and saved, then the second save (the request itself) did not happen.
            var first = await env.Reg.Handler.WithdrawApprovedAsync(env.StoredWithdrawal(dto.Id).RegistrationId, enrollmentId, lastApprover, StudentRequestsTestEnv.Request, default);
            Assert.True(first.IsSuccess, first.Error?.Code);
            Assert.Equal(AcademicRequestStatus.Pending, env.StoredWithdrawal(dto.Id).Status);

            // Redelivery of the same event.
            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, "WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value, student.Id), default);

            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Equal(AcademicRequestStatus.Applied, env.StoredWithdrawal(dto.Id).Status);
            Assert.Equal(EnrollmentStatus.Withdrawn, EnrollmentStatusOf(env, enrollmentId));
            Assert.Single(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.WithdrawalApplied);
            Assert.DoesNotContain(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.WithdrawalFailed);
        }

        // ---------- leave completed ----------

        [Fact]
        public async Task A_completed_leave_workflow_puts_the_student_on_leave_and_marks_the_request_applied()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            var dto = await env.SubmitLeaveOkAsync(student);
            var (instance, lastApprover) = env.SeedApprovedInstance("LEAVE_REQUEST", LeaveType, dto.Id, student.UserId!.Value);

            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, "LEAVE_REQUEST", LeaveType, dto.Id, student.UserId!.Value, student.Id), default);

            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Equal(StudentAcademicStatus.OnLeave, student.AcademicStatus);

            var stored = env.StoredLeave(dto.Id);
            Assert.Equal(AcademicRequestStatus.Applied, stored.Status);
            Assert.Equal(lastApprover, stored.ApprovedByUserId);

            var applied = Assert.Single(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.LeaveApplied);
            Assert.Equal(lastApprover, applied.ActorUserId);
            var changed = Assert.Single(env.Reg.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentStatusChanged);
            Assert.Equal(student.Id.ToString(), changed.EntityId);
            Assert.Equal(StudentAcademicStatus.Active.ToString(), changed.OldValues);
        }

        [Fact]
        public async Task A_second_delivery_of_a_completed_leave_does_not_change_the_student_again()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            var dto = await env.SubmitLeaveOkAsync(student);
            var (instance, _) = env.SeedApprovedInstance("LEAVE_REQUEST", LeaveType, dto.Id, student.UserId!.Value);
            var evt = env.Completed(instance.Id, "LEAVE_REQUEST", LeaveType, dto.Id, student.UserId!.Value, student.Id);
            await env.Reactions.CompletedAsync(evt, default);
            var audits = env.Reg.Rbac.Audit.Entries.Count;
            var history = student.StatusHistory.Count;

            var again = await env.Reactions.CompletedAsync(evt, default);

            Assert.True(again.IsSuccess);
            Assert.Equal(audits, env.Reg.Rbac.Audit.Entries.Count);
            Assert.Equal(history, student.StatusHistory.Count);
            Assert.Equal(AcademicRequestStatus.Applied, env.StoredLeave(dto.Id).Status);
        }

        [Fact]
        public async Task A_leave_for_a_student_who_no_longer_exists_is_marked_failed()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            var dto = await env.SubmitLeaveOkAsync(student);
            var (instance, _) = env.SeedApprovedInstance("LEAVE_REQUEST", LeaveType, dto.Id, student.UserId!.Value);
            env.Reg.Students.Items.Remove(student);

            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, "LEAVE_REQUEST", LeaveType, dto.Id, student.UserId!.Value, student.Id), default);

            Assert.True(result.IsSuccess, result.Error?.Code);
            var stored = env.StoredLeave(dto.Id);
            Assert.Equal(AcademicRequestStatus.Failed, stored.Status);
            Assert.Equal(StudentErrors.NotFound.Code, stored.FailureCode);
            Assert.Contains(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.LeaveFailed);
        }

        [Fact]
        public async Task A_leave_that_cannot_be_saved_yet_is_retried()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            var dto = await env.SubmitLeaveOkAsync(student);
            var (instance, _) = env.SeedApprovedInstance("LEAVE_REQUEST", LeaveType, dto.Id, student.UserId!.Value);
            env.Reg.Rbac.Uow.FailWith = CommonErrors.DatabaseUpdateFailed;

            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, "LEAVE_REQUEST", LeaveType, dto.Id, student.UserId!.Value, student.Id), default);

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, result.Error?.Code);
            Assert.Equal(AcademicRequestStatus.Pending, env.StoredLeave(dto.Id).Status);
        }

        [Fact]
        public async Task A_completed_leave_without_approvals_fails_and_stays_pending()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            var dto = await env.SubmitLeaveOkAsync(student);

            var result = await env.Reactions.CompletedAsync(env.Completed(Guid.NewGuid(), "LEAVE_REQUEST", LeaveType, dto.Id, student.UserId!.Value, student.Id), default);

            Assert.Equal(StudentRequestErrors.LeaveNotFound.Code, result.Error?.Code);
            Assert.Equal(AcademicRequestStatus.Pending, env.StoredLeave(dto.Id).Status);
            Assert.Equal(StudentAcademicStatus.Active, student.AcademicStatus);
        }

        // ---------- other workflows and unknown requests ----------

        [Fact]
        public async Task Events_of_other_workflows_are_ignored()
        {
            var (env, student, dto, enrollmentId) = await PendingWithdrawalAsync();
            var saves = env.Reg.Rbac.Uow.SaveCalls;

            var completed = await env.Reactions.CompletedAsync(env.Completed(Guid.NewGuid(), "CERTIFICATE_REQUEST", "CertificateRequest", dto.Id, student.UserId!.Value), default);
            var rejected = await env.Reactions.RejectedAsync(env.Rejected("CertificateRequest", dto.Id, Guid.NewGuid()), default);
            var cancelled = await env.Reactions.CancelledAsync(env.Cancelled("CertificateRequest", dto.Id, Guid.NewGuid()), default);

            Assert.True(completed.IsSuccess && rejected.IsSuccess && cancelled.IsSuccess);
            Assert.Equal(saves, env.Reg.Rbac.Uow.SaveCalls);
            Assert.Equal(AcademicRequestStatus.Pending, env.StoredWithdrawal(dto.Id).Status);
            Assert.Equal(EnrollmentStatus.Registered, EnrollmentStatusOf(env, enrollmentId));
        }

        [Fact]
        public async Task An_event_for_a_request_that_does_not_exist_is_done_without_error()
        {
            var env = new StudentRequestsTestEnv();
            var unknown = Guid.NewGuid();

            var results = new[]
            {
                await env.Reactions.CompletedAsync(env.Completed(Guid.NewGuid(), "WITHDRAWAL_REQUEST", WithdrawalType, unknown, Guid.NewGuid()), default),
                await env.Reactions.CompletedAsync(env.Completed(Guid.NewGuid(), "LEAVE_REQUEST", LeaveType, unknown, Guid.NewGuid()), default),
                await env.Reactions.RejectedAsync(env.Rejected(WithdrawalType, unknown, Guid.NewGuid()), default),
                await env.Reactions.RejectedAsync(env.Rejected(LeaveType, unknown, Guid.NewGuid()), default),
                await env.Reactions.CancelledAsync(env.Cancelled(WithdrawalType, unknown, Guid.NewGuid()), default),
                await env.Reactions.CancelledAsync(env.Cancelled(LeaveType, unknown, Guid.NewGuid()), default)
            };

            Assert.All(results, r => Assert.True(r.IsSuccess));
            Assert.Equal(0, env.Reg.Rbac.Uow.SaveCalls);
            Assert.Empty(env.Reg.Rbac.Audit.Entries);
        }

        // ---------- rejected ----------

        [Fact]
        public async Task A_rejected_withdrawal_is_closed_with_the_deciders_comment_and_the_enrollment_stays()
        {
            var (env, _, dto, enrollmentId) = await PendingWithdrawalAsync();
            var decider = Guid.NewGuid();

            var result = await env.Reactions.RejectedAsync(env.Rejected(WithdrawalType, dto.Id, decider, "Not allowed this late"), default);

            Assert.True(result.IsSuccess);
            Assert.Equal(AcademicRequestStatus.Rejected, env.StoredWithdrawal(dto.Id).Status);
            Assert.Equal(EnrollmentStatus.Registered, EnrollmentStatusOf(env, enrollmentId));

            var entry = Assert.Single(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.WithdrawalRejected);
            Assert.Equal(decider, entry.ActorUserId);
            Assert.Contains("Not allowed this late", entry.NewValues);
        }

        [Fact]
        public async Task A_rejected_leave_is_closed_and_the_student_stays_active()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            var dto = await env.SubmitLeaveOkAsync(student);
            var decider = Guid.NewGuid();

            var result = await env.Reactions.RejectedAsync(env.Rejected(LeaveType, dto.Id, decider), default);

            Assert.True(result.IsSuccess);
            Assert.Equal(AcademicRequestStatus.Rejected, env.StoredLeave(dto.Id).Status);
            Assert.Equal(StudentAcademicStatus.Active, student.AcademicStatus);
            Assert.Equal(decider, Assert.Single(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.LeaveRejected).ActorUserId);
        }

        [Fact]
        public async Task A_second_rejected_event_or_one_after_the_request_was_applied_changes_nothing()
        {
            var (env, student, dto, _) = await PendingWithdrawalAsync();
            var (instance, _) = env.SeedApprovedInstance("WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value);
            await env.Reactions.CompletedAsync(env.Completed(instance.Id, "WITHDRAWAL_REQUEST", WithdrawalType, dto.Id, student.UserId!.Value, student.Id), default);
            var audits = env.Reg.Rbac.Audit.Entries.Count;

            var late = await env.Reactions.RejectedAsync(env.Rejected(WithdrawalType, dto.Id, Guid.NewGuid()), default);

            Assert.True(late.IsSuccess);
            Assert.Equal(AcademicRequestStatus.Applied, env.StoredWithdrawal(dto.Id).Status);
            Assert.Equal(audits, env.Reg.Rbac.Audit.Entries.Count);
        }

        // ---------- cancelled ----------

        [Fact]
        public async Task A_cancelled_withdrawal_is_closed_and_the_next_request_is_possible()
        {
            var (env, student, dto, enrollmentId) = await PendingWithdrawalAsync();
            var canceller = student.UserId!.Value;

            var result = await env.Reactions.CancelledAsync(env.Cancelled(WithdrawalType, dto.Id, canceller), default);
            var again = await env.Reactions.CancelledAsync(env.Cancelled(WithdrawalType, dto.Id, canceller), default);

            Assert.True(result.IsSuccess && again.IsSuccess);
            Assert.Equal(AcademicRequestStatus.Cancelled, env.StoredWithdrawal(dto.Id).Status);
            Assert.Equal(canceller, Assert.Single(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.WithdrawalCancelled).ActorUserId);

            var next = await env.SubmitWithdrawalOkAsync(student, env.Reg.Registrations.Items.Single().Id, enrollmentId, "Changed my mind again");
            Assert.Equal(AcademicRequestStatus.Pending, next.Status);
        }

        [Fact]
        public async Task A_cancelled_leave_is_closed_and_a_new_leave_is_possible()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            var dto = await env.SubmitLeaveOkAsync(student);

            var result = await env.Reactions.CancelledAsync(env.Cancelled(LeaveType, dto.Id, student.UserId!.Value), default);

            Assert.True(result.IsSuccess);
            Assert.Equal(AcademicRequestStatus.Cancelled, env.StoredLeave(dto.Id).Status);
            Assert.Contains(env.Reg.Rbac.Audit.Entries, e => e.Action == StudentRequestAuditActions.LeaveCancelled);

            var next = await env.SubmitLeaveOkAsync(student, "Different reason");
            Assert.Equal(AcademicRequestStatus.Pending, next.Status);
        }

        // ---------- the event handlers ----------

        [Fact]
        public async Task The_three_event_handlers_pass_their_event_to_the_reactions()
        {
            var env = new StudentRequestsTestEnv();
            var student = env.Reg.SeedStudent();
            var rejectedLeave = await env.SubmitLeaveOkAsync(student);
            await env.Reactions.CancelledAsync(env.Cancelled(LeaveType, rejectedLeave.Id, student.UserId!.Value), default);

            var second = await env.SubmitLeaveOkAsync(student, "Second");
            var rejected = await new StudentRequestWorkflowRejectedHandler(env.Reactions).HandleAsync(env.Rejected(LeaveType, second.Id, Guid.NewGuid()));
            Assert.True(rejected.IsSuccess);
            Assert.Equal(AcademicRequestStatus.Rejected, env.StoredLeave(second.Id).Status);

            var third = await env.SubmitLeaveOkAsync(student, "Third");
            var cancelled = await new StudentRequestWorkflowCancelledHandler(env.Reactions).HandleAsync(env.Cancelled(LeaveType, third.Id, student.UserId!.Value));
            Assert.True(cancelled.IsSuccess);
            Assert.Equal(AcademicRequestStatus.Cancelled, env.StoredLeave(third.Id).Status);

            var fourth = await env.SubmitLeaveOkAsync(student, "Fourth");
            var (instance, _) = env.SeedApprovedInstance("LEAVE_REQUEST", LeaveType, fourth.Id, student.UserId!.Value);
            var completed = await new StudentRequestWorkflowCompletedHandler(env.Reactions).HandleAsync(env.Completed(instance.Id, "LEAVE_REQUEST", LeaveType, fourth.Id, student.UserId!.Value, student.Id));
            Assert.True(completed.IsSuccess);
            Assert.Equal(AcademicRequestStatus.Applied, env.StoredLeave(fourth.Id).Status);
        }
    }
}
