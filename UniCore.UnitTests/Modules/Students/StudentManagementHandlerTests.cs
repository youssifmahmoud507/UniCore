using UniCore.Application.Common.Pagination;
using UniCore.Application.Modules.Students;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Audit;
using UniCore.Domain.Modules.Identity;
using UniCore.Domain.Modules.Students;
using UniCore.UnitTests.Common;

namespace UniCore.UnitTests.Modules.Students
{
    public class StudentManagementHandlerTests
    {
        private static readonly DateOnly Yesterday = new(2026, 10, 11);

        // ---------- who may do what ----------

        [Fact]
        public async Task Every_action_is_denied_without_its_permission()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Registration.Read);

            var failed = new[]
            {
                (await env.Handler.CreateAsync(env.Command(), StudentsTestEnv.Request)).IsFailure,
                (await env.Handler.ListAsync(new PaginationQuery(), null, null)).IsFailure,
                (await env.Handler.GetAsync(student.Id)).IsFailure,
                (await env.Handler.ChangeStatusAsync(student.Id, StudentAcademicStatus.Suspended, Yesterday, "reason", StudentsTestEnv.Request)).IsFailure,
                (await env.Handler.ChangeProgramAsync(student.Id, Guid.NewGuid(), Guid.NewGuid(), null, Yesterday, "reason", StudentsTestEnv.Request)).IsFailure,
                (await env.Handler.UpdateAcademicProfileAsync(student.Id, null, AcademicStanding.Warning, StudentsTestEnv.Request)).IsFailure,
                (await env.Handler.ProvisionAccountAsync(student.Id, "mona@example.edu", StudentsTestEnv.Request)).IsFailure
            };

            Assert.All(failed, Assert.True);
            Assert.Single(env.Students.Items);
            Assert.Equal(StudentAcademicStatus.Active, student.AcademicStatus);
            Assert.Empty(env.Rbac.Audit.Entries);
            Assert.Equal(0, env.Rbac.Uow.SaveCalls);
        }

        [Fact]
        public async Task Staff_with_only_a_department_scope_are_denied_by_design()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsDepartmentStaff(Permissions.Students.Read, Permissions.Students.Manage);

            var read = await env.Handler.GetAsync(student.Id);
            var create = await env.Handler.CreateAsync(env.Command(), StudentsTestEnv.Request);

            Assert.True(read.IsFailure);
            Assert.True(create.IsFailure);
            Assert.Single(env.Students.Items);
        }

        [Fact]
        public async Task A_signed_out_caller_is_unauthorized()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.SignOut();

            var result = await env.Handler.GetAsync(student.Id);

            Assert.Equal(ErrorType.Unauthorized, result.Error?.ErrorType);
        }

        // ---------- create ----------

        [Fact]
        public async Task Creating_a_student_goes_through_the_admission_service()
        {
            var env = new StudentsTestEnv();
            env.AsStaff(Permissions.Students.Manage);

            var result = await env.Handler.CreateAsync(env.Command(), StudentsTestEnv.Request);

            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Equal("2026CS0001", Assert.Single(env.Students.Items).StudentNumber);
            Assert.Equal("2026CS0001", result.Value!.Student.Summary.StudentNumber);
        }

        // ---------- reading ----------

        [Fact]
        public async Task A_student_is_read_by_id_and_an_unknown_id_is_not_found()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.Read);

            var found = await env.Handler.GetAsync(student.Id);
            var missing = await env.Handler.GetAsync(Guid.NewGuid());

            Assert.Equal(student.Id, found.Value!.Summary.Id);
            Assert.Equal(student.StudentNumber, found.Value.Summary.StudentNumber);
            Assert.Equal(StudentErrors.NotFound.Code, missing.Error?.Code);
        }

        [Fact]
        public async Task A_student_reads_their_own_record_without_a_permission()
        {
            var env = new StudentsTestEnv();
            var userId = Guid.NewGuid();
            var mine = env.SeedStudent("2026CS0001", userId);
            env.SeedStudent("2026CS0002", Guid.NewGuid());
            env.AsUser(userId);

            var result = await env.Handler.GetMineAsync();

            Assert.Equal(mine.Id, result.Value!.Summary.Id);
        }

        [Fact]
        public async Task A_user_without_a_student_record_is_not_found_and_a_signed_out_caller_is_unauthorized()
        {
            var env = new StudentsTestEnv();
            env.SeedStudent();
            env.AsUser(Guid.NewGuid());

            var noRecord = await env.Handler.GetMineAsync();
            env.SignOut();
            var anonymous = await env.Handler.GetMineAsync();

            Assert.Equal(StudentErrors.NotFound.Code, noRecord.Error?.Code);
            Assert.Equal(ErrorType.Unauthorized, anonymous.Error?.ErrorType);
        }

        [Fact]
        public async Task The_list_can_be_filtered_by_status_and_by_number_prefix_in_any_case()
        {
            var env = new StudentsTestEnv();
            var a = env.SeedStudent("2026CS0001");
            var b = env.SeedStudent("2026CS0002");
            env.SeedStudent("2026EE0001");
            ResultAssert.Succeeded(b.ChangeStatus(StudentAcademicStatus.Suspended, Yesterday, "reason", Guid.NewGuid(), Yesterday, StudentsTestEnv.Start));
            env.AsStaff(Permissions.Students.Read);

            var all = await env.Handler.ListAsync(new PaginationQuery(), null, null);
            var cs = await env.Handler.ListAsync(new PaginationQuery(), " 2026cs ", null);
            var suspended = await env.Handler.ListAsync(new PaginationQuery(), null, StudentAcademicStatus.Suspended);
            var activeCs = await env.Handler.ListAsync(new PaginationQuery(), "2026CS", StudentAcademicStatus.Active);
            var blank = await env.Handler.ListAsync(new PaginationQuery(), "   ", null);

            Assert.Equal(3, all.Value!.TotalCount);
            Assert.Equal(2, cs.Value!.TotalCount);
            Assert.Equal(b.Id, Assert.Single(suspended.Value!.Items).Id);
            Assert.Equal(a.Id, Assert.Single(activeCs.Value!.Items).Id);
            Assert.Equal(3, blank.Value!.TotalCount);
        }

        [Fact]
        public async Task A_very_long_search_is_cut_instead_of_failing()
        {
            var env = new StudentsTestEnv();
            env.SeedStudent();
            env.AsStaff(Permissions.Students.Read);

            var result = await env.Handler.ListAsync(new PaginationQuery(), "2026CS0001" + new string('X', 200), null);

            Assert.True(result.IsSuccess);
            Assert.Equal(0, result.Value!.TotalCount);
        }

        // ---------- status ----------

        [Fact]
        public async Task A_status_change_is_saved_with_the_actor_and_audited()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            var staff = env.AsStaff(Permissions.Students.ChangeStatus);

            var result = await env.Handler.ChangeStatusAsync(student.Id, StudentAcademicStatus.Suspended, Yesterday, "  Disciplinary decision  ", StudentsTestEnv.Request);

            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Equal(StudentAcademicStatus.Suspended, result.Value!.Summary.Status);

            var history = Assert.Single(student.StatusHistory);
            Assert.Equal(StudentAcademicStatus.Active, history.OldStatus);
            Assert.Equal(staff, history.ChangedByUserId);
            Assert.Equal("Disciplinary decision", history.Reason);

            var entry = Assert.Single(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentStatusChanged);
            Assert.Equal(staff, entry.ActorUserId);
            Assert.Equal(student.Id.ToString(), entry.EntityId);
            Assert.Equal("Active", entry.OldValues);
            Assert.Equal("Suspended (effective 2026-10-11)", entry.NewValues);
        }

        [Fact]
        public async Task A_status_change_needs_a_status_and_a_date()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.ChangeStatus);

            var noStatus = await env.Handler.ChangeStatusAsync(student.Id, null, Yesterday, "reason", StudentsTestEnv.Request);
            var noDate = await env.Handler.ChangeStatusAsync(student.Id, StudentAcademicStatus.Suspended, null, "reason", StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.DataInvalid.Code, noStatus.Error?.Code);
            Assert.Equal(StudentErrors.DataInvalid.Code, noDate.Error?.Code);
            Assert.Equal(StudentAcademicStatus.Active, student.AcademicStatus);
        }

        [Fact]
        public async Task An_unknown_student_is_not_found_when_changing_status()
        {
            var env = new StudentsTestEnv();
            env.AsStaff(Permissions.Students.ChangeStatus);

            var result = await env.Handler.ChangeStatusAsync(Guid.NewGuid(), StudentAcademicStatus.Suspended, Yesterday, "reason", StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.NotFound.Code, result.Error?.Code);
        }

        [Fact]
        public async Task The_domain_rules_of_a_status_change_come_back_as_errors_with_nothing_saved_or_audited()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.ChangeStatus);

            var unchanged = await env.Handler.ChangeStatusAsync(student.Id, StudentAcademicStatus.Active, Yesterday, "reason", StudentsTestEnv.Request);
            var noReason = await env.Handler.ChangeStatusAsync(student.Id, StudentAcademicStatus.Suspended, Yesterday, null, StudentsTestEnv.Request);
            var beforeAdmission = await env.Handler.ChangeStatusAsync(student.Id, StudentAcademicStatus.Suspended, new DateOnly(2026, 8, 1), "reason", StudentsTestEnv.Request);
            var future = await env.Handler.ChangeStatusAsync(student.Id, StudentAcademicStatus.Suspended, new DateOnly(2026, 12, 1), "reason", StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.StatusUnchanged.Code, unchanged.Error?.Code);
            Assert.Equal(StudentErrors.StatusReasonRequired.Code, noReason.Error?.Code);
            Assert.Equal(StudentErrors.EffectiveDateInvalid.Code, beforeAdmission.Error?.Code);
            Assert.Equal(StudentErrors.EffectiveDateInvalid.Code, future.Error?.Code);
            Assert.Empty(student.StatusHistory);
            Assert.Equal(0, env.Rbac.Uow.SaveCalls);
            Assert.Empty(env.Rbac.Audit.Entries);
        }

        [Fact]
        public async Task A_terminal_status_cannot_be_left()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.ChangeStatus);
            var dismissed = await env.Handler.ChangeStatusAsync(student.Id, StudentAcademicStatus.Dismissed, Yesterday, "reason", StudentsTestEnv.Request);
            Assert.True(dismissed.IsSuccess, dismissed.Error?.Code);

            var back = await env.Handler.ChangeStatusAsync(student.Id, StudentAcademicStatus.Active, Yesterday, "reason", StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.StatusTransitionInvalid.Code, back.Error?.Code);
            Assert.Equal(StudentAcademicStatus.Dismissed, student.AcademicStatus);
            Assert.Single(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentStatusChanged);
        }

        [Fact]
        public async Task When_the_save_fails_a_status_change_is_not_audited()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.ChangeStatus);
            env.Rbac.Uow.FailWith = CommonErrors.DatabaseUpdateFailed;

            var result = await env.Handler.ChangeStatusAsync(student.Id, StudentAcademicStatus.Suspended, Yesterday, "reason", StudentsTestEnv.Request);

            Assert.Equal(CommonErrors.DatabaseUpdateFailed.Code, result.Error?.Code);
            Assert.Empty(env.Rbac.Audit.Entries);
        }

        // ---------- program ----------

        [Fact]
        public async Task A_program_change_is_verified_saved_and_audited()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.ChangeProgram);
            var program = Guid.NewGuid();
            var plan = Guid.NewGuid();
            var level = Guid.NewGuid();

            var result = await env.Handler.ChangeProgramAsync(student.Id, program, plan, level, Yesterday, "Transfer", StudentsTestEnv.Request);

            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Equal((program, plan, (Guid?)level), Assert.Single(env.Verifier.ProgramChanges));
            Assert.Equal(program, student.CurrentProgram!.AcademicProgramId);
            Assert.Equal(2, student.ProgramHistory.Count);
            Assert.Equal(plan, student.Profile!.CurrentStudyPlanVersionId);

            var entry = Assert.Single(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentProgramChanged);
            Assert.Equal(env.ProgramId.ToString(), entry.OldValues);
            Assert.Equal($"{program} (from 2026-10-11)", entry.NewValues);
        }

        [Fact]
        public async Task A_program_change_needs_a_program_a_plan_and_a_start_date()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.ChangeProgram);

            var noProgram = await env.Handler.ChangeProgramAsync(student.Id, null, Guid.NewGuid(), null, Yesterday, "reason", StudentsTestEnv.Request);
            var noPlan = await env.Handler.ChangeProgramAsync(student.Id, Guid.NewGuid(), null, null, Yesterday, "reason", StudentsTestEnv.Request);
            var noDate = await env.Handler.ChangeProgramAsync(student.Id, Guid.NewGuid(), Guid.NewGuid(), null, null, "reason", StudentsTestEnv.Request);

            Assert.All(new[] { noProgram, noPlan, noDate }, r => Assert.Equal(StudentErrors.DataInvalid.Code, r.Error?.Code));
            Assert.Empty(env.Verifier.ProgramChanges);
        }

        [Fact]
        public async Task An_unknown_student_is_not_found_when_changing_program()
        {
            var env = new StudentsTestEnv();
            env.AsStaff(Permissions.Students.ChangeProgram);

            var result = await env.Handler.ChangeProgramAsync(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, Yesterday, "reason", StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.NotFound.Code, result.Error?.Code);
            Assert.Empty(env.Verifier.ProgramChanges);
        }

        [Fact]
        public async Task A_program_the_academic_side_refuses_is_not_applied()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.ChangeProgram);
            var refusal = Error.BusinessRule("PROGRAM_NOT_ACTIVE", "The program is not active.");
            env.Verifier.ProgramChangeError = refusal;

            var result = await env.Handler.ChangeProgramAsync(student.Id, Guid.NewGuid(), Guid.NewGuid(), null, Yesterday, "reason", StudentsTestEnv.Request);

            Assert.Equal(refusal.Code, result.Error?.Code);
            Assert.Single(student.ProgramHistory);
            Assert.Equal(env.ProgramId, student.CurrentProgram!.AcademicProgramId);
            Assert.Equal(0, env.Rbac.Uow.SaveCalls);
        }

        [Fact]
        public async Task The_domain_rules_of_a_program_change_come_back_as_errors()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.ChangeProgram);

            var noReason = await env.Handler.ChangeProgramAsync(student.Id, Guid.NewGuid(), Guid.NewGuid(), null, Yesterday, null, StudentsTestEnv.Request);
            var same = await env.Handler.ChangeProgramAsync(student.Id, env.ProgramId, env.PlanVersionId, env.LevelId, Yesterday, "reason", StudentsTestEnv.Request);
            var early = await env.Handler.ChangeProgramAsync(student.Id, Guid.NewGuid(), Guid.NewGuid(), null, new DateOnly(2026, 8, 1), "reason", StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.ProgramChangeReasonRequired.Code, noReason.Error?.Code);
            Assert.Equal(StudentErrors.ProgramUnchanged.Code, same.Error?.Code);
            Assert.Equal(StudentErrors.EffectiveDateInvalid.Code, early.Error?.Code);
            Assert.Single(student.ProgramHistory);
            Assert.Empty(env.Rbac.Audit.Entries);
        }

        [Fact]
        public async Task Only_an_active_student_can_change_program()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            ResultAssert.Succeeded(student.ChangeStatus(StudentAcademicStatus.Suspended, Yesterday, "reason", Guid.NewGuid(), Yesterday, StudentsTestEnv.Start));
            env.AsStaff(Permissions.Students.ChangeProgram);

            var result = await env.Handler.ChangeProgramAsync(student.Id, Guid.NewGuid(), Guid.NewGuid(), null, Yesterday, "reason", StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.NotActive.Code, result.Error?.Code);
        }

        // ---------- academic profile ----------

        [Fact]
        public async Task The_level_and_standing_are_updated_and_audited_with_before_and_after()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.Manage);
            var newLevel = Guid.NewGuid();

            var result = await env.Handler.UpdateAcademicProfileAsync(student.Id, newLevel, AcademicStanding.Probation, StudentsTestEnv.Request);

            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Equal(newLevel, result.Value!.Summary.CurrentAcademicLevelId);
            Assert.Equal(AcademicStanding.Probation, result.Value.Summary.Standing);

            var entry = Assert.Single(env.Rbac.Audit.Entries, e => e.Action == AuditActions.StudentAcademicProfileUpdated);
            Assert.Equal($"level={env.LevelId}; standing={AcademicStanding.GoodStanding}", entry.OldValues);
            Assert.Equal($"level={newLevel}; standing={AcademicStanding.Probation}", entry.NewValues);
        }

        [Fact]
        public async Task An_update_with_nothing_to_change_is_invalid_and_an_unknown_student_is_not_found()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.Manage);

            var nothing = await env.Handler.UpdateAcademicProfileAsync(student.Id, null, null, StudentsTestEnv.Request);
            var unknown = await env.Handler.UpdateAcademicProfileAsync(Guid.NewGuid(), null, AcademicStanding.Honors, StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.DataInvalid.Code, nothing.Error?.Code);
            Assert.Equal(StudentErrors.NotFound.Code, unknown.Error?.Code);
            Assert.Empty(env.Rbac.Audit.Entries);
        }

        [Fact]
        public async Task A_graduated_or_dismissed_student_has_a_frozen_profile()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            ResultAssert.Succeeded(student.ChangeStatus(StudentAcademicStatus.Dismissed, Yesterday, "reason", Guid.NewGuid(), Yesterday, StudentsTestEnv.Start));
            env.AsStaff(Permissions.Students.Manage);

            var result = await env.Handler.UpdateAcademicProfileAsync(student.Id, null, AcademicStanding.Honors, StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.NotActive.Code, result.Error?.Code);
        }

        // ---------- account ----------

        [Fact]
        public async Task The_account_can_be_provisioned_later_for_a_student_who_has_none()
        {
            var env = new StudentsTestEnv();
            var student = env.SeedStudent();
            env.AsStaff(Permissions.Students.Manage);

            var result = await env.Handler.ProvisionAccountAsync(student.Id, "mona@example.edu", StudentsTestEnv.Request);

            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Equal(env.Accounts.LastUserId, result.Value!.Summary.UserId);
            Assert.Equal("mona@example.edu", Assert.Single(env.Rbac.Emails.Messages).To);
        }

        [Fact]
        public async Task Provisioning_refuses_a_missing_student_a_missing_email_and_a_student_who_has_an_account()
        {
            var env = new StudentsTestEnv();
            var withoutAccount = env.SeedStudent("2026CS0001");
            var withAccount = env.SeedStudent("2026CS0002", Guid.NewGuid());
            env.AsStaff(Permissions.Students.Manage);

            var unknown = await env.Handler.ProvisionAccountAsync(Guid.NewGuid(), "mona@example.edu", StudentsTestEnv.Request);
            var noEmail = await env.Handler.ProvisionAccountAsync(withoutAccount.Id, null, StudentsTestEnv.Request);
            var linked = await env.Handler.ProvisionAccountAsync(withAccount.Id, "mona@example.edu", StudentsTestEnv.Request);

            Assert.Equal(StudentErrors.NotFound.Code, unknown.Error?.Code);
            Assert.True(noEmail.IsFailure);
            Assert.Equal(StudentErrors.AccountAlreadyLinked.Code, linked.Error?.Code);
            Assert.Empty(env.Accounts.Calls);
        }
    }
}
