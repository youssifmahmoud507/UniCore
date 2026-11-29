using UniCore.Application.Common.Pagination;
using UniCore.Domain.Modules.Communication;
using UniCore.Domain.Modules.Identity;
using UniCore.UnitTests.Common;

namespace UniCore.UnitTests.Modules.Communication
{
    public class CommunicationDomainTests
    {
        private static readonly DateTimeOffset Now = new(2027, 6, 20, 9, 0, 0, TimeSpan.Zero);
        private static readonly TargetSpec Everybody = new(AnnouncementTargetType.All, null);

        private static Announcement NewAnnouncement() => ResultAssert.Succeeded(Announcement.Create(Guid.NewGuid(), "Exam rules", "Bring your card.", [Everybody], Now));

        [Fact]
        public void An_announcement_needs_a_title_a_text_and_valid_targets()
        {
            var author = Guid.NewGuid();
            var program = new TargetSpec(AnnouncementTargetType.Program, Guid.NewGuid());

            ResultAssert.Failed(Announcement.Create(Guid.Empty, "T", "B", [Everybody], Now), CommunicationErrors.ActorRequired);
            ResultAssert.Failed(Announcement.Create(author, " ", "B", [Everybody], Now), CommunicationErrors.TitleRequired);
            ResultAssert.Failed(Announcement.Create(author, new string('x', Announcement.TitleMaxLength + 1), "B", [Everybody], Now), CommunicationErrors.TitleTooLong);
            ResultAssert.Failed(Announcement.Create(author, "T", null, [Everybody], Now), CommunicationErrors.BodyRequired);
            ResultAssert.Failed(Announcement.Create(author, "T", new string('x', Announcement.BodyMaxLength + 1), [Everybody], Now), CommunicationErrors.BodyTooLong);
            ResultAssert.Failed(Announcement.Create(author, "T", "B", [], Now), CommunicationErrors.TargetsRequired);
            ResultAssert.Failed(Announcement.Create(author, "T", "B", null, Now), CommunicationErrors.TargetsRequired);
            ResultAssert.Failed(Announcement.Create(author, "T", "B", [new TargetSpec(AnnouncementTargetType.Program, null)], Now), CommunicationErrors.TargetInvalid);
            ResultAssert.Failed(Announcement.Create(author, "T", "B", [new TargetSpec(AnnouncementTargetType.All, Guid.NewGuid())], Now), CommunicationErrors.TargetInvalid);
            ResultAssert.Failed(Announcement.Create(author, "T", "B", [Everybody, program], Now), CommunicationErrors.TargetInvalid);
            ResultAssert.Failed(Announcement.Create(author, "T", "B", Enumerable.Range(0, Announcement.MaxTargets + 1).Select(_ => new TargetSpec(AnnouncementTargetType.Section, Guid.NewGuid())), Now), CommunicationErrors.TargetsTooMany);

            var ok = ResultAssert.Succeeded(Announcement.Create(author, " Title ", " Body ", [program, program], Now));
            Assert.Equal("Title", ok.Title);
            Assert.Equal(AnnouncementStatus.Draft, ok.Status);
            Assert.Single(ok.Targets);
        }

        [Fact]
        public void Only_a_draft_is_edited_and_publishing_raises_one_event()
        {
            var announcement = NewAnnouncement();
            var department = new TargetSpec(AnnouncementTargetType.Department, Guid.NewGuid());

            ResultAssert.Succeeded(announcement.Edit("New title", "New text", [department], Now.AddMinutes(1)));
            Assert.Equal(department.TargetId, Assert.Single(announcement.Targets).TargetId);

            ResultAssert.Succeeded(announcement.Publish(Now.AddMinutes(2)));
            var raised = Assert.IsType<AnnouncementPublished>(Assert.Single(announcement.DomainEvents));
            Assert.Equal(announcement.Id, raised.AnnouncementId);

            ResultAssert.Failed(announcement.Publish(Now.AddMinutes(3)), CommunicationErrors.InvalidState);
            ResultAssert.Failed(announcement.Edit("Again", "Again", [Everybody], Now.AddMinutes(3)), CommunicationErrors.InvalidState);
            Assert.Single(announcement.DomainEvents);
        }

        [Fact]
        public void A_draft_or_published_announcement_is_archived_once()
        {
            var announcement = NewAnnouncement();

            ResultAssert.Succeeded(announcement.Archive(Now));
            Assert.Equal(AnnouncementStatus.Archived, announcement.Status);
            ResultAssert.Failed(announcement.Archive(Now), CommunicationErrors.InvalidState);
            ResultAssert.Failed(announcement.Publish(Now), CommunicationErrors.InvalidState);
        }

        [Fact]
        public void A_thread_needs_a_subject_and_other_people()
        {
            var me = Guid.NewGuid();
            var other = Guid.NewGuid();

            ResultAssert.Failed(MessageThread.Create(Guid.Empty, "S", [other], Now), CommunicationErrors.ActorRequired);
            ResultAssert.Failed(MessageThread.Create(me, " ", [other], Now), CommunicationErrors.SubjectRequired);
            ResultAssert.Failed(MessageThread.Create(me, new string('x', MessageThread.SubjectMaxLength + 1), [other], Now), CommunicationErrors.SubjectTooLong);
            ResultAssert.Failed(MessageThread.Create(me, "S", [], Now), CommunicationErrors.RecipientsRequired);
            ResultAssert.Failed(MessageThread.Create(me, "S", [me, Guid.Empty], Now), CommunicationErrors.RecipientsRequired);
            ResultAssert.Failed(MessageThread.Create(me, "S", Enumerable.Range(0, MessageThread.MaxParticipants).Select(_ => Guid.NewGuid()), Now), CommunicationErrors.RecipientsTooMany);

            var thread = ResultAssert.Succeeded(MessageThread.Create(me, "S", [other, other, me], Now));
            Assert.Equal(2, thread.Participants.Count);
            Assert.True(thread.HasParticipant(me));
            Assert.False(thread.HasParticipant(Guid.NewGuid()));
        }

        [Fact]
        public void Writing_moves_the_thread_and_marks_it_read_for_the_writer_only()
        {
            var me = Guid.NewGuid();
            var other = Guid.NewGuid();
            var thread = ResultAssert.Succeeded(MessageThread.Create(me, "S", [other], Now));

            ResultAssert.Failed(thread.RecordMessage(Guid.NewGuid(), Now.AddMinutes(1)), CommunicationErrors.NotParticipant);
            ResultAssert.Succeeded(thread.RecordMessage(me, Now.AddMinutes(2)));

            Assert.Equal(Now.AddMinutes(2), thread.LastMessageAt);
            Assert.Equal(Now.AddMinutes(2), thread.ParticipantOf(me)!.LastReadAt);
            Assert.Null(thread.ParticipantOf(other)!.LastReadAt);

            ResultAssert.Succeeded(thread.MarkRead(other, Now.AddMinutes(3)));
            Assert.Equal(Now.AddMinutes(3), thread.ParticipantOf(other)!.LastReadAt);
            ResultAssert.Failed(thread.MarkRead(Guid.NewGuid(), Now), CommunicationErrors.NotParticipant);
        }

        [Fact]
        public void A_message_needs_text()
        {
            ResultAssert.Failed(Message.Create(Guid.Empty, Guid.NewGuid(), "Hi", Now), CommunicationErrors.ThreadNotFound);
            ResultAssert.Failed(Message.Create(Guid.NewGuid(), Guid.NewGuid(), "  ", Now), CommunicationErrors.MessageRequired);
            ResultAssert.Failed(Message.Create(Guid.NewGuid(), Guid.NewGuid(), new string('x', Message.BodyMaxLength + 1), Now), CommunicationErrors.MessageTooLong);
            Assert.Equal("Hi", ResultAssert.Succeeded(Message.Create(Guid.NewGuid(), Guid.NewGuid(), " Hi ", Now)).Body);
        }
    }

    public class AnnouncementHandlerTests
    {
        private static readonly PaginationQuery FirstPage = new();

        [Fact]
        public async Task The_right_on_every_target_is_needed_and_everybody_needs_the_whole_university()
        {
            var env = new CommunicationTestEnv();
            var program = new TargetSpec(AnnouncementTargetType.Program, env.Base.Program.Id);
            var everybody = new TargetSpec(AnnouncementTargetType.All, null);

            env.AsAuthor(new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Department, StudentServicesDepartment));
            Assert.Equal(AnnouncementStatus.Draft, ResultAssert.Succeeded(await env.AnnouncementHandler.CreateAsync("T", "B", [program], CommunicationTestEnv.Request)).Status);
            Assert.True((await env.AnnouncementHandler.CreateAsync("T", "B", [everybody], CommunicationTestEnv.Request)).IsFailure);
            Assert.True((await env.AnnouncementHandler.CreateAsync("T", "B", [program, new TargetSpec(AnnouncementTargetType.Program, Guid.NewGuid())], CommunicationTestEnv.Request)).IsFailure);

            env.AsAuthor(new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Department, Guid.NewGuid()));
            Assert.True((await env.AnnouncementHandler.CreateAsync("T", "B", [program], CommunicationTestEnv.Request)).IsFailure);

            env.AsAuthor(new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Global, null));
            Assert.Equal(AnnouncementStatus.Draft, ResultAssert.Succeeded(await env.AnnouncementHandler.CreateAsync("T", "B", [everybody], CommunicationTestEnv.Request)).Status);
        }

        [Fact]
        public async Task Only_the_author_edits_publishes_and_archives_and_a_published_one_is_final()
        {
            var env = new CommunicationTestEnv();
            var program = new TargetSpec(AnnouncementTargetType.Program, env.Base.Program.Id);
            var author = env.AsAuthor(new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Global, null));
            var draft = ResultAssert.Succeeded(await env.AnnouncementHandler.CreateAsync("Title", "Text", [program], CommunicationTestEnv.Request));

            env.AsAuthor(new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Global, null));
            ResultAssert.Failed(await env.AnnouncementHandler.PublishAsync(draft.Id, CommunicationTestEnv.Request), CommunicationErrors.AnnouncementNotFound);
            ResultAssert.Failed(await env.AnnouncementHandler.UpdateAsync(draft.Id, "x", "y", [program], CommunicationTestEnv.Request), CommunicationErrors.AnnouncementNotFound);
            ResultAssert.Failed(await env.AnnouncementHandler.ArchiveAsync(draft.Id, CommunicationTestEnv.Request), CommunicationErrors.AnnouncementNotFound);

            env.Base.AsUser(author, RoleNames.Instructor, [Permissions.Announcements.Read, Permissions.Announcements.Publish], new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Global, null));
            Assert.Equal("Changed", ResultAssert.Succeeded(await env.AnnouncementHandler.UpdateAsync(draft.Id, "Changed", "Text", [program], CommunicationTestEnv.Request)).Title);
            Assert.Equal(AnnouncementStatus.Published, ResultAssert.Succeeded(await env.AnnouncementHandler.PublishAsync(draft.Id, CommunicationTestEnv.Request)).Status);
            Assert.IsType<AnnouncementPublished>(Assert.Single(env.Announcements.Items.Single().DomainEvents));

            ResultAssert.Failed(await env.AnnouncementHandler.UpdateAsync(draft.Id, "Late", "Late", [program], CommunicationTestEnv.Request), CommunicationErrors.InvalidState);
            ResultAssert.Failed(await env.AnnouncementHandler.PublishAsync(draft.Id, CommunicationTestEnv.Request), CommunicationErrors.InvalidState);
            Assert.Equal(AnnouncementStatus.Archived, ResultAssert.Succeeded(await env.AnnouncementHandler.ArchiveAsync(draft.Id, CommunicationTestEnv.Request)).Status);
            Assert.Equal(4, env.Base.Rbac.Audit.Entries.Count(e => e.EntityName == nameof(Announcement)));
        }

        [Fact]
        public async Task A_student_reads_the_published_announcements_that_concern_them_only()
        {
            var env = new CommunicationTestEnv();
            var mine = env.SeedStudent();
            var program = new TargetSpec(AnnouncementTargetType.Program, env.Base.Program.Id);
            var elsewhere = new TargetSpec(AnnouncementTargetType.Program, Guid.NewGuid());
            var everybody = new TargetSpec(AnnouncementTargetType.All, null);

            env.AsAuthor(new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Global, null));
            var forMe = ResultAssert.Succeeded(await env.AnnouncementHandler.CreateAsync("For my program", "Text", [program], CommunicationTestEnv.Request));
            // A program that does not exist here cannot be a target of the handler, so this one is built and published directly.
            var forOthers = ResultAssert.Succeeded(Announcement.Create(Guid.NewGuid(), "For another program", "Text", [elsewhere], env.Base.Clock.UtcNow));
            ResultAssert.Succeeded(forOthers.Publish(env.Base.Clock.UtcNow));
            env.Announcements.Items.Add(forOthers);
            var forAll = ResultAssert.Succeeded(await env.AnnouncementHandler.CreateAsync("For all", "Text", [everybody], CommunicationTestEnv.Request));
            var draft = ResultAssert.Succeeded(await env.AnnouncementHandler.CreateAsync("Draft", "Text", [program], CommunicationTestEnv.Request));
            ResultAssert.Succeeded(await env.AnnouncementHandler.PublishAsync(forMe.Id, CommunicationTestEnv.Request));
            ResultAssert.Succeeded(await env.AnnouncementHandler.PublishAsync(forAll.Id, CommunicationTestEnv.Request));

            env.AsStudentReader(mine);
            var feed = ResultAssert.Succeeded(await env.AnnouncementHandler.FeedAsync(FirstPage));

            Assert.Equal(2, feed.TotalCount);
            Assert.Equal(new[] { forMe.Id, forAll.Id }.OrderBy(id => id), feed.Items.Select(a => a.Id).OrderBy(id => id));
            Assert.Equal(forMe.Id, ResultAssert.Succeeded(await env.AnnouncementHandler.GetAsync(forMe.Id)).Id);
            ResultAssert.Failed(await env.AnnouncementHandler.GetAsync(forOthers.Id), CommunicationErrors.AnnouncementNotFound);
            ResultAssert.Failed(await env.AnnouncementHandler.GetAsync(draft.Id), CommunicationErrors.AnnouncementNotFound);
        }

        [Fact]
        public async Task A_published_announcement_notifies_its_people_but_not_the_author_and_not_the_other_programs()
        {
            var env = new CommunicationTestEnv();
            var inProgram = env.SeedStudent();
            var also = env.SeedStudent();
            var elsewhere = env.SeedStudent(Guid.NewGuid());
            var program = new TargetSpec(AnnouncementTargetType.Program, env.Base.Program.Id);

            env.AsAuthor(new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Global, null));
            var created = ResultAssert.Succeeded(await env.AnnouncementHandler.CreateAsync("Registration opens", "Monday at nine.", [program], CommunicationTestEnv.Request));
            ResultAssert.Succeeded(await env.AnnouncementHandler.PublishAsync(created.Id, CommunicationTestEnv.Request));
            var raised = Assert.IsType<AnnouncementPublished>(Assert.Single(env.Announcements.Items.Single().DomainEvents));

            ResultAssert.Succeeded(await env.Notifier.HandleAsync(raised));

            Assert.Equal(2, env.Publisher.Sent.Count);
            Assert.Equal(new[] { inProgram.UserId!.Value, also.UserId!.Value }.OrderBy(id => id), env.Publisher.Sent.Select(n => n.UserId).OrderBy(id => id));
            Assert.DoesNotContain(env.Publisher.Sent, n => n.UserId == elsewhere.UserId);
            Assert.All(env.Publisher.Sent, n =>
            {
                Assert.Equal(UniCore.Application.Modules.Notifications.NotificationTypes.AnnouncementPublished, n.Type);
                Assert.Equal(raised.EventId, n.SourceEventId);
                Assert.Equal(created.Id, n.ReferenceId);
            });
        }

        [Fact]
        public async Task An_archived_announcement_notifies_nobody()
        {
            var env = new CommunicationTestEnv();
            env.SeedStudent();
            env.AsAuthor(new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Global, null));
            var created = ResultAssert.Succeeded(await env.AnnouncementHandler.CreateAsync("Title", "Text", [new TargetSpec(AnnouncementTargetType.All, null)], CommunicationTestEnv.Request));
            ResultAssert.Succeeded(await env.AnnouncementHandler.PublishAsync(created.Id, CommunicationTestEnv.Request));
            var raised = Assert.IsType<AnnouncementPublished>(Assert.Single(env.Announcements.Items.Single().DomainEvents));
            ResultAssert.Succeeded(await env.AnnouncementHandler.ArchiveAsync(created.Id, CommunicationTestEnv.Request));

            ResultAssert.Succeeded(await env.Notifier.HandleAsync(raised));

            Assert.Empty(env.Publisher.Sent);
        }

        private static Guid StudentServicesDepartment => UniCore.UnitTests.Modules.StudentServices.StudentServicesTestEnv.DepartmentId;
    }

    public class MessagingHandlerTests
    {
        private static readonly PaginationQuery FirstPage = new();

        [Fact]
        public async Task A_conversation_starts_with_active_people_and_its_first_message()
        {
            var env = new CommunicationTestEnv();
            var other = Guid.NewGuid();
            var me = env.AsMessenger();

            ResultAssert.Failed(await env.Messaging.StartAsync("Question", [other], "Hello", CommunicationTestEnv.Request), CommunicationErrors.RecipientNotFound);
            Assert.Empty(env.Threads.Items);

            env.Users.Active.Add(other);
            var started = ResultAssert.Succeeded(await env.Messaging.StartAsync("Question", [other], "Hello", CommunicationTestEnv.Request));

            Assert.Equal("Question", started.Subject);
            Assert.False(started.HasUnread);
            Assert.Equal(new[] { me, other }.OrderBy(id => id), started.ParticipantUserIds.OrderBy(id => id));
            Assert.Equal("Hello", Assert.Single(env.Messages.Items).Body);
        }

        [Fact]
        public async Task The_other_person_sees_it_unread_until_they_open_it()
        {
            var env = new CommunicationTestEnv();
            var other = Guid.NewGuid();
            env.Users.Active.Add(other);
            env.AsMessenger();
            var started = ResultAssert.Succeeded(await env.Messaging.StartAsync("Question", [other], "Hello", CommunicationTestEnv.Request));

            env.SignInAs(other);
            Assert.True(Assert.Single(ResultAssert.Succeeded(await env.Messaging.ListAsync(FirstPage)).Items).HasUnread);

            var opened = ResultAssert.Succeeded(await env.Messaging.OpenAsync(started.Id, FirstPage));
            Assert.Equal("Hello", Assert.Single(opened.Items).Body);
            Assert.False(Assert.Single(ResultAssert.Succeeded(await env.Messaging.ListAsync(FirstPage)).Items).HasUnread);

            env.Base.Clock.Advance(TimeSpan.FromMinutes(5));
            Assert.Equal("Answer", ResultAssert.Succeeded(await env.Messaging.SendAsync(started.Id, "Answer", CancellationToken.None)).Body);
            Assert.Equal(2, env.Messages.Items.Count);
        }

        [Fact]
        public async Task Somebody_outside_the_conversation_finds_nothing()
        {
            var env = new CommunicationTestEnv();
            var other = Guid.NewGuid();
            env.Users.Active.Add(other);
            env.AsMessenger();
            var started = ResultAssert.Succeeded(await env.Messaging.StartAsync("Private", [other], "Hello", CommunicationTestEnv.Request));

            env.AsMessenger();

            ResultAssert.Failed(await env.Messaging.OpenAsync(started.Id, FirstPage), CommunicationErrors.ThreadNotFound);
            ResultAssert.Failed(await env.Messaging.SendAsync(started.Id, "Hi", CancellationToken.None), CommunicationErrors.ThreadNotFound);
            Assert.Empty(ResultAssert.Succeeded(await env.Messaging.ListAsync(FirstPage)).Items);
            Assert.Single(env.Messages.Items);
        }

        [Fact]
        public async Task Messages_need_the_permission_and_text()
        {
            var env = new CommunicationTestEnv();
            var other = Guid.NewGuid();
            env.Users.Active.Add(other);
            env.Base.AsUser(Guid.NewGuid(), RoleNames.Student, [Permissions.Requests.Read], new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Department, Guid.NewGuid()));

            Assert.True((await env.Messaging.StartAsync("S", [other], "Hello", CommunicationTestEnv.Request)).IsFailure);
            Assert.True((await env.Messaging.ListAsync(FirstPage)).IsFailure);

            env.AsMessenger();
            ResultAssert.Failed(await env.Messaging.StartAsync("S", [other], " ", CommunicationTestEnv.Request), CommunicationErrors.MessageRequired);
            Assert.Empty(env.Threads.Items);
        }
    }
}
