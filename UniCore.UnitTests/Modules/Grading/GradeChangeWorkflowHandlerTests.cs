using UniCore.Application.Modules.Grading;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Grading;

namespace UniCore.UnitTests.Modules.Grading
{
    // What happens when the GRADE_CHANGE workflow ends. Events are delivered at least once, so the cases also check that a
    // second delivery changes nothing.
    public class GradeChangeWorkflowHandlerTests
    {
        private static async Task<(GradeChangeTestEnv Env, GradeChangeTestEnv.Published Published, GradeChangeDto Change)> PendingAsync()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            var dto = await env.RequestOkAsync(p);

            return (env, p, dto);
        }

        // ---------- completed ----------

        [Fact]
        public async Task A_completed_workflow_corrects_the_grade_and_marks_the_request_applied()
        {
            var (env, p, dto) = await PendingAsync();
            var (instance, lastApprover) = env.SeedApprovedInstance(dto.Id, dto.RequestedByUserId);

            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, dto.Id), default);

            Assert.True(result.IsSuccess, result.Error?.Code);

            var grade = env.StoredGrade(p.GradeId);
            Assert.Equal(95m, grade.Percentage);
            Assert.Equal("A", grade.Letter);
            Assert.Equal(GradeStatus.Published, grade.Status);
            Assert.Equal(100m, grade.Scores.Single(s => s.AssessmentComponentId == p.Components.Final).Score);
            Assert.Contains(grade.DomainEvents, e => e is GradeCorrected { OldLetter: "A-", NewLetter: "A" });

            var stored = env.Stored(dto.Id);
            Assert.Equal(GradeChangeRequestStatus.Applied, stored.Status);
            Assert.Equal(lastApprover, stored.ApprovedByUserId);
            Assert.NotNull(stored.ResolvedAt);

            var applied = Assert.Single(env.Grading.Rbac.Audit.Entries, e => e.Action == GradeChangeAuditActions.Applied);
            Assert.Equal(lastApprover, applied.ActorUserId);
            Assert.Equal(dto.Id.ToString(), applied.EntityId);
            Assert.Contains(env.Grading.Rbac.Audit.Entries, e => e.Action == GradingAuditActions.Corrected && e.ActorUserId == lastApprover);
        }

        [Fact]
        public async Task A_second_delivery_of_the_completed_event_changes_nothing()
        {
            var (env, p, dto) = await PendingAsync();
            var (instance, _) = env.SeedApprovedInstance(dto.Id, dto.RequestedByUserId);
            var evt = env.Completed(instance.Id, dto.Id);
            await env.Reactions.CompletedAsync(evt, default);
            var audits = env.Grading.Rbac.Audit.Entries.Count;
            var saves = env.Grading.Rbac.Uow.SaveCalls;
            var corrections = env.StoredGrade(p.GradeId).DomainEvents.OfType<GradeCorrected>().Count();

            var again = await env.Reactions.CompletedAsync(evt, default);

            Assert.True(again.IsSuccess);
            Assert.Equal(audits, env.Grading.Rbac.Audit.Entries.Count);
            Assert.Equal(saves, env.Grading.Rbac.Uow.SaveCalls);
            Assert.Equal(corrections, env.StoredGrade(p.GradeId).DomainEvents.OfType<GradeCorrected>().Count());
        }

        [Fact]
        public async Task A_late_completed_event_does_not_apply_a_cancelled_request()
        {
            var (env, p, dto) = await PendingAsync();
            await env.Reactions.CancelledAsync(env.Cancelled(dto.Id, dto.RequestedByUserId), default);
            var (instance, _) = env.SeedApprovedInstance(dto.Id, dto.RequestedByUserId);

            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, dto.Id), default);

            Assert.True(result.IsSuccess);
            Assert.Equal(GradeChangeRequestStatus.Cancelled, env.Stored(dto.Id).Status);
            Assert.Equal(90m, env.StoredGrade(p.GradeId).Percentage);
        }

        [Fact]
        public async Task Without_any_approval_on_record_the_event_fails_and_the_request_stays_pending()
        {
            var (env, p, dto) = await PendingAsync();

            var result = await env.Reactions.CompletedAsync(env.Completed(Guid.NewGuid(), dto.Id), default);

            Assert.Equal(GradeChangeErrors.NotFound.Code, result.Error?.Code);
            Assert.Equal(GradeChangeRequestStatus.Pending, env.Stored(dto.Id).Status);
            Assert.Equal(90m, env.StoredGrade(p.GradeId).Percentage);
        }

        [Fact]
        public async Task A_correction_that_will_be_refused_again_marks_the_request_failed_and_finishes_the_event()
        {
            var (env, p, dto) = await PendingAsync();
            var (instance, lastApprover) = env.SeedApprovedInstance(dto.Id, dto.RequestedByUserId);
            env.Grading.Grades.Items.Remove(env.StoredGrade(p.GradeId));

            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, dto.Id), default);

            Assert.True(result.IsSuccess, result.Error?.Code);
            var stored = env.Stored(dto.Id);
            Assert.Equal(GradeChangeRequestStatus.Failed, stored.Status);
            Assert.Equal(GradingErrors.NotFound.Code, stored.FailureCode);

            var entry = Assert.Single(env.Grading.Rbac.Audit.Entries, e => e.Action == GradeChangeAuditActions.Failed);
            Assert.Equal(lastApprover, entry.ActorUserId);
            Assert.Contains(GradingErrors.NotFound.Code, entry.NewValues);
            Assert.DoesNotContain(env.Grading.Rbac.Audit.Entries, e => e.Action == GradeChangeAuditActions.Applied);
        }

        [Fact]
        public async Task A_failure_that_may_work_next_time_is_returned_so_the_event_is_retried()
        {
            var (env, _, dto) = await PendingAsync();
            var (instance, _) = env.SeedApprovedInstance(dto.Id, dto.RequestedByUserId);
            env.Grading.Rbac.Uow.FailWith = CommonErrors.DatabaseUpdateFailed;

            var result = await env.Reactions.CompletedAsync(env.Completed(instance.Id, dto.Id), default);

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, result.Error?.Code);
            Assert.Equal(GradeChangeRequestStatus.Pending, env.Stored(dto.Id).Status);
            Assert.DoesNotContain(env.Grading.Rbac.Audit.Entries, e => e.Action == GradeChangeAuditActions.Failed);
        }

        // ---------- other workflows and unknown requests ----------

        [Fact]
        public async Task Events_of_other_workflows_are_ignored()
        {
            var (env, p, dto) = await PendingAsync();
            var saves = env.Grading.Rbac.Uow.SaveCalls;

            var completed = await env.Reactions.CompletedAsync(env.Completed(Guid.NewGuid(), dto.Id, "CertificateRequest"), default);
            var rejected = await env.Reactions.RejectedAsync(env.Rejected(dto.Id, Guid.NewGuid(), "No", "CertificateRequest"), default);
            var cancelled = await env.Reactions.CancelledAsync(env.Cancelled(dto.Id, Guid.NewGuid(), "CertificateRequest"), default);

            Assert.True(completed.IsSuccess && rejected.IsSuccess && cancelled.IsSuccess);
            Assert.Equal(saves, env.Grading.Rbac.Uow.SaveCalls);
            Assert.Equal(GradeChangeRequestStatus.Pending, env.Stored(dto.Id).Status);
            Assert.Equal(90m, env.StoredGrade(p.GradeId).Percentage);
        }

        [Fact]
        public async Task An_event_for_a_request_that_does_not_exist_is_done_without_error()
        {
            var env = new GradeChangeTestEnv();
            var unknown = Guid.NewGuid();

            var results = new[]
            {
                await env.Reactions.CompletedAsync(env.Completed(Guid.NewGuid(), unknown), default),
                await env.Reactions.RejectedAsync(env.Rejected(unknown, Guid.NewGuid()), default),
                await env.Reactions.CancelledAsync(env.Cancelled(unknown, Guid.NewGuid()), default)
            };

            Assert.All(results, r => Assert.True(r.IsSuccess));
            Assert.Equal(0, env.Grading.Rbac.Uow.SaveCalls);
            Assert.Empty(env.Grading.Rbac.Audit.Entries);
        }

        // ---------- rejected ----------

        [Fact]
        public async Task A_rejected_request_is_closed_with_the_deciders_comment_and_the_grade_stays()
        {
            var (env, p, dto) = await PendingAsync();
            var decider = Guid.NewGuid();

            var result = await env.Reactions.RejectedAsync(env.Rejected(dto.Id, decider, "The paper was marked correctly"), default);

            Assert.True(result.IsSuccess);
            Assert.Equal(GradeChangeRequestStatus.Rejected, env.Stored(dto.Id).Status);
            Assert.Equal(90m, env.StoredGrade(p.GradeId).Percentage);

            var entry = Assert.Single(env.Grading.Rbac.Audit.Entries, e => e.Action == GradeChangeAuditActions.Rejected);
            Assert.Equal(decider, entry.ActorUserId);
            Assert.Contains("The paper was marked correctly", entry.NewValues);
        }

        [Fact]
        public async Task A_rejected_event_after_the_request_was_applied_changes_nothing()
        {
            var (env, _, dto) = await PendingAsync();
            var (instance, _) = env.SeedApprovedInstance(dto.Id, dto.RequestedByUserId);
            await env.Reactions.CompletedAsync(env.Completed(instance.Id, dto.Id), default);
            var audits = env.Grading.Rbac.Audit.Entries.Count;

            var late = await env.Reactions.RejectedAsync(env.Rejected(dto.Id, Guid.NewGuid()), default);

            Assert.True(late.IsSuccess);
            Assert.Equal(GradeChangeRequestStatus.Applied, env.Stored(dto.Id).Status);
            Assert.Equal(audits, env.Grading.Rbac.Audit.Entries.Count);
        }

        // ---------- cancelled ----------

        [Fact]
        public async Task A_cancelled_request_is_closed_and_the_grade_can_be_asked_about_again()
        {
            var (env, p, dto) = await PendingAsync();
            var canceller = dto.RequestedByUserId;

            var first = await env.Reactions.CancelledAsync(env.Cancelled(dto.Id, canceller), default);
            var second = await env.Reactions.CancelledAsync(env.Cancelled(dto.Id, canceller), default);

            Assert.True(first.IsSuccess && second.IsSuccess);
            Assert.Equal(GradeChangeRequestStatus.Cancelled, env.Stored(dto.Id).Status);
            Assert.Equal(canceller, Assert.Single(env.Grading.Rbac.Audit.Entries, e => e.Action == GradeChangeAuditActions.Cancelled).ActorUserId);

            var next = await env.RequestOkAsync(p, 95m, "A new reason");
            Assert.Equal(GradeChangeRequestStatus.Pending, next.Status);
        }

        // ---------- the event handlers ----------

        [Fact]
        public async Task The_three_event_handlers_pass_their_event_to_the_reactions()
        {
            var (env, p, first) = await PendingAsync();
            var rejected = await new GradeChangeWorkflowRejectedHandler(env.Reactions).HandleAsync(env.Rejected(first.Id, Guid.NewGuid()));
            Assert.True(rejected.IsSuccess);
            Assert.Equal(GradeChangeRequestStatus.Rejected, env.Stored(first.Id).Status);

            var second = await env.RequestOkAsync(p, 95m, "Second");
            var cancelled = await new GradeChangeWorkflowCancelledHandler(env.Reactions).HandleAsync(env.Cancelled(second.Id, second.RequestedByUserId));
            Assert.True(cancelled.IsSuccess);
            Assert.Equal(GradeChangeRequestStatus.Cancelled, env.Stored(second.Id).Status);

            var third = await env.RequestOkAsync(p, 100m, "Third");
            var (instance, _) = env.SeedApprovedInstance(third.Id, third.RequestedByUserId);
            var completed = await new GradeChangeWorkflowCompletedHandler(env.Reactions).HandleAsync(env.Completed(instance.Id, third.Id));
            Assert.True(completed.IsSuccess);
            Assert.Equal(GradeChangeRequestStatus.Applied, env.Stored(third.Id).Status);
            Assert.Equal(95m, env.StoredGrade(p.GradeId).Percentage);
        }
    }
}
