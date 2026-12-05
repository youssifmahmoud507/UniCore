using UniCore.Application.Common.Pagination;
using UniCore.Application.Common.Specifications;
using UniCore.Domain.Modules.Attendance;
using UniCore.Domain.Modules.Students;

namespace UniCore.Application.Modules.AcademicJobs
{
    // Attendance sessions closed since a date: the sections that may need a new warning.
    public sealed class RecentlyClosedSessionsPageSpecification : Specification<AttendanceSession>
    {
        public RecentlyClosedSessionsPageSpecification(DateTimeOffset since, int page, int pageSize)
        {
            SetCriteria(s => s.Status == AttendanceSessionStatus.Closed && s.ClosedAt != null && s.ClosedAt >= since);
            ApplyOrderBy(s => s.Id);
            ApplyPaging(new PaginationQuery(page, pageSize));
        }
    }

    // Active students a page at a time, tracked (the job updates the standing).
    public sealed class ActiveStudentsPageSpecification : Specification<Student>
    {
        public ActiveStudentsPageSpecification(int page, int pageSize)
        {
            SetCriteria(s => s.AcademicStatus == StudentAcademicStatus.Active);
            AddInclude("Profile");
            ApplyOrderBy(s => s.StudentNumber);
            UseTracking();
            ApplyPaging(new PaginationQuery(page, pageSize));
        }
    }
}
