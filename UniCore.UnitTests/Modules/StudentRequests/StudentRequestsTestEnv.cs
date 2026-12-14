using UniCore.Application.Common.Abstractions;
using UniCore.Application.Modules.Identity;
using UniCore.Application.Modules.StudentRequests;
using UniCore.Domain.Modules.Identity;
using UniCore.Domain.Modules.StudentRequests;
using UniCore.Domain.Modules.Students;
using UniCore.Domain.Modules.Workflow;
using UniCore.UnitTests.Common;
using UniCore.UnitTests.Modules.Admissions;
using UniCore.UnitTests.Modules.Identity;
using UniCore.UnitTests.Modules.Registrations;
using UniCore.UnitTests.Modules.StudentServices;

namespace UniCore.UnitTests.Modules.StudentRequests
{
    // The real StudentRequestHandler and workflow reactions on top of the registrations environment (real RegistrationHandler,
    // calendar and authorizer). The workflow engine (Developer 2) is the in-memory fake. Fall 2026: withdrawal is open from
    // 21 Sep to 15 Nov, a leave may start today (2 Sep) or later.
    internal sealed class StudentRequestsTestEnv
    {
        public static readonly RequestInfo Request = new("127.0.0.1", "tests");
        public static readonly DateTimeOffset WorkflowTime = new(2026, 10, 1, 9, 0, 0, TimeSpan.Zero);

        public RegistrationsTestEnv Reg { get; } = new();
        public FakeWorkflowService Workflows { get; }
        public FakeAggregateRepository<WithdrawalRequest> Withdrawals { get; } = new();
        public FakeAggregateRepository<LeaveRequest> Leaves { get; } = new();
        public FakeAggregateRepository<WorkflowInstance> Instances { get; } = new();

        public StudentRequestHandler Handler { get; }
        public StudentRequestWorkflowHandlers Reactions { get; }

        public StudentRequestsTestEnv()
        {
            Workflows = new FakeWorkflowService(Reg.Clock);

            Handler = new StudentRequestHandler(
                Reg.Rbac.Authorizer, Reg.Rbac.User, Reg.Students, Reg.Registrations, Withdrawals, Leaves, Reg.Calendar, Workflows, Reg.Rbac.Uow, Reg.Clock, Reg.Rbac.Audit);

            Reactions = new StudentRequestWorkflowHandlers(
                Withdrawals, Leaves, Instances, Reg.Students, Reg.Registrations, Reg.Handler, Reg.Rbac.Uow, Reg.Clock, Reg.Rbac.Audit);
        }

        // ---------- who is calling ----------

        public void AsStudent(Student student)
            => Reg.Rbac.SignIn(student.UserId!.Value, TestGrants.Role(RoleNames.Student, [Permissions.Requests.Submit, Permissions.Requests.Read], new ScopeGrant(ScopeType.Department, Guid.NewGuid())));

        public void AsStranger()
            => Reg.Rbac.SignIn(Guid.NewGuid(), TestGrants.Role(RoleNames.Student, [Permissions.Requests.Submit, Permissions.Requests.Read], new ScopeGrant(ScopeType.Department, Guid.NewGuid())));

        // Signed in, but the role has no Requests.Submit.
        public void AsUserWithoutSubmit(Student student)
            => Reg.Rbac.SignIn(student.UserId!.Value, TestGrants.Role(RoleNames.Student, [Permissions.Registration.Read], new ScopeGrant(ScopeType.Department, Guid.NewGuid())));

        public void SignOut() => Reg.Rbac.User.UserId = null;

        // ---------- seed ----------

        // A student with one registered course, as the student would have it before asking to withdraw.
        public async Task<(Student Student, Guid RegistrationId, Guid EnrollmentId)> SeedEnrolledAsync()
        {
            var student = Reg.SeedStudent();
            var section = Reg.SeedSection();
            var outcome = await Reg.RegisterOkAsync(student, section);

            // Withdrawal is open from 21 Sep.
            Reg.AcademicClock.Today = new DateOnly(2026, 9, 25);

            return (student, outcome.Registration.Id, outcome.Enrollment.Id);
        }

        public async Task<WithdrawalRequestDto> SubmitWithdrawalOkAsync(Student student, Guid registrationId, Guid enrollmentId, string reason = "Too heavy a load")
        {
            AsStudent(student);
            var result = await Handler.SubmitWithdrawalAsync(new SubmitWithdrawalCommand(registrationId, enrollmentId, reason), Request);
            Assert.True(result.IsSuccess, result.Error?.Code);

            return result.Value!;
        }

        public async Task<LeaveRequestDto> SubmitLeaveOkAsync(Student student, string reason = "Family matter")
        {
            AsStudent(student);
            var result = await Handler.SubmitLeaveAsync(new SubmitLeaveCommand(student.Id, new DateOnly(2026, 9, 10), new DateOnly(2027, 2, 1), reason), Request);
            Assert.True(result.IsSuccess, result.Error?.Code);

            return result.Value!;
        }

        // A workflow instance that three different approvers approved one hour apart; the last one is returned.
        public (WorkflowInstance Instance, Guid LastApprover) SeedApprovedInstance(string code, string referenceType, Guid referenceId, Guid requesterUserId)
        {
            var definition = WorkflowDefinition.Create(code, code, 1, [new("Department head", RoleNames.DepartmentHead), new("Dean", RoleNames.Dean), new("Registrar", RoleNames.Registrar)], WorkflowTime).Value!;
            var instance = WorkflowInstance.Start(definition, requesterUserId, referenceType, referenceId, null, null, null, WorkflowTime).Value!;

            var last = Guid.Empty;
            for (var i = 0; i < 3; i++)
            {
                last = Guid.NewGuid();
                ResultAssert.Succeeded(instance.Approve(definition, last, null, WorkflowTime.AddHours(i + 1)));
            }

            Instances.Items.Add(instance);

            return (instance, last);
        }

        public WorkflowCompleted Completed(Guid instanceId, string code, string referenceType, Guid referenceId, Guid requester, Guid? subject = null)
            => new(Guid.NewGuid(), WorkflowTime, instanceId, code, referenceType, referenceId, requester, subject);

        public WorkflowRejected Rejected(string referenceType, Guid referenceId, Guid decidedBy, string comment = "No")
            => new(Guid.NewGuid(), WorkflowTime, Guid.NewGuid(), "X", referenceType, referenceId, Guid.NewGuid(), null, decidedBy, comment);

        public WorkflowCancelled Cancelled(string referenceType, Guid referenceId, Guid cancelledBy)
            => new(Guid.NewGuid(), WorkflowTime, Guid.NewGuid(), "X", referenceType, referenceId, Guid.NewGuid(), null, cancelledBy);

        public WithdrawalRequest StoredWithdrawal(Guid id) => Withdrawals.Items.Single(w => w.Id == id);

        public LeaveRequest StoredLeave(Guid id) => Leaves.Items.Single(l => l.Id == id);
    }
}
