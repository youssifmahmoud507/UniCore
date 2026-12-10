using UniCore.Application.Common.Abstractions;
using UniCore.Application.Modules.Communication;
using UniCore.Application.Modules.Courses;
using UniCore.Application.Modules.Documents;
using UniCore.Application.Modules.Notifications;
using UniCore.Application.Modules.Offerings;
using UniCore.Application.Modules.Registrations;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Communication;
using UniCore.Domain.Modules.Identity;
using UniCore.Domain.Modules.Registrations;
using UniCore.Domain.Modules.Students;
using UniCore.Domain.Modules.University;
using UniCore.UnitTests.Common;
using UniCore.UnitTests.Modules.Admissions;
using UniCore.UnitTests.Modules.Identity;
using UniCore.UnitTests.Modules.StudentServices;
using UniCore.UnitTests.Modules.University;

namespace UniCore.UnitTests.Modules.Communication
{
    // The notification publisher of Developer 2, answered in memory: it records what was asked.
    internal sealed class FakeNotificationPublisher : INotificationPublisher
    {
        public List<NotificationRequest> Sent { get; } = [];

        public Task<Result<NotificationPublishResult>> PublishAsync(NotificationRequest request, CancellationToken cancellationToken = default)
        {
            Sent.Add(request);

            return Task.FromResult(Result<NotificationPublishResult>.Ok(new NotificationPublishResult(true, true, false)));
        }
    }

    internal sealed class FakeUsers : IUserDirectory
    {
        public HashSet<Guid> Active { get; } = [];

        public Task<bool> IsActiveAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(Active.Contains(userId));
    }

    // Nobody is enrolled in anything in these tests: sections and courses are not the point.
    internal sealed class FakeEnrollments : IEnrollmentReadService
    {
        public Task<Result<IReadOnlyList<EnrollmentInfo>>> GetStudentEnrollmentsAsync(Guid studentId, Guid semesterId, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<IReadOnlyList<EnrollmentInfo>>.Ok([]));

        public Task<Result<IReadOnlyList<SectionRosterEntry>>> GetRosterAsync(Guid courseSectionId, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<IReadOnlyList<SectionRosterEntry>>.Ok([]));
    }

    internal sealed class NoCourses : ICourseCatalogReadService
    {
        private static readonly Error Missing = Error.NotFound("TEST_COURSE_MISSING", "No course in this test.");

        public Task<Result<CourseInfo>> GetCourseAsync(Guid courseId, CancellationToken cancellationToken = default) => Task.FromResult(Result<CourseInfo>.Fail(Missing));

        public Task<Result<CourseVersionInfo>> GetVersionAsync(Guid courseVersionId, CancellationToken cancellationToken = default) => Task.FromResult(Result<CourseVersionInfo>.Fail(Missing));

        public Task<Result<CourseVersionInfo>> GetEffectiveVersionAsync(Guid courseId, DateOnly date, CancellationToken cancellationToken = default) => Task.FromResult(Result<CourseVersionInfo>.Fail(Missing));

        public Task<Result<IReadOnlyDictionary<Guid, CourseVersionInfo>>> GetVersionsAsync(IReadOnlyCollection<Guid> courseVersionIds, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<IReadOnlyDictionary<Guid, CourseVersionInfo>>.Ok(new Dictionary<Guid, CourseVersionInfo>()));

        public Task<Result<IReadOnlyDictionary<Guid, CourseInfo>>> GetCoursesAsync(IReadOnlyCollection<Guid> courseIds, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<IReadOnlyDictionary<Guid, CourseInfo>>.Ok(new Dictionary<Guid, CourseInfo>()));
    }

    internal sealed class NoOfferings : IOfferingReadService
    {
        private static readonly Error Missing = Error.NotFound("TEST_OFFERING_MISSING", "No offering in this test.");

        public Task<Result<OfferingInfo>> GetOfferingAsync(Guid offeringId, CancellationToken cancellationToken = default) => Task.FromResult(Result<OfferingInfo>.Fail(Missing));

        public Task<Result<SectionInfo>> GetSectionAsync(Guid sectionId, CancellationToken cancellationToken = default) => Task.FromResult(Result<SectionInfo>.Fail(Missing));

        public Task<Result<IReadOnlyList<SectionInstructorInfo>>> GetActiveInstructorsAsync(Guid sectionId, CancellationToken cancellationToken = default)
            => Task.FromResult(Result<IReadOnlyList<SectionInstructorInfo>>.Ok([]));
    }

    internal sealed class CommunicationTestEnv
    {
        public static readonly RequestInfo Request = new("127.0.0.1", "tests");

        public StudentServicesTestEnv Base { get; } = new();
        public FakeAggregateRepository<Announcement> Announcements { get; } = new();
        public FakeAggregateRepository<MessageThread> Threads { get; } = new();
        public FakeAggregateRepository<Message> Messages { get; } = new();
        public FakeAggregateRepository<Registration> Registrations { get; } = new();
        public FakeEntityRepository<Faculty> Faculties { get; } = new();
        public FakeEntityRepository<Department> Departments { get; } = new();
        public FakeNotificationPublisher Publisher { get; } = new();
        public FakeUsers Users { get; } = new();

        public AnnouncementAudienceResolver Audience { get; }
        public AnnouncementHandler AnnouncementHandler { get; }
        public AnnouncementPublishedNotificationHandler Notifier { get; }
        public MessagingHandler Messaging { get; }

        public CommunicationTestEnv()
        {
            var access = new AnnouncementAccess(Base.Rbac.Authorizer, Faculties, Departments, Base.Programs, new NoCourses(), new NoOfferings());
            Audience = new AnnouncementAudienceResolver(Base.Students, Registrations, Departments, Base.Programs, new FakeEnrollments());
            AnnouncementHandler = new AnnouncementHandler(access, Audience, Announcements, Base.Students, Base.Rbac.User, Base.Rbac.Uow, Base.Clock, Base.Rbac.Audit);
            Notifier = new AnnouncementPublishedNotificationHandler(Announcements, Audience, Publisher);
            Messaging = new MessagingHandler(Base.Rbac.Authorizer, Threads, Messages, Users, Base.Rbac.User, Base.Rbac.Uow, Base.Clock, Base.Rbac.Audit);
        }

        public Student SeedStudent(Guid? programId = null)
        {
            if (programId is null)
            {
                return Base.SeedStudent();
            }

            var student = ResultAssert.Succeeded(Student.Create(
                Guid.NewGuid(), "2023CS" + Random.Shared.Next(1000, 9999), new DateOnly(2023, 9, 1), null, Guid.NewGuid(), programId.Value, Guid.NewGuid(), null, Base.Clock.UtcNow));
            ResultAssert.Succeeded(student.LinkAccount(Guid.NewGuid(), Base.Clock.UtcNow));
            Base.Students.Items.Add(student);

            return student;
        }

        public Guid AsAuthor(params ScopeGrant[] grants)
        {
            var userId = Guid.NewGuid();
            Base.AsUser(userId, RoleNames.Instructor, [Permissions.Announcements.Read, Permissions.Announcements.Publish, Permissions.Messages.Use], grants);

            return userId;
        }

        public void AsStudentReader(Student student)
            => Base.AsUser(student.UserId!.Value, RoleNames.Student, [Permissions.Announcements.Read, Permissions.Messages.Use], new ScopeGrant(ScopeType.Department, Guid.NewGuid()));

        public Guid AsMessenger()
        {
            var userId = Guid.NewGuid();
            Users.Active.Add(userId);
            Base.AsUser(userId, RoleNames.Student, [Permissions.Messages.Use], new ScopeGrant(ScopeType.Department, Guid.NewGuid()));

            return userId;
        }

        public void SignInAs(Guid userId)
            => Base.AsUser(userId, RoleNames.Student, [Permissions.Messages.Use], new ScopeGrant(ScopeType.Department, Guid.NewGuid()));
    }
}
