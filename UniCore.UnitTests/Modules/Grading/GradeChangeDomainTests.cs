using UniCore.Domain.Modules.Grading;
using UniCore.UnitTests.Common;

namespace UniCore.UnitTests.Modules.Grading
{
    public class GradeChangeDomainTests
    {
        private static readonly DateTimeOffset Now = new(2027, 2, 10, 9, 0, 0, TimeSpan.Zero);

        private static GradeChangeRequest New(decimal oldScore = 90m, decimal newScore = 100m, string? reason = "  Re-marked  ")
            => ResultAssert.Succeeded(GradeChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), oldScore, newScore, reason, Guid.NewGuid(), Now));

        // ---------- creating ----------

        [Fact]
        public void A_request_starts_pending_with_both_scores_and_a_trimmed_reason()
        {
            var change = New();

            Assert.Equal(GradeChangeRequestStatus.Pending, change.Status);
            Assert.Equal(90m, change.OldScore);
            Assert.Equal(100m, change.NewScore);
            Assert.Equal("Re-marked", change.Reason);
            Assert.Equal(Now, change.RequestedAt);
            Assert.Null(change.WorkflowInstanceId);
            Assert.Null(change.ApprovedByUserId);
            Assert.Null(change.ResolvedAt);
            Assert.Null(change.FailureCode);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        public void Every_id_is_required(int emptyIndex)
        {
            var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
            ids[emptyIndex] = Guid.Empty;

            var result = GradeChangeRequest.Create(ids[0], ids[1], ids[2], ids[3], 50m, 60m, "reason", ids[4], Now);

            Assert.Equal(GradeChangeErrors.DataInvalid.Code, result.Error?.Code);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void A_reason_is_required(string? reason)
        {
            var result = GradeChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 50m, 60m, reason, Guid.NewGuid(), Now);

            Assert.Equal(GradeChangeErrors.DataInvalid.Code, result.Error?.Code);
        }

        [Fact]
        public void A_reason_of_500_characters_is_allowed_and_501_is_not()
        {
            Assert.True(GradeChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 50m, 60m, new string('a', 500), Guid.NewGuid(), Now).IsSuccess);
            Assert.True(GradeChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 50m, 60m, new string('a', 501), Guid.NewGuid(), Now).IsFailure);
        }

        [Theory]
        [InlineData(-0.01)]
        [InlineData(1000.01)]
        public void The_new_score_must_be_between_0_and_1000(double newScore)
        {
            var result = GradeChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 50m, (decimal)newScore, "reason", Guid.NewGuid(), Now);

            Assert.Equal(GradeChangeErrors.DataInvalid.Code, result.Error?.Code);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1000)]
        public void The_limits_themselves_are_allowed(int newScore)
        {
            var result = GradeChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 50m, newScore, "reason", Guid.NewGuid(), Now);

            Assert.True(result.IsSuccess);
        }

        [Fact]
        public void Asking_for_the_score_the_grade_already_has_is_refused()
        {
            var result = GradeChangeRequest.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 75.5m, 75.5m, "reason", Guid.NewGuid(), Now);

            Assert.Equal(GradeChangeErrors.NoChange.Code, result.Error?.Code);
        }

        // ---------- the workflow ----------

        [Fact]
        public void A_workflow_can_be_attached_once()
        {
            var change = New();
            var instanceId = Guid.NewGuid();

            ResultAssert.Succeeded(change.AttachWorkflow(instanceId));

            Assert.Equal(instanceId, change.WorkflowInstanceId);
            Assert.Equal(GradeChangeErrors.InvalidState.Code, change.AttachWorkflow(Guid.NewGuid()).Error?.Code);
            Assert.Equal(instanceId, change.WorkflowInstanceId);
        }

        [Fact]
        public void An_empty_workflow_id_is_refused()
        {
            var change = New();

            Assert.Equal(GradeChangeErrors.InvalidState.Code, change.AttachWorkflow(Guid.Empty).Error?.Code);
            Assert.Null(change.WorkflowInstanceId);
        }

        [Fact]
        public void A_workflow_cannot_be_attached_to_a_resolved_request()
        {
            var change = New();
            ResultAssert.Succeeded(change.MarkCancelled(Now));

            Assert.Equal(GradeChangeErrors.InvalidState.Code, change.AttachWorkflow(Guid.NewGuid()).Error?.Code);
        }

        // ---------- resolving ----------

        [Fact]
        public void Applying_records_the_approver_and_the_time()
        {
            var change = New();
            var approver = Guid.NewGuid();

            ResultAssert.Succeeded(change.MarkApplied(approver, Now.AddDays(1)));

            Assert.Equal(GradeChangeRequestStatus.Applied, change.Status);
            Assert.Equal(approver, change.ApprovedByUserId);
            Assert.Equal(Now.AddDays(1), change.ResolvedAt);
            Assert.Null(change.FailureCode);
        }

        [Fact]
        public void Rejecting_and_cancelling_record_no_approver()
        {
            var rejected = New();
            var cancelled = New();

            ResultAssert.Succeeded(rejected.MarkRejected(Now));
            ResultAssert.Succeeded(cancelled.MarkCancelled(Now));

            Assert.Equal(GradeChangeRequestStatus.Rejected, rejected.Status);
            Assert.Equal(GradeChangeRequestStatus.Cancelled, cancelled.Status);
            Assert.Null(rejected.ApprovedByUserId);
            Assert.Null(cancelled.ApprovedByUserId);
            Assert.NotNull(rejected.ResolvedAt);
            Assert.NotNull(cancelled.ResolvedAt);
        }

        [Fact]
        public void Failing_keeps_the_failure_code_and_cuts_a_long_one()
        {
            var failed = New();
            var longCode = New();

            ResultAssert.Succeeded(failed.MarkFailed("GRADE_NOT_FOUND", Now));
            ResultAssert.Succeeded(longCode.MarkFailed(new string('X', 250), Now));

            Assert.Equal(GradeChangeRequestStatus.Failed, failed.Status);
            Assert.Equal("GRADE_NOT_FOUND", failed.FailureCode);
            Assert.Equal(GradeChangeRequest.MaxFailureCodeLength, longCode.FailureCode!.Length);
        }

        [Fact]
        public void A_resolved_request_never_changes_again()
        {
            var change = New();
            var approver = Guid.NewGuid();
            ResultAssert.Succeeded(change.MarkApplied(approver, Now));

            Assert.Equal(GradeChangeErrors.InvalidState.Code, change.MarkRejected(Now.AddDays(1)).Error?.Code);
            Assert.Equal(GradeChangeErrors.InvalidState.Code, change.MarkCancelled(Now.AddDays(1)).Error?.Code);
            Assert.Equal(GradeChangeErrors.InvalidState.Code, change.MarkFailed("X", Now.AddDays(1)).Error?.Code);
            Assert.Equal(GradeChangeErrors.InvalidState.Code, change.MarkApplied(Guid.NewGuid(), Now.AddDays(1)).Error?.Code);

            Assert.Equal(GradeChangeRequestStatus.Applied, change.Status);
            Assert.Equal(approver, change.ApprovedByUserId);
            Assert.Equal(Now, change.ResolvedAt);
            Assert.Null(change.FailureCode);
        }
    }
}
