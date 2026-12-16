using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using UniCore.Domain.Modules.Identity;
using UniCore.Infrastructure.Modules.Notifications;
using UniCore.Infrastructure.Modules.Outbox;
using UniCore.IntegrationTests.Infrastructure;

namespace UniCore.IntegrationTests.EndToEnd
{
    // Final simulation, scenario 3: certificate request -> workflow -> (registrar decision) -> request approved -> notification -> SignalR.
    // The student is connected to the hub BEFORE the decision, so the push is the real one, not a later read of the list.
    [Collection(ApiCollection.Name)]
    public sealed class Scenario3CertificateJourneyApiTests(ApiFixture fixture)
    {
        private readonly TestApi _api = fixture.Api;

        private ApiClient Client => _api.Client;

        private OutboxProcessor Processor => fixture.Services.GetRequiredService<OutboxProcessor>();

        private HubConnection Connect(string token) => new HubConnectionBuilder()
            .WithUrl($"http://localhost{NotificationHub.Path}", options =>
            {
                options.HttpMessageHandlerFactory = _ => fixture.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();

        // Processes what is due until the request leaves Pending.
        private async Task<ApiResponse> SettledAsync(string token, Guid requestId)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);

            while (true)
            {
                await Processor.ProcessBatchAsync(200);

                var current = await Client.GetAsync($"/api/v1/student-services/certificate-requests/{requestId}", token);
                Assert.Equal(200, current.Code);

                if (current.Str("status") != "Pending" || DateTime.UtcNow >= deadline)
                {
                    return current;
                }

                await Task.Delay(300);
            }
        }

        [Fact]
        public async Task Scenario_3_an_approved_certificate_request_reaches_the_student_as_a_notification_and_a_live_push()
        {
            var admin = await _api.AdminTokenAsync();
            var scenario = await GradingScenario.BuildAsync(_api, admin, students: 1, createAccounts: true);
            var student = scenario.Students[0];
            var studentToken = await _api.LoginTokenAsync(student.Number, TestApi.DefaultPassword);

            // The certificate fee must exist in the catalog (Developer 2 seeds it in a real deployment).
            var fee = await Client.PostAsync("/api/v1/fee-definitions", new { universityId = Guid.NewGuid(), code = "CERTIFICATE", name = "Certificate fee", description = "x", defaultAmount = 50m }, admin);
            Assert.True(fee.Code is 201 or 409, "fee definition: " + fee.Code);

            // The student is online before anything happens.
            var approvedPush = new TaskCompletionSource<NotificationPush>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var connection = Connect(studentToken);
            connection.On<NotificationPush>("notification", push =>
            {
                if (push.Notification.Title == "Your request was approved")
                {
                    approvedPush.TrySetResult(push);
                }
            });
            await connection.StartAsync();

            // 1. The student asks for a certificate: a pending request on a running workflow.
            var submitted = await Client.PostAsync($"/api/v1/student-services/certificate-requests/students/{student.Id}", new { certificateType = "GoodStanding", purpose = "Visa application" }, studentToken);
            Assert.InRange(submitted.Code, 200, 201);
            Assert.Equal("Pending", submitted.Str("status"));
            var requestId = submitted.GuidOf("id");
            var instanceId = submitted.GuidOf("workflowInstanceId");

            // 2. The registrar reviews it (the only step of CERTIFICATE_REQUEST) and approves.
            var registrar = await _api.CreateUserAsync("s3reg", RoleNames.Registrar, ScopeType.Global, null);
            var registrarToken = await _api.LoginTokenAsync(registrar.UserName, registrar.Password);

            var decided = await Client.PostAsync($"/api/v1/workflows/{instanceId}/approve", new { comment = "Certificate granted" }, registrarToken);
            Assert.Equal(200, decided.Code);
            Assert.Equal("Completed", decided.Str("status"));

            // 3. The request follows the workflow.
            var settled = await SettledAsync(studentToken, requestId);
            Assert.Equal("Approved", settled.Str("status"));

            // 4. The student is told, live over the hub and in the notification list (the database is the source of truth).
            var push = await approvedPush.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(push.UnreadCount >= 1);

            var mine = await Client.GetAsync("/api/v1/me/notifications?pageSize=100", studentToken);
            Assert.Equal(200, mine.Code);
            Assert.Contains(mine.Prop("items").EnumerateArray(), n => n.GetProperty("type").GetString() == "REQUEST_STATUS_CHANGED"
                && n.GetProperty("title").GetString() == "Your request was approved");

            // 5. The decision is audited.
            var audit = await Client.GetAsync($"/api/v1/audit-logs?action=SERVICE_REQUEST_APPROVED&entityId={requestId}", admin);
            Assert.Equal(200, audit.Code);
            Assert.Equal(1, audit.Prop("totalCount").GetInt32());
        }
    }
}
