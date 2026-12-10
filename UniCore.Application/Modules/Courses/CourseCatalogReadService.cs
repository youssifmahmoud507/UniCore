using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Courses.Specifications;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Courses;

namespace UniCore.Application.Modules.Courses
{
    // Implements the read contract for the other modules. No permission checks (the callers are services, not users).
    public sealed class CourseCatalogReadService(IAggregateRepository<Course> courses, IAggregateRepository<CourseVersion> versions) : ICourseCatalogReadService
    {
        private readonly IAggregateRepository<Course> _courses = courses;
        private readonly IAggregateRepository<CourseVersion> _versions = versions;

        private static CourseVersionInfo ToInfo(CourseVersion v, Course c)
            => new(v.Id, c.Id, c.Code, c.DepartmentId, v.VersionNumber, v.Title, v.Credits, v.LectureHours, v.PracticalHours, v.Status, v.EffectiveFrom, v.EffectiveTo);

        public async Task<Result<CourseInfo>> GetCourseAsync(Guid courseId, CancellationToken cancellationToken = default)
        {
            var course = await _courses.GetByIdAsync(courseId, cancellationToken);

            return course is null ? CoursesErrors.CourseNotFound : new CourseInfo(course.Id, course.DepartmentId, course.Code, course.Title, course.CourseType, course.IsActive);
        }

        public async Task<Result<CourseVersionInfo>> GetVersionAsync(Guid courseVersionId, CancellationToken cancellationToken = default)
        {
            var version = await _versions.GetByIdAsync(courseVersionId, cancellationToken);
            if (version is null)
            {
                return CoursesErrors.VersionNotFound;
            }

            var course = await _courses.GetByIdAsync(version.CourseId, cancellationToken);

            return course is null ? CoursesErrors.CourseNotFound : ToInfo(version, course);
        }

        public async Task<Result<CourseVersionInfo>> GetEffectiveVersionAsync(Guid courseId, DateOnly date, CancellationToken cancellationToken = default)
        {
            var course = await _courses.GetByIdAsync(courseId, cancellationToken);
            if (course is null)
            {
                return CoursesErrors.CourseNotFound;
            }

            var version = await _versions.FirstOrDefaultAsync(new CourseEffectiveVersionSpecification(courseId, date), cancellationToken);

            return version is null ? CoursesErrors.VersionNotFound : ToInfo(version, course);
        }

        public async Task<Result<IReadOnlyDictionary<Guid, CourseVersionInfo>>> GetVersionsAsync(IReadOnlyCollection<Guid> courseVersionIds, CancellationToken cancellationToken = default)
        {
            var ids = courseVersionIds.Distinct().ToList();
            if (ids.Count == 0)
            {
                return Result<IReadOnlyDictionary<Guid, CourseVersionInfo>>.Ok(new Dictionary<Guid, CourseVersionInfo>());
            }

            var foundVersions = await _versions.ListAsync(new CourseVersionsByIdsSpecification(ids), cancellationToken);
            var courseIds = foundVersions.Select(v => v.CourseId).Distinct().ToList();
            var foundCourses = (await _courses.ListAsync(new CoursesByIdsSpecification(courseIds), cancellationToken)).ToDictionary(c => c.Id);

            var result = new Dictionary<Guid, CourseVersionInfo>();
            foreach (var version in foundVersions)
            {
                // A version whose course is missing is left out, like a missing version.
                if (foundCourses.TryGetValue(version.CourseId, out var course))
                {
                    result[version.Id] = ToInfo(version, course);
                }
            }

            return Result<IReadOnlyDictionary<Guid, CourseVersionInfo>>.Ok(result);
        }

        public async Task<Result<IReadOnlyDictionary<Guid, CourseInfo>>> GetCoursesAsync(IReadOnlyCollection<Guid> courseIds, CancellationToken cancellationToken = default)
        {
            var ids = courseIds.Distinct().ToList();
            if (ids.Count == 0)
            {
                return Result<IReadOnlyDictionary<Guid, CourseInfo>>.Ok(new Dictionary<Guid, CourseInfo>());
            }

            var found = await _courses.ListAsync(new CoursesByIdsSpecification(ids), cancellationToken);

            IReadOnlyDictionary<Guid, CourseInfo> result = found.ToDictionary(c => c.Id, c => new CourseInfo(c.Id, c.DepartmentId, c.Code, c.Title, c.CourseType, c.IsActive));

            return Result<IReadOnlyDictionary<Guid, CourseInfo>>.Ok(result);
        }
    }
}
