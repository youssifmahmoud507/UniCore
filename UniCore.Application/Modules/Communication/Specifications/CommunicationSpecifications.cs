using UniCore.Application.Common.Pagination;
using UniCore.Application.Common.Specifications;
using UniCore.Domain.Modules.Communication;
using UniCore.Domain.Modules.Registrations;
using UniCore.Domain.Modules.Students;
using UniCore.Domain.Modules.University;

namespace UniCore.Application.Modules.Communication.Specifications
{
    public sealed class AnnouncementByIdSpecification : Specification<Announcement>
    {
        public AnnouncementByIdSpecification(Guid id, bool tracking = false)
        {
            SetCriteria(a => a.Id == id);
            AddInclude("Targets");

            if (tracking)
            {
                UseTracking();
            }
        }
    }

    // The announcements one author wrote, newest change first.
    public sealed class AnnouncementsOfAuthorSpecification : Specification<Announcement>
    {
        public AnnouncementsOfAuthorSpecification(PaginationQuery query, Guid authorUserId, AnnouncementStatus? status)
        {
            SetCriteria(a => a.AuthorUserId == authorUserId && (status == null || a.Status == status));
            AddInclude("Targets");
            ApplyOrderByDescending(a => a.UpdatedAt);
            ApplyPaging(query);
        }
    }

    public sealed class AnnouncementsOfAuthorCountSpecification : Specification<Announcement>
    {
        public AnnouncementsOfAuthorCountSpecification(Guid authorUserId, AnnouncementStatus? status)
            => SetCriteria(a => a.AuthorUserId == authorUserId && (status == null || a.Status == status));
    }

    // The newest published announcements. The feed keeps the ones that concern the reader (see AnnouncementAudienceResolver).
    public sealed class RecentPublishedAnnouncementsSpecification : Specification<Announcement>
    {
        public const int Window = 100;

        public RecentPublishedAnnouncementsSpecification()
        {
            SetCriteria(a => a.Status == AnnouncementStatus.Published);
            AddInclude("Targets");
            ApplyOrderByDescending(a => a.PublishedAt);
            ApplyPaging(new PaginationQuery(1, Window));
        }
    }

    public sealed class ActiveStudentsSpecification : Specification<Student>
    {
        public ActiveStudentsSpecification() => SetCriteria(s => s.AcademicStatus == StudentAcademicStatus.Active);
    }

    // Active students whose open program is one of these.
    public sealed class ActiveStudentsOfProgramsSpecification : Specification<Student>
    {
        public ActiveStudentsOfProgramsSpecification(IReadOnlyCollection<Guid> programIds)
            => SetCriteria(s => s.AcademicStatus == StudentAcademicStatus.Active && s.ProgramHistory.Any(h => h.EndDate == null && programIds.Contains(h.AcademicProgramId)));
    }

    public sealed class ActiveStudentsByIdsSpecification : Specification<Student>
    {
        public ActiveStudentsByIdsSpecification(IReadOnlyCollection<Guid> studentIds)
            => SetCriteria(s => s.AcademicStatus == StudentAcademicStatus.Active && studentIds.Contains(s.Id));
    }

    public sealed class ProgramsOfDepartmentsSpecification : Specification<AcademicProgram>
    {
        public ProgramsOfDepartmentsSpecification(IReadOnlyCollection<Guid> departmentIds)
            => SetCriteria(p => departmentIds.Contains(p.DepartmentId));
    }

    // Registrations that hold a current (Registered) enrollment in the course, in any section.
    public sealed class RegistrationsWithCourseSpecification : Specification<Registration>
    {
        public RegistrationsWithCourseSpecification(Guid courseId)
        {
            SetCriteria(r => r.Enrollments.Any(e => e.CourseId == courseId && e.Status == EnrollmentStatus.Registered));
            AddInclude("Enrollments");
        }
    }

    public sealed class RegistrationsOfStudentWithEnrollmentsSpecification : Specification<Registration>
    {
        public RegistrationsOfStudentWithEnrollmentsSpecification(Guid studentId)
        {
            SetCriteria(r => r.StudentId == studentId);
            AddInclude("Enrollments");
        }
    }

    public sealed class MessageThreadByIdSpecification : Specification<MessageThread>
    {
        public MessageThreadByIdSpecification(Guid id, bool tracking = false)
        {
            SetCriteria(t => t.Id == id);
            AddInclude("Participants");

            if (tracking)
            {
                UseTracking();
            }
        }
    }

    public sealed class MessageThreadsOfUserSpecification : Specification<MessageThread>
    {
        public MessageThreadsOfUserSpecification(PaginationQuery query, Guid userId)
        {
            SetCriteria(t => t.Participants.Any(p => p.UserId == userId));
            AddInclude("Participants");
            ApplyOrderByDescending(t => t.LastMessageAt);
            ApplyPaging(query);
        }
    }

    public sealed class MessageThreadsOfUserCountSpecification : Specification<MessageThread>
    {
        public MessageThreadsOfUserCountSpecification(Guid userId)
            => SetCriteria(t => t.Participants.Any(p => p.UserId == userId));
    }

    public sealed class MessagesOfThreadSpecification : Specification<Message>
    {
        public MessagesOfThreadSpecification(PaginationQuery query, Guid threadId)
        {
            SetCriteria(m => m.ThreadId == threadId);
            ApplyOrderByDescending(m => m.SentAt);
            ApplyPaging(query);
        }
    }

    public sealed class MessagesOfThreadCountSpecification : Specification<Message>
    {
        public MessagesOfThreadCountSpecification(Guid threadId) => SetCriteria(m => m.ThreadId == threadId);
    }
}
