using UniCore.Application.Modules.AcademicRealtime;
using UniCore.Domain.Modules.Communication;
using UniCore.Domain.Modules.Grading;
using UniCore.Domain.Modules.Identity;
using UniCore.Domain.Modules.Registrations;
using UniCore.UnitTests.Common;
using UniCore.UnitTests.Modules.Communication;
using UniCore.UnitTests.Modules.StudentServices;

namespace UniCore.UnitTests.Modules.AcademicRealtime
{
    // The SignalR sender of Infrastructure, answered in memory: it records what would be pushed to whom.
    internal sealed class FakeRealtimeSender : IAcademicRealtimeSender
    {
        public List<(Guid UserId, AcademicUpdate Update)> Sent { get; } = [];

        public Task SendAsync(Guid userId, AcademicUpdate update, CancellationToken cancellationToken = default)
        {
            Sent.Add((userId, update));

            return Task.CompletedTask;
        }
    }

    public class AcademicRealtimeTests
    {
        private static readonly DateTimeOffset Now = new(2027, 6, 20, 9, 0, 0, TimeSpan.Zero);

        [Fact]
        public async Task Enrolling_dropping_and_withdrawing_signal_the_student_with_the_right_kind()
        {
            var env = new StudentServicesTestEnv();
            var student = env.SeedStudent();
            var sender = new FakeRealtimeSender();
            var publisher = new AcademicRealtimePublisher(sender, env.Students);
            var enrollmentId = Guid.NewGuid();

            ResultAssert.Succeeded(await new EnrollmentCreatedRealtimeHandler(publisher).HandleAsync(
                new EnrollmentCreated(Guid.NewGuid(), Now, Guid.NewGuid(), enrollmentId, student.Id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3)));
            ResultAssert.Succeeded(await new EnrollmentDroppedRealtimeHandler(publisher).HandleAsync(
                new EnrollmentDropped(Guid.NewGuid(), Now, Guid.NewGuid(), enrollmentId, student.Id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, false)));
            ResultAssert.Succeeded(await new EnrollmentDroppedRealtimeHandler(publisher).HandleAsync(
                new EnrollmentDropped(Guid.NewGuid(), Now, Guid.NewGuid(), enrollmentId, student.Id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, true)));

            Assert.All(sender.Sent, s => Assert.Equal(student.UserId, s.UserId));
            Assert.Equal(
                new[] { AcademicUpdateKinds.RegistrationEnrolled, AcademicUpdateKinds.RegistrationDropped, AcademicUpdateKinds.RegistrationWithdrawn },
                sender.Sent.Select(s => s.Update.Kind));
            Assert.All(sender.Sent, s => Assert.Equal(enrollmentId, s.Update.ReferenceId));
        }

        [Fact]
        public async Task A_published_or_corrected_grade_signals_the_student_without_any_mark()
        {
            var env = new StudentServicesTestEnv();
            var student = env.SeedStudent();
            var sender = new FakeRealtimeSender();
            var publisher = new AcademicRealtimePublisher(sender, env.Students);
            var gradeId = Guid.NewGuid();

            ResultAssert.Succeeded(await new GradePublishedRealtimeHandler(publisher).HandleAsync(
                new GradePublished(Guid.NewGuid(), Now, gradeId, Guid.NewGuid(), student.Id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, 71m, "B-", 2.7m, true)));
            ResultAssert.Succeeded(await new GradeCorrectedRealtimeHandler(publisher).HandleAsync(
                new GradeCorrected(Guid.NewGuid(), Now, gradeId, Guid.NewGuid(), student.Id, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, 71m, "B-", 80m, "B+", 3.3m, true)));

            Assert.Equal(new[] { AcademicUpdateKinds.GradePublished, AcademicUpdateKinds.GradeCorrected }, sender.Sent.Select(s => s.Update.Kind));
            Assert.All(sender.Sent, s =>
            {
                Assert.Equal("Grade", s.Update.ReferenceType);
                Assert.Equal(gradeId, s.Update.ReferenceId);
            });
        }

        [Fact]
        public async Task A_student_without_an_account_or_an_unknown_student_gets_nothing()
        {
            var env = new StudentServicesTestEnv();
            var sender = new FakeRealtimeSender();
            var publisher = new AcademicRealtimePublisher(sender, env.Students);

            ResultAssert.Succeeded(await publisher.ToStudentAsync(Guid.NewGuid(), new AcademicUpdate(AcademicUpdateKinds.GradePublished, "Grade", Guid.NewGuid(), Now), default));

            Assert.Empty(sender.Sent);
        }

        [Fact]
        public async Task A_published_announcement_signals_its_people_but_not_the_author_or_other_programs()
        {
            var env = new CommunicationTestEnv();
            var inProgram = env.SeedStudent();
            var elsewhere = env.SeedStudent(Guid.NewGuid());
            var sender = new FakeRealtimeSender();
            var handler = new AnnouncementPublishedRealtimeHandler(env.Announcements, env.Audience, new AcademicRealtimePublisher(sender, env.Base.Students));

            env.AsAuthor(new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Global, null));
            var created = ResultAssert.Succeeded(await env.AnnouncementHandler.CreateAsync("Title", "Text", [new TargetSpec(AnnouncementTargetType.Program, env.Base.Program.Id)], CommunicationTestEnv.Request));
            ResultAssert.Succeeded(await env.AnnouncementHandler.PublishAsync(created.Id, CommunicationTestEnv.Request));
            var raised = Assert.IsType<AnnouncementPublished>(Assert.Single(env.Announcements.Items.Single().DomainEvents));

            ResultAssert.Succeeded(await handler.HandleAsync(raised));

            var sent = Assert.Single(sender.Sent);
            Assert.Equal(inProgram.UserId, sent.UserId);
            Assert.NotEqual(elsewhere.UserId, sent.UserId);
            Assert.Equal(AcademicUpdateKinds.AnnouncementPublished, sent.Update.Kind);
            Assert.Equal(created.Id, sent.Update.ReferenceId);
        }

        [Fact]
        public async Task An_archived_announcement_signals_nobody()
        {
            var env = new CommunicationTestEnv();
            env.SeedStudent();
            var sender = new FakeRealtimeSender();
            var handler = new AnnouncementPublishedRealtimeHandler(env.Announcements, env.Audience, new AcademicRealtimePublisher(sender, env.Base.Students));

            env.AsAuthor(new UniCore.Application.Common.Abstractions.ScopeGrant(ScopeType.Global, null));
            var created = ResultAssert.Succeeded(await env.AnnouncementHandler.CreateAsync("Title", "Text", [new TargetSpec(AnnouncementTargetType.All, null)], CommunicationTestEnv.Request));
            ResultAssert.Succeeded(await env.AnnouncementHandler.PublishAsync(created.Id, CommunicationTestEnv.Request));
            var raised = Assert.IsType<AnnouncementPublished>(Assert.Single(env.Announcements.Items.Single().DomainEvents));
            ResultAssert.Succeeded(await env.AnnouncementHandler.ArchiveAsync(created.Id, CommunicationTestEnv.Request));

            ResultAssert.Succeeded(await handler.HandleAsync(raised));

            Assert.Empty(sender.Sent);
        }
    }
}
