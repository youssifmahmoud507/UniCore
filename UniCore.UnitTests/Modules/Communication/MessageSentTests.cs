using UniCore.Application.Modules.AcademicRealtime;
using UniCore.Application.Modules.Notifications;
using UniCore.Domain.Modules.Communication;
using UniCore.UnitTests.Common;
using UniCore.UnitTests.Modules.AcademicRealtime;

namespace UniCore.UnitTests.Modules.Communication
{
    // A message tells the other people of its conversation: a notification (Developer 2) and a live signal (Developer 1).
    public class MessageSentTests
    {
        private static readonly DateTimeOffset Now = new(2027, 6, 20, 9, 0, 0, TimeSpan.Zero);

        [Fact]
        public void Writing_a_message_raises_one_event_without_the_text()
        {
            var threadId = Guid.NewGuid();
            var sender = Guid.NewGuid();

            var message = ResultAssert.Succeeded(Message.Create(threadId, sender, "Secret text", Now));

            var raised = Assert.IsType<MessageSent>(Assert.Single(message.DomainEvents));
            Assert.Equal(message.Id, raised.MessageId);
            Assert.Equal(threadId, raised.ThreadId);
            Assert.Equal(sender, raised.SenderUserId);
        }

        [Fact]
        public async Task The_other_participants_are_notified_once_and_the_sender_is_not()
        {
            var env = new CommunicationTestEnv();
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            env.Users.Active.Add(first);
            env.Users.Active.Add(second);
            var me = env.AsMessenger();
            ResultAssert.Succeeded(await env.Messaging.StartAsync("Project", [first, second], "Hello", CommunicationTestEnv.Request));
            var raised = Assert.IsType<MessageSent>(Assert.Single(env.Messages.Items.Single().DomainEvents));
            var handler = new MessageReceivedNotificationHandler(env.Threads, env.Publisher);

            ResultAssert.Succeeded(await handler.HandleAsync(raised));

            Assert.Equal(new[] { first, second }.OrderBy(id => id), env.Publisher.Sent.Select(n => n.UserId).OrderBy(id => id));
            Assert.DoesNotContain(env.Publisher.Sent, n => n.UserId == me);
            Assert.All(env.Publisher.Sent, n =>
            {
                Assert.Equal(NotificationTypes.MessageReceived, n.Type);
                Assert.Equal(raised.EventId, n.SourceEventId);
                Assert.DoesNotContain("Hello", n.Content);
            });
        }

        [Fact]
        public async Task An_unknown_thread_notifies_nobody()
        {
            var env = new CommunicationTestEnv();
            var handler = new MessageReceivedNotificationHandler(env.Threads, env.Publisher);

            ResultAssert.Succeeded(await handler.HandleAsync(new MessageSent(Guid.NewGuid(), Now, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid())));

            Assert.Empty(env.Publisher.Sent);
        }

        [Fact]
        public async Task The_other_participants_get_a_live_signal_without_any_text()
        {
            var env = new CommunicationTestEnv();
            var other = Guid.NewGuid();
            env.Users.Active.Add(other);
            var me = env.AsMessenger();
            var started = ResultAssert.Succeeded(await env.Messaging.StartAsync("Question", [other], "Hello", CommunicationTestEnv.Request));
            var raised = Assert.IsType<MessageSent>(Assert.Single(env.Messages.Items.Single().DomainEvents));
            var sender = new FakeRealtimeSender();
            var handler = new MessageSentRealtimeHandler(env.Threads, new AcademicRealtimePublisher(sender, env.Base.Students));

            ResultAssert.Succeeded(await handler.HandleAsync(raised));

            var sent = Assert.Single(sender.Sent);
            Assert.Equal(other, sent.UserId);
            Assert.NotEqual(me, sent.UserId);
            Assert.Equal(AcademicUpdateKinds.MessageReceived, sent.Update.Kind);
            Assert.Equal(started.Id, sent.Update.ReferenceId);
        }
    }
}
