using UniCore.Application.Common.Abstractions;
using UniCore.Application.Modules.Grading;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Grading;
using UniCore.Domain.Modules.Identity;

namespace UniCore.UnitTests.Modules.Grading
{
    public class GradeChangeHandlerTests
    {
        // ---------- requesting ----------

        [Fact]
        public async Task A_request_is_stored_starts_the_workflow_in_the_department_and_audits()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            var saves = env.Grading.Rbac.Uow.SaveCalls;

            var dto = await env.RequestOkAsync(p);

            Assert.Equal(GradeChangeRequestStatus.Pending, dto.Status);
            Assert.Equal(p.GradeId, dto.GradeId);
            Assert.Equal(p.Student.Id, dto.StudentId);
            Assert.Equal(p.Components.Final, dto.AssessmentComponentId);
            Assert.Equal(90m, dto.OldScore);
            Assert.Equal(100m, dto.NewScore);
            Assert.Equal(env.Workflows.LastInstanceId, dto.WorkflowInstanceId);

            var started = Assert.Single(env.Workflows.Started);
            Assert.Equal(GradeChangeHandler.WorkflowCode, started.DefinitionCode);
            Assert.Equal(GradeChangeHandler.ReferenceType, started.ReferenceType);
            Assert.Equal(dto.Id, started.ReferenceId);
            Assert.Equal(ScopeType.Department, started.ScopeType);
            Assert.Equal(GradingTestEnv.DepartmentId, started.ScopeId);

            Assert.Equal(2, env.Grading.Rbac.Uow.SaveCalls - saves);
            var entry = Assert.Single(env.Grading.Rbac.Audit.Entries, e => e.Action == GradeChangeAuditActions.Requested);
            Assert.Equal(dto.RequestedByUserId, entry.ActorUserId);
            Assert.StartsWith("Score=90", entry.OldValues);
            Assert.Contains("Score=100", entry.NewValues);
        }

        [Fact]
        public async Task The_grade_itself_does_not_change_until_the_workflow_completes()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();

            await env.RequestOkAsync(p);

            var grade = env.StoredGrade(p.GradeId);
            Assert.Equal(90m, grade.Percentage);
            Assert.Equal("A-", grade.Letter);
            Assert.Equal(90m, grade.Scores.Single(s => s.AssessmentComponentId == p.Components.Final).Score);
        }

        [Fact]
        public async Task A_signed_out_caller_is_unauthorized()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            env.SignOut();

            var result = await env.Handler.RequestAsync(new RequestGradeChangeCommand(p.GradeId, p.Components.Final, 100m, "reason"), GradeChangeTestEnv.Request);

            Assert.Equal(ErrorType.Unauthorized, result.Error?.ErrorType);
            Assert.Empty(env.Changes.Items);
        }

        [Fact]
        public async Task Without_the_request_permission_nothing_is_stored()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            env.AsReaderWithoutChangeRights(p.Section.SectionId);

            var result = await env.Handler.RequestAsync(new RequestGradeChangeCommand(p.GradeId, p.Components.Final, 100m, "reason"), GradeChangeTestEnv.Request);

            Assert.True(result.IsFailure);
            Assert.Empty(env.Changes.Items);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task A_teacher_of_another_section_cannot_ask()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            env.AsRequester(Guid.NewGuid());

            var result = await env.Handler.RequestAsync(new RequestGradeChangeCommand(p.GradeId, p.Components.Final, 100m, "reason"), GradeChangeTestEnv.Request);

            Assert.True(result.IsFailure);
            Assert.Empty(env.Changes.Items);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task A_missing_field_is_a_validation_error()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            env.AsRequester(p.Section.SectionId);

            var commands = new[]
            {
                new RequestGradeChangeCommand(null, p.Components.Final, 100m, "reason"),
                new RequestGradeChangeCommand(Guid.Empty, p.Components.Final, 100m, "reason"),
                new RequestGradeChangeCommand(p.GradeId, null, 100m, "reason"),
                new RequestGradeChangeCommand(p.GradeId, Guid.Empty, 100m, "reason"),
                new RequestGradeChangeCommand(p.GradeId, p.Components.Final, null, "reason")
            };

            foreach (var command in commands)
            {
                var result = await env.Handler.RequestAsync(command, GradeChangeTestEnv.Request);
                Assert.Equal(GradeChangeErrors.DataInvalid.Code, result.Error?.Code);
            }

            Assert.Empty(env.Changes.Items);
        }

        [Fact]
        public async Task An_unknown_grade_is_not_found()
        {
            var env = new GradeChangeTestEnv();
            await env.SeedPublishedAsync();
            env.AsRequester(Guid.NewGuid());

            var result = await env.Handler.RequestAsync(new RequestGradeChangeCommand(Guid.NewGuid(), Guid.NewGuid(), 100m, "reason"), GradeChangeTestEnv.Request);

            Assert.Equal(GradingErrors.NotFound.Code, result.Error?.Code);
        }

        [Fact]
        public async Task A_grade_that_is_still_in_the_workflow_is_changed_by_entering_scores_not_by_a_request()
        {
            var env = new GradeChangeTestEnv();
            var draft = await env.SeedDraftAsync();

            var result = await env.RequestAsync(draft);

            Assert.Equal(GradeChangeErrors.GradeNotFinal.Code, result.Error?.Code);
            Assert.Empty(env.Changes.Items);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task A_component_the_grade_does_not_have_is_refused()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            env.AsRequester(p.Section.SectionId);

            var result = await env.Handler.RequestAsync(new RequestGradeChangeCommand(p.GradeId, Guid.NewGuid(), 10m, "reason"), GradeChangeTestEnv.Request);

            Assert.Equal(GradingErrors.CorrectionInvalid.Code, result.Error?.Code);
            Assert.Empty(env.Changes.Items);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(100.5)]
        public async Task A_score_outside_the_component_range_is_refused_now_not_at_approval(double newScore)
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();

            var result = await env.RequestAsync(p, (decimal)newScore);

            Assert.Equal(GradingErrors.ScoreInvalid.Code, result.Error?.Code);
            Assert.Empty(env.Changes.Items);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task The_maximum_score_of_the_component_is_allowed()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();

            var dto = await env.RequestOkAsync(p, 100m);

            Assert.Equal(100m, dto.NewScore);
        }

        [Fact]
        public async Task Asking_for_the_current_score_is_refused()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();

            var result = await env.RequestAsync(p, 90m);

            Assert.Equal(GradeChangeErrors.NoChange.Code, result.Error?.Code);
            Assert.Empty(env.Changes.Items);
        }

        [Fact]
        public async Task A_blank_reason_is_refused_before_anything_is_stored()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();

            var result = await env.RequestAsync(p, 100m, "   ");

            Assert.Equal(GradeChangeErrors.DataInvalid.Code, result.Error?.Code);
            Assert.Empty(env.Changes.Items);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task A_second_request_for_the_same_grade_is_refused_while_the_first_is_pending()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            await env.RequestOkAsync(p);

            var again = await env.RequestAsync(p, 95m, "Another reason");

            Assert.Equal(GradeChangeErrors.AlreadyPending.Code, again.Error?.Code);
            Assert.Single(env.Changes.Items);
            Assert.Single(env.Workflows.Started);
        }

        [Fact]
        public async Task Losing_the_race_on_the_unique_index_is_reported_as_already_pending()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            env.Grading.Rbac.Uow.FailWith = CommonErrors.DuplicateResource;

            var result = await env.RequestAsync(p);

            Assert.Equal(GradeChangeErrors.AlreadyPending.Code, result.Error?.Code);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task A_database_failure_on_save_is_returned_and_no_workflow_starts()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            env.Grading.Rbac.Uow.FailWith = CommonErrors.DatabaseUpdateFailed;

            var result = await env.RequestAsync(p);

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, result.Error?.Code);
            Assert.Empty(env.Workflows.Started);
        }

        [Fact]
        public async Task When_the_workflow_cannot_start_the_request_is_cancelled_and_does_not_block_the_grade()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            env.Workflows.StartError = CommonErrors.DatabaseUpdateFailed;

            var failed = await env.RequestAsync(p);

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, failed.Error?.Code);
            Assert.Equal(GradeChangeRequestStatus.Cancelled, Assert.Single(env.Changes.Items).Status);
            Assert.DoesNotContain(env.Grading.Rbac.Audit.Entries, e => e.Action == GradeChangeAuditActions.Requested);

            env.Workflows.StartError = null;
            var retry = await env.RequestAsync(p);

            Assert.True(retry.IsSuccess, retry.Error?.Code);
            Assert.Equal(2, env.Changes.Items.Count);
        }

        // ---------- reading ----------

        [Fact]
        public async Task The_requester_and_the_approver_can_read_a_request_but_others_cannot()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            var dto = await env.RequestOkAsync(p);

            env.AsRequester(p.Section.SectionId);
            var requester = await env.Handler.GetAsync(dto.Id);
            env.AsApprover();
            var approver = await env.Handler.GetAsync(dto.Id);
            env.AsReaderWithoutChangeRights(p.Section.SectionId);
            var reader = await env.Handler.GetAsync(dto.Id);
            env.AsRequester(Guid.NewGuid());
            var otherSection = await env.Handler.GetAsync(dto.Id);

            Assert.True(requester.IsSuccess);
            Assert.True(approver.IsSuccess);
            Assert.True(reader.IsFailure);
            Assert.True(otherSection.IsFailure);
        }

        [Fact]
        public async Task An_unknown_request_is_not_found()
        {
            var env = new GradeChangeTestEnv();
            env.AsApprover();

            var result = await env.Handler.GetAsync(Guid.NewGuid());

            Assert.Equal(GradeChangeErrors.NotFound.Code, result.Error?.Code);
        }

        [Fact]
        public async Task The_requests_of_a_grade_are_listed_for_those_who_may_read_them()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            var dto = await env.RequestOkAsync(p);

            env.AsApprover();
            var list = await env.Handler.ListOfGradeAsync(p.GradeId);
            env.AsRequester(Guid.NewGuid());
            var other = await env.Handler.ListOfGradeAsync(p.GradeId);
            var unknown = await env.Handler.ListOfGradeAsync(Guid.NewGuid());

            Assert.Equal(dto.Id, Assert.Single(list.Value!).Id);
            Assert.True(other.IsFailure);
            Assert.Equal(GradingErrors.NotFound.Code, unknown.Error?.Code);
        }

        [Fact]
        public async Task Listing_needs_the_grades_read_permission()
        {
            var env = new GradeChangeTestEnv();
            var p = await env.SeedPublishedAsync();
            await env.RequestOkAsync(p);
            env.Grading.AsUser(Guid.NewGuid(), RoleNames.Instructor, [Permissions.GradeChanges.Request], new ScopeGrant(ScopeType.Section, p.Section.SectionId));

            var result = await env.Handler.ListOfGradeAsync(p.GradeId);

            Assert.True(result.IsFailure);
        }
    }
}
