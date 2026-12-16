using UniCore.Application.Common.Pagination;
using UniCore.Application.Modules.Notifications;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Notifications;
using UniCore.UnitTests.Common;
using UniCore.UnitTests.Modules.Admissions;
using UniCore.UnitTests.Modules.Identity;

namespace UniCore.UnitTests.Modules.Notifications
{
    // A user's own notifications: only their own, only in-app ones, unread counts, mark read, preferences (mandatory types cannot be turned off).
    public class MyNotificationsHandlerTests
    {
        private static readonly DateTimeOffset Now = new(2026, 10, 20, 10, 0, 0, TimeSpan.Zero);

        private sealed class Env
        {
            public TestCurrentUser User { get; } = new(new TestUserAccessContext());
            public FakeAggregateRepository<Notification> Notifications { get; } = new();
            public FakeAggregateRepository<NotificationPreference> Preferences { get; } = new();
            public FakeUnitOfWork Uow { get; } = new();
            public FakeClock Clock { get; } = new(Now);
            public MyNotificationsHandler Handler { get; }
            public Guid Me { get; } = Guid.NewGuid();

            public Env()
            {
                Handler = new MyNotificationsHandler(User, Notifications, Preferences, Uow, Clock);
                User.UserId = Me;
            }

            public Notification Add(Guid userId, string type = "MESSAGE_RECEIVED", bool inApp = true, bool read = false)
            {
                var created = Notification.Create(userId, type, "Title", "Content", null, null, null, false, Now);
                Assert.True(created.TryGetValue(out var notification));

                if (inApp)
                {
                    notification!.DeliverInApp(Now);
                }

                if (read)
                {
                    notification!.MarkRead(Now);
                }

                Notifications.Items.Add(notification!);

                return notification!;
            }
        }

        [Fact]
        public async Task Nothing_works_without_a_signed_in_user()
        {
            var env = new Env();
            env.User.UserId = null;

            Assert.Equal(ErrorType.Unauthorized, (await env.Handler.ListAsync(new PaginationQuery(), false)).Error?.ErrorType);
            Assert.Equal(ErrorType.Unauthorized, (await env.Handler.UnreadCountAsync()).Error?.ErrorType);
            Assert.Equal(ErrorType.Unauthorized, (await env.Handler.MarkReadAsync(Guid.NewGuid())).Error?.ErrorType);
            Assert.Equal(ErrorType.Unauthorized, (await env.Handler.MarkAllReadAsync()).Error?.ErrorType);
            Assert.Equal(ErrorType.Unauthorized, (await env.Handler.GetPreferencesAsync()).Error?.ErrorType);
            Assert.Equal(ErrorType.Unauthorized, (await env.Handler.SetPreferenceAsync("MESSAGE_RECEIVED", true, true)).Error?.ErrorType);
            Assert.Equal(0, env.Uow.SaveCalls);
        }

        [Fact]
        public async Task A_user_lists_only_their_own_in_app_notifications()
        {
            var env = new Env();
            var mine = env.Add(env.Me);
            env.Add(env.Me, inApp: false);
            env.Add(Guid.NewGuid());

            var result = await env.Handler.ListAsync(new PaginationQuery(), unreadOnly: false);

            Assert.True(result.TryGetValue(out var page));
            Assert.Equal(1, page!.TotalCount);
            Assert.Equal(mine.Id, Assert.Single(page.Items).Id);
        }

        [Fact]
        public async Task Unread_only_hides_the_read_ones_and_the_count_matches()
        {
            var env = new Env();
            env.Add(env.Me);
            env.Add(env.Me);
            env.Add(env.Me, read: true);

            var unread = await env.Handler.ListAsync(new PaginationQuery(), unreadOnly: true);
            var count = await env.Handler.UnreadCountAsync();

            Assert.Equal(2, unread.Value!.TotalCount);
            Assert.Equal(2, count.Value!.Count);
        }

        [Fact]
        public async Task Marking_one_as_read_saves_it_and_returns_it()
        {
            var env = new Env();
            var notification = env.Add(env.Me);

            var result = await env.Handler.MarkReadAsync(notification.Id);

            Assert.True(result.TryGetValue(out var dto));
            Assert.True(dto!.IsRead);
            Assert.Equal(Now, dto.ReadAt);
            Assert.Equal(1, env.Uow.SaveCalls);
        }

        [Fact]
        public async Task Someone_elses_or_an_unknown_notification_is_not_found_and_stays_unread()
        {
            var env = new Env();
            var other = env.Add(Guid.NewGuid());

            var foreign = await env.Handler.MarkReadAsync(other.Id);
            var unknown = await env.Handler.MarkReadAsync(Guid.NewGuid());

            Assert.Equal("NOTIFICATION_NOT_FOUND", foreign.Error?.Code);
            Assert.Equal("NOTIFICATION_NOT_FOUND", unknown.Error?.Code);
            Assert.False(other.IsRead);
            Assert.Equal(0, env.Uow.SaveCalls);
        }

        [Fact]
        public async Task A_failed_save_is_returned_when_marking_read()
        {
            var env = new Env();
            var notification = env.Add(env.Me);
            env.Uow.FailWith = Error.Failure("SAVE_FAILED", "no");

            var result = await env.Handler.MarkReadAsync(notification.Id);

            Assert.True(result.IsFailure);
            Assert.Equal("SAVE_FAILED", result.Error?.Code);
        }

        [Fact]
        public async Task Mark_all_reads_every_unread_notification_of_the_user_and_nobody_elses()
        {
            var env = new Env();
            env.Add(env.Me);
            env.Add(env.Me);
            env.Add(env.Me, read: true);
            var other = env.Add(Guid.NewGuid());

            var result = await env.Handler.MarkAllReadAsync();

            Assert.True(result.TryGetValue(out var marked));
            Assert.Equal(2, marked!.Marked);
            Assert.False(other.IsRead);
            Assert.Equal(0, (await env.Handler.UnreadCountAsync()).Value!.Count);
        }

        [Fact]
        public async Task Mark_all_with_nothing_unread_marks_zero_and_does_not_save()
        {
            var env = new Env();
            env.Add(env.Me, read: true);

            var result = await env.Handler.MarkAllReadAsync();

            Assert.Equal(0, result.Value!.Marked);
            Assert.Equal(0, env.Uow.SaveCalls);
        }

        [Fact]
        public async Task Preferences_list_every_type_with_both_channels_on_until_the_user_chooses()
        {
            var env = new Env();

            var result = await env.Handler.GetPreferencesAsync();

            Assert.True(result.TryGetValue(out var list));
            Assert.Equal(NotificationTypes.All.Count, list!.Count);
            Assert.All(list, p => Assert.True(p.InAppEnabled && p.EmailEnabled));
            Assert.Contains(list, p => p.Mandatory);
        }

        [Fact]
        public async Task A_user_can_turn_a_normal_type_off_and_change_it_again_without_a_second_row()
        {
            var env = new Env();

            var first = await env.Handler.SetPreferenceAsync("message_received", inAppEnabled: true, emailEnabled: false);
            var second = await env.Handler.SetPreferenceAsync("MESSAGE_RECEIVED", inAppEnabled: false, emailEnabled: false);

            Assert.True(first.IsSuccess);
            Assert.False(first.Value!.EmailEnabled);
            Assert.True(second.IsSuccess);
            Assert.False(second.Value!.InAppEnabled);
            Assert.Single(env.Preferences.Items);

            var list = (await env.Handler.GetPreferencesAsync()).Value!;
            var mine = list.Single(p => p.Type == "MESSAGE_RECEIVED");
            Assert.False(mine.InAppEnabled);
            Assert.False(mine.EmailEnabled);
        }

        [Fact]
        public async Task A_mandatory_type_cannot_be_turned_off_and_an_unknown_type_is_refused()
        {
            var env = new Env();
            var mandatory = NotificationTypes.All.First(t => t.Mandatory);

            var refused = await env.Handler.SetPreferenceAsync(mandatory.Code, false, false);
            var unknown = await env.Handler.SetPreferenceAsync("NOT_A_TYPE", false, false);
            var blank = await env.Handler.SetPreferenceAsync(null, false, false);

            Assert.Equal("NOTIFICATION_PREFERENCE_MANDATORY", refused.Error?.Code);
            Assert.Equal("NOTIFICATION_PREFERENCE_INVALID", unknown.Error?.Code);
            Assert.Equal("NOTIFICATION_PREFERENCE_INVALID", blank.Error?.Code);
            Assert.Empty(env.Preferences.Items);
            Assert.Equal(0, env.Uow.SaveCalls);
        }
    }
}
