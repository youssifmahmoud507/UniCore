using UniCore.Domain.Modules.StudentRequests;
using UniCore.UnitTests.Common;

namespace UniCore.UnitTests.Modules.StudentRequests
{
    public class StudentRequestDomainTests
    {
        private static readonly DateTimeOffset Now = new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);
        private static readonly DateOnly Start = new(2026, 11, 1);

        private static WithdrawalRequest NewWithdrawal(string? reason = "  Too heavy a load  ")
            => ResultAssert.Succeeded(WithdrawalRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), reason, Guid.NewGuid(), Now));

        private static LeaveRequest NewLeave(DateOnly? back = null)
            => ResultAssert.Succeeded(LeaveRequest.Create(Guid.NewGuid(), Start, back ?? Start.AddMonths(3), "Family matter", Guid.NewGuid(), Now));

        // ---------- creating ----------

        [Fact]
        public void A_withdrawal_starts_pending_with_a_trimmed_reason()
        {
            var withdrawal = NewWithdrawal();

            Assert.Equal(AcademicRequestStatus.Pending, withdrawal.Status);
            Assert.Equal("Too heavy a load", withdrawal.Reason);
            Assert.Equal(Now, withdrawal.RequestedAt);
            Assert.Null(withdrawal.WorkflowInstanceId);
            Assert.Null(withdrawal.ApprovedByUserId);
            Assert.Null(withdrawal.ResolvedAt);
            Assert.Null(withdrawal.FailureCode);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void A_withdrawal_needs_a_reason(string? reason)
        {
            var result = WithdrawalRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), reason, Guid.NewGuid(), Now);

            Assert.Equal(StudentRequestErrors.WithdrawalDataInvalid.Code, result.Error?.Code);
        }

        [Fact]
        public void A_reason_of_500_characters_is_allowed_and_501_is_not()
        {
            Assert.True(WithdrawalRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new string('a', 500), Guid.NewGuid(), Now).IsSuccess);
            Assert.True(WithdrawalRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), new string('a', 501), Guid.NewGuid(), Now).IsFailure);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void A_withdrawal_needs_every_id(int emptyIndex)
        {
            var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
            ids[emptyIndex] = Guid.Empty;

            var result = WithdrawalRequest.Create(ids[0], ids[1], ids[2], ids[3], "reason", ids[4], Now);

            Assert.Equal(StudentRequestErrors.WithdrawalDataInvalid.Code, result.Error?.Code);
        }

        [Fact]
        public void A_leave_starts_pending_with_its_dates()
        {
            var leave = NewLeave();

            Assert.Equal(AcademicRequestStatus.Pending, leave.Status);
            Assert.Equal(Start, leave.StartDate);
            Assert.Equal(Start.AddMonths(3), leave.ExpectedReturnDate);
            Assert.Equal("Family matter", leave.Reason);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void A_leave_must_return_after_it_starts(int daysAfterStart)
        {
            var result = LeaveRequest.Create(Guid.NewGuid(), Start, Start.AddDays(daysAfterStart), "reason", Guid.NewGuid(), Now);

            Assert.Equal(StudentRequestErrors.LeaveDataInvalid.Code, result.Error?.Code);
        }

        [Fact]
        public void A_leave_needs_a_student_a_requester_and_a_reason()
        {
            Assert.True(LeaveRequest.Create(Guid.Empty, Start, Start.AddDays(30), "reason", Guid.NewGuid(), Now).IsFailure);
            Assert.True(LeaveRequest.Create(Guid.NewGuid(), Start, Start.AddDays(30), "reason", Guid.Empty, Now).IsFailure);
            Assert.True(LeaveRequest.Create(Guid.NewGuid(), Start, Start.AddDays(30), " ", Guid.NewGuid(), Now).IsFailure);
        }

        // ---------- the workflow ----------

        [Fact]
        public void A_workflow_can_be_attached_once()
        {
            var withdrawal = NewWithdrawal();
            var instanceId = Guid.NewGuid();

            ResultAssert.Succeeded(withdrawal.AttachWorkflow(instanceId));

            Assert.Equal(instanceId, withdrawal.WorkflowInstanceId);
            Assert.Equal(StudentRequestErrors.InvalidState.Code, withdrawal.AttachWorkflow(Guid.NewGuid()).Error?.Code);
            Assert.Equal(instanceId, withdrawal.WorkflowInstanceId);
        }

        [Fact]
        public void An_empty_workflow_id_is_refused()
        {
            var withdrawal = NewWithdrawal();

            Assert.Equal(StudentRequestErrors.InvalidState.Code, withdrawal.AttachWorkflow(Guid.Empty).Error?.Code);
            Assert.Null(withdrawal.WorkflowInstanceId);
        }

        [Fact]
        public void A_workflow_cannot_be_attached_to_a_resolved_request()
        {
            var leave = NewLeave();
            ResultAssert.Succeeded(leave.MarkCancelled(Now));

            Assert.Equal(StudentRequestErrors.InvalidState.Code, leave.AttachWorkflow(Guid.NewGuid()).Error?.Code);
        }

        // ---------- resolving ----------

        [Fact]
        public void Applying_records_the_approver_and_the_time()
        {
            var withdrawal = NewWithdrawal();
            var approver = Guid.NewGuid();

            ResultAssert.Succeeded(withdrawal.MarkApplied(approver, Now.AddDays(1)));

            Assert.Equal(AcademicRequestStatus.Applied, withdrawal.Status);
            Assert.Equal(approver, withdrawal.ApprovedByUserId);
            Assert.Equal(Now.AddDays(1), withdrawal.ResolvedAt);
            Assert.Null(withdrawal.FailureCode);
        }

        [Fact]
        public void Rejecting_and_cancelling_record_no_approver()
        {
            var rejected = NewWithdrawal();
            var cancelled = NewLeave();

            ResultAssert.Succeeded(rejected.MarkRejected(Now));
            ResultAssert.Succeeded(cancelled.MarkCancelled(Now));

            Assert.Equal(AcademicRequestStatus.Rejected, rejected.Status);
            Assert.Equal(AcademicRequestStatus.Cancelled, cancelled.Status);
            Assert.Null(rejected.ApprovedByUserId);
            Assert.Null(cancelled.ApprovedByUserId);
            Assert.NotNull(rejected.ResolvedAt);
            Assert.NotNull(cancelled.ResolvedAt);
        }

        [Fact]
        public void Failing_keeps_the_failure_code()
        {
            var leave = NewLeave();

            ResultAssert.Succeeded(leave.MarkFailed("STUDENT_STATUS_TRANSITION_INVALID", Now));

            Assert.Equal(AcademicRequestStatus.Failed, leave.Status);
            Assert.Equal("STUDENT_STATUS_TRANSITION_INVALID", leave.FailureCode);
            Assert.Null(leave.ApprovedByUserId);
        }

        [Fact]
        public void A_long_failure_code_is_cut_to_100_characters()
        {
            var withdrawal = NewWithdrawal();

            ResultAssert.Succeeded(withdrawal.MarkFailed(new string('X', 250), Now));

            Assert.Equal(StudentRequest.MaxFailureCodeLength, withdrawal.FailureCode!.Length);
        }

        [Fact]
        public void A_resolved_request_never_changes_again()
        {
            var withdrawal = NewWithdrawal();
            var approver = Guid.NewGuid();
            ResultAssert.Succeeded(withdrawal.MarkApplied(approver, Now));

            Assert.Equal(StudentRequestErrors.InvalidState.Code, withdrawal.MarkRejected(Now.AddDays(1)).Error?.Code);
            Assert.Equal(StudentRequestErrors.InvalidState.Code, withdrawal.MarkCancelled(Now.AddDays(1)).Error?.Code);
            Assert.Equal(StudentRequestErrors.InvalidState.Code, withdrawal.MarkFailed("X", Now.AddDays(1)).Error?.Code);
            Assert.Equal(StudentRequestErrors.InvalidState.Code, withdrawal.MarkApplied(Guid.NewGuid(), Now.AddDays(1)).Error?.Code);

            Assert.Equal(AcademicRequestStatus.Applied, withdrawal.Status);
            Assert.Equal(approver, withdrawal.ApprovedByUserId);
            Assert.Equal(Now, withdrawal.ResolvedAt);
            Assert.Null(withdrawal.FailureCode);
        }
    }
}
