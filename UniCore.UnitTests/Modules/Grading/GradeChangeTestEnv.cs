using UniCore.Application.Common.Abstractions;
using UniCore.Application.Modules.Grading;
using UniCore.Domain.Modules.Grading;
using UniCore.Domain.Modules.Identity;
using UniCore.Domain.Modules.Workflow;
using UniCore.Application.Modules.Offerings;
using UniCore.Domain.Modules.Students;
using UniCore.UnitTests.Common;
using UniCore.UnitTests.Modules.Admissions;
using UniCore.UnitTests.Modules.StudentServices;

namespace UniCore.UnitTests.Modules.Grading
{
    // The real GradeChangeHandler and GradeChangeWorkflowHandlers on top of the grading environment (real engine, access and
    // correction service). The workflow engine (Developer 2) is the in-memory fake.
    internal sealed class GradeChangeTestEnv
    {
        public static readonly RequestInfo Request = new("127.0.0.1", "tests");
        public static readonly DateTimeOffset WorkflowTime = new(2027, 2, 10, 9, 0, 0, TimeSpan.Zero);

        public sealed record Published(SectionInfo Section, Student Student, Guid GradeId, (Guid Quiz, Guid Midterm, Guid Final) Components);

        public GradingTestEnv Grading { get; } = new();
        public FakeWorkflowService Workflows { get; }
        public FakeAggregateRepository<GradeChangeRequest> Changes { get; } = new();
        public FakeAggregateRepository<WorkflowInstance> Instances { get; } = new();

        public GradeChangeHandler Handler { get; }
        public GradeChangeWorkflowHandlers Reactions { get; }

        public GradeChangeTestEnv()
        {
            Workflows = new FakeWorkflowService(Grading.Clock);

            Handler = new GradeChangeHandler(
                Grading.Access, Grading.Rbac.User, Grading.Grades, Changes, Grading.Engine, Workflows, Grading.Rbac.Uow, Grading.Clock, Grading.Rbac.Audit);

            Reactions = new GradeChangeWorkflowHandlers(Changes, Instances, Grading.Correction, Grading.Rbac.Uow, Grading.Clock, Grading.Rbac.Audit);
        }

        // ---------- who is calling ----------

        // A teacher who may ask for changes in the sections they hold.
        public void AsRequester(params Guid[] sectionIds)
            => Grading.AsUser(Guid.NewGuid(), RoleNames.Instructor, [Permissions.Grades.Read, Permissions.GradeChanges.Request], [.. sectionIds.Select(id => new ScopeGrant(ScopeType.Section, id))]);

        public void AsApprover(Guid? departmentId = null)
            => Grading.AsUser(Guid.NewGuid(), RoleNames.DepartmentHead, [Permissions.Grades.Read, Permissions.GradeChanges.Approve], new ScopeGrant(ScopeType.Department, departmentId ?? GradingTestEnv.DepartmentId));

        public void AsReaderWithoutChangeRights(Guid sectionId)
            => Grading.AsUser(Guid.NewGuid(), RoleNames.Instructor, [Permissions.Grades.Read], new ScopeGrant(ScopeType.Section, sectionId));

        public void SignOut() => Grading.Rbac.User.UserId = null;

        // ---------- seed ----------

        // One student with quiz 18, midterm 45, final 90 (90% = A-) in a section that is Published.
        public async Task<Published> SeedPublishedAsync()
        {
            var section = Grading.SeedSection();
            var student = Grading.SeedStudent(section);
            var components = Grading.SeedScheme(section);
            var summary = await Grading.EnterAllOkAsync(section, student, components, 18, 45, 90);
            await Grading.PublishOkAsync(section);

            return new Published(section, student, summary.Id, components);
        }

        // The same, but the grade is still a Draft.
        public async Task<Published> SeedDraftAsync()
        {
            var section = Grading.SeedSection();
            var student = Grading.SeedStudent(section);
            var components = Grading.SeedScheme(section);
            var summary = await Grading.EnterAllOkAsync(section, student, components, 18, 45, 90);

            return new Published(section, student, summary.Id, components);
        }

        public Task<Domain.Common.Results.Result<GradeChangeDto>> RequestAsync(Published p, decimal newScore = 100m, string? reason = "Final paper was re-marked")
        {
            AsRequester(p.Section.SectionId);

            return Handler.RequestAsync(new RequestGradeChangeCommand(p.GradeId, p.Components.Final, newScore, reason), Request);
        }

        public async Task<GradeChangeDto> RequestOkAsync(Published p, decimal newScore = 100m, string reason = "Final paper was re-marked")
        {
            var result = await RequestAsync(p, newScore, reason);
            Assert.True(result.IsSuccess, result.Error?.Code);

            return result.Value!;
        }

        // A GRADE_CHANGE instance approved by two different people one hour apart; the last one is returned.
        public (WorkflowInstance Instance, Guid LastApprover) SeedApprovedInstance(Guid changeId, Guid requesterUserId)
        {
            var definition = WorkflowDefinition.Create("GRADE_CHANGE", "Grade change", 1, [new("Department head", RoleNames.DepartmentHead), new("Dean", RoleNames.Dean)], WorkflowTime).Value!;
            var instance = WorkflowInstance.Start(definition, requesterUserId, GradeChangeHandler.ReferenceType, changeId, null, null, null, WorkflowTime).Value!;

            var last = Guid.Empty;
            for (var i = 0; i < 2; i++)
            {
                last = Guid.NewGuid();
                ResultAssert.Succeeded(instance.Approve(definition, last, null, WorkflowTime.AddHours(i + 1)));
            }

            Instances.Items.Add(instance);

            return (instance, last);
        }

        public WorkflowCompleted Completed(Guid instanceId, Guid changeId, string referenceType = GradeChangeHandler.ReferenceType)
            => new(Guid.NewGuid(), WorkflowTime, instanceId, "GRADE_CHANGE", referenceType, changeId, Guid.NewGuid(), null);

        public WorkflowRejected Rejected(Guid changeId, Guid decidedBy, string comment = "Not justified", string referenceType = GradeChangeHandler.ReferenceType)
            => new(Guid.NewGuid(), WorkflowTime, Guid.NewGuid(), "GRADE_CHANGE", referenceType, changeId, Guid.NewGuid(), null, decidedBy, comment);

        public WorkflowCancelled Cancelled(Guid changeId, Guid cancelledBy, string referenceType = GradeChangeHandler.ReferenceType)
            => new(Guid.NewGuid(), WorkflowTime, Guid.NewGuid(), "GRADE_CHANGE", referenceType, changeId, Guid.NewGuid(), null, cancelledBy);

        public GradeChangeRequest Stored(Guid id) => Changes.Items.Single(c => c.Id == id);

        public Grade StoredGrade(Guid id) => Grading.Grades.Items.Single(g => g.Id == id);
    }
}
