using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using UniCore.Application.Modules.AcademicRealtime;
using UniCore.Infrastructure.Modules.AcademicRealtime;
using UniCore.IntegrationTests.Infrastructure;

namespace UniCore.IntegrationTests.EndToEnd
{
    // The academic hub through the real pipeline: JWT in the query string (accepted only for the two hubs), one group per person.
    [Collection(ApiCollection.Name)]
    public sealed class AcademicHubTests(ApiFixture fixture)
    {
        private HubConnection Connect(string? token) => new HubConnectionBuilder()
            .WithUrl($"http://localhost{AcademicHub.Path}", options =>
            {
                options.HttpMessageHandlerFactory = _ => fixture.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult(token);
            })
            .Build();

        private async Task SendAsync(Guid userId, string kind)
        {
            await using var scope = fixture.Services.CreateAsyncScope();
            var sender = scope.ServiceProvider.GetRequiredService<IAcademicRealtimeSender>();

            await sender.SendAsync(userId, new AcademicUpdate(kind, "Grade", Guid.NewGuid(), DateTimeOffset.UtcNow));
        }

        [Fact]
        public async Task A_connected_student_receives_their_own_signal()
        {
            var user = await fixture.Api.CreateUserAsync("acadhubuser");
            var token = await fixture.Api.LoginTokenAsync(user.UserName, user.Password);
            var received = new TaskCompletionSource<AcademicUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);

            await using var connection = Connect(token);
            connection.On<AcademicUpdate>(AcademicHub.ClientMethod, update => received.TrySetResult(update));
            await connection.StartAsync();

            // The person joins their group while the connection starts, so a send that comes at once can be earlier than the join.
            // A real signal is sent again by the next change; here it is sent until the first one arrives.
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (!received.Task.IsCompleted && DateTime.UtcNow < deadline)
            {
                await SendAsync(user.Id, AcademicUpdateKinds.GradePublished);
                await Task.WhenAny(received.Task, Task.Delay(TimeSpan.FromMilliseconds(300)));
            }

            var update = await received.Task.WaitAsync(TimeSpan.FromSeconds(1));
            Assert.Equal(AcademicUpdateKinds.GradePublished, update.Kind);
            Assert.Equal("Grade", update.ReferenceType);
        }

        [Fact]
        public async Task A_person_does_not_receive_the_signal_of_someone_else()
        {
            var listener = await fixture.Api.CreateUserAsync("acadhubother");
            var other = await fixture.Api.CreateUserAsync("acadhubtarget");
            var token = await fixture.Api.LoginTokenAsync(listener.UserName, listener.Password);
            var received = new TaskCompletionSource<AcademicUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);

            await using var connection = Connect(token);
            connection.On<AcademicUpdate>(AcademicHub.ClientMethod, update => received.TrySetResult(update));
            await connection.StartAsync();

            await SendAsync(other.Id, AcademicUpdateKinds.RegistrationEnrolled);

            var winner = await Task.WhenAny(received.Task, Task.Delay(TimeSpan.FromSeconds(3)));
            Assert.NotSame(received.Task, winner);
        }

        [Fact]
        public async Task The_hub_refuses_a_connection_without_a_valid_token()
        {
            await using var anonymous = Connect(null);
            await Assert.ThrowsAnyAsync<Exception>(() => anonymous.StartAsync());

            await using var forged = Connect("not-a-real-token");
            await Assert.ThrowsAnyAsync<Exception>(() => forged.StartAsync());
        }
    }
}
