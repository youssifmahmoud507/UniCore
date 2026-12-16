using Microsoft.Extensions.DependencyInjection;
using UniCore.Domain.Modules.Identity;
using UniCore.Infrastructure.Modules.Outbox;
using UniCore.IntegrationTests.Infrastructure;

namespace UniCore.IntegrationTests.EndToEnd
{
    // Final simulation, scenario 4: grade submission -> review -> approval -> publication -> GPA -> student notification -> audit,
    // and then a correction through the grade change workflow, with the GPA, the notification and the audit trail that follow it.
    // The other journeys check these links one by one; this one follows a single grade through all of them.
    [Collection(ApiCollection.Name)]
    public sealed class Scenario4GradeJourneyApiTests(ApiFixture fixture)
    {
        private readonly TestApi _api = fixture.Api;

        private ApiClient Client => _api.Client;

        private OutboxProcessor Processor => fixture.Services.GetRequiredService<OutboxProcessor>();

        private async Task<int> AuditCountAsync(string admin, string action, Guid entityId)
        {
            var response = await Client.GetAsync($"/api/v1/audit-logs?action={action}&entityId={entityId}", admin);
            Assert.Equal(200, response.Code);

            return response.Prop("totalCount").GetInt32();
        }

        private async Task<string> NotificationAsync(string token, string type)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);

            while (true)
            {
                await Processor.ProcessBatchAsync(200);

                var mine = await Client.GetAsync("/api/v1/me/notifications?pageSize=100", token);
                Assert.Equal(200, mine.Code);

                var found = mine.Prop("items").EnumerateArray().Where(n => n.GetProperty("type").GetString() == type).ToList();
                if (found.Count > 0)
                {
                    return found[0].GetProperty("content").GetString()!;
                }

                Assert.True(DateTime.UtcNow < deadline, $"No {type} notification arrived.");
                await Task.Delay(300);
            }
        }

        private async Task<decimal> CumulativeGpaAsync(string token, Guid studentId)
        {
            var gpa = await Client.GetAsync($"/api/v1/transcripts/students/{studentId}/gpa", token);
            Assert.Equal(200, gpa.Code);

            return gpa.Prop("cumulative").GetProperty("gpa").GetDecimal();
        }

        private async Task<string> RoleTokenAsync(string prefix, string role, ScopeType scopeType, Guid? scopeId)
        {
            var user = await _api.CreateUserAsync(prefix, role, scopeType, scopeId);

            return await _api.LoginTokenAsync(user.UserName, user.Password);
        }

        [Fact]
        public async Task Scenario_4_a_grade_goes_from_submission_to_publication_and_a_correction_reaches_gpa_notification_and_audit()
        {
            var admin = await _api.AdminTokenAsync();
            var scenario = await GradingScenario.BuildAsync(_api, admin, students: 1, createAccounts: true);
            var student = scenario.Students[0];
            var studentToken = await _api.LoginTokenAsync(student.Number, TestApi.DefaultPassword);
            var departmentId = scenario.Setup.DepartmentId;
            var reviewer = await GradingScenario.ReviewerAsync(_api, departmentId);
            var approver = await GradingScenario.ApproverAsync(_api, departmentId);

            // 1. Scores in (quiz 20/20, final 50/100 = 70 percent), submitted, reviewed, approved.
            Assert.Equal(200, (await scenario.EnterAsync(_api, admin, student.Id)).Code);
            Assert.Equal(200, (await scenario.StepAsync(_api, admin, "submit")).Code);
            Assert.Equal(200, (await scenario.StepAsync(_api, reviewer, "review")).Code);
            Assert.Equal(200, (await scenario.StepAsync(_api, approver, "approve")).Code);

            // Nothing is published yet: no GPA figure, no notification.
            Assert.Equal(0, (await Client.GetAsync($"/api/v1/transcripts/students/{student.Id}/gpa", admin)).Prop("cumulative").GetProperty("attemptedCredits").GetInt32());

            // 2. Published: the GPA now counts the course and the student is told their result.
            Assert.Equal(200, (await scenario.StepAsync(_api, admin, "publish")).Code);

            var before = await CumulativeGpaAsync(studentToken, student.Id);
            Assert.True(before > 0m);
            Assert.Contains("70 percent", await NotificationAsync(studentToken, "GRADE_PUBLISHED"));

            // 3. Every step of the section left one audit entry, filed under the grade sheet (the section).
            foreach (var action in new[] { "GRADES_SUBMITTED", "GRADES_REVIEWED", "GRADES_APPROVED", "GRADES_PUBLISHED" })
            {
                Assert.Equal(1, await AuditCountAsync(admin, action, scenario.SectionId));
            }

            // 4. A correction (final 50 -> 80, so 88 percent) goes through the head and the dean.
            var sheet = await scenario.SheetAsync(_api, admin);
            Assert.Equal(200, sheet.Code);
            var gradeId = sheet.Prop("items")[0].GetProperty("id").GetGuid();

            var requester = await RoleUsers.TokenAsync(_api, "S4Changer", [Permissions.Grades.Read, Permissions.GradeChanges.Request], ScopeType.Department, departmentId);
            var head = await RoleTokenAsync("s4h", RoleNames.DepartmentHead, ScopeType.Department, departmentId);
            var dean = await RoleTokenAsync("s4d", RoleNames.Dean, ScopeType.Global, null);

            var change = await Client.PostAsync("/api/v1/grade-changes", new { gradeId, assessmentComponentId = scenario.FinalId, newScore = 80m, reason = "The final exam was marked wrongly" }, requester);
            Assert.Equal(201, change.Code);
            var instanceId = change.GuidOf("workflowInstanceId");

            Assert.Equal(200, (await Client.PostAsync($"/api/v1/workflows/{instanceId}/approve", new { comment = "ok" }, head)).Code);
            Assert.Equal(200, (await Client.PostAsync($"/api/v1/workflows/{instanceId}/approve", new { comment = "ok" }, dean)).Code);

            // 5. The student is told with the old and the new result, the GPA follows, and the audit trail names the correction.
            var corrected = await NotificationAsync(studentToken, "GRADE_CORRECTED");
            Assert.Contains("70 percent", corrected);
            Assert.Contains("88 percent", corrected);

            var after = await CumulativeGpaAsync(studentToken, student.Id);
            Assert.True(after > before, $"GPA should rise after the correction (before {before}, after {after}).");

            Assert.Equal(1, await AuditCountAsync(admin, "GRADE_CORRECTED", gradeId));

            var history = await Client.GetAsync($"/api/v1/transcripts/students/{student.Id}/history", studentToken);
            Assert.Equal(88m, history.Prop("semesters")[0].GetProperty("courses")[0].GetProperty("percentage").GetDecimal());
        }
    }
}
