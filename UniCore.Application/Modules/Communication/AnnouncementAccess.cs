using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Courses;
using UniCore.Application.Modules.Identity;
using UniCore.Application.Modules.Offerings;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Communication;
using UniCore.Domain.Modules.Identity;
using UniCore.Domain.Modules.University;

namespace UniCore.Application.Modules.Communication
{
    // Who may publish to a target. Each target is checked on its own, so a mixed list needs the right on every part:
    // everybody -> the whole university; a faculty, department or program -> that faculty or the department; a course -> the
    // department of the course; a section -> the section (an instructor of it) or the department of its course.
    // A target that does not exist is "not found". Permission alone comes first.
    public sealed class AnnouncementAccess(
        IPermissionAuthorizer authorizer, IRepository<Faculty> faculties, IRepository<Department> departments, IRepository<AcademicProgram> programs,
        ICourseCatalogReadService catalog, IOfferingReadService offerings)
    {
        private readonly IPermissionAuthorizer _authorizer = authorizer;
        private readonly IRepository<Faculty> _faculties = faculties;
        private readonly IRepository<Department> _departments = departments;
        private readonly IRepository<AcademicProgram> _programs = programs;
        private readonly ICourseCatalogReadService _catalog = catalog;
        private readonly IOfferingReadService _offerings = offerings;

        public Task<Result> RequireAsync(string permission, CancellationToken cancellationToken)
            => _authorizer.AuthorizeAsync(permission, null, cancellationToken);

        public async Task<Result> AuthorizeTargetsAsync(IEnumerable<TargetSpec> targets, CancellationToken cancellationToken)
        {
            foreach (var target in targets)
            {
                var allowed = await AuthorizeTargetAsync(target, cancellationToken);
                if (allowed.IsFailure)
                {
                    return allowed;
                }
            }

            return Result.Ok();
        }

        private async Task<Result> AuthorizeTargetAsync(TargetSpec target, CancellationToken cancellationToken)
        {
            if (target.Type == AnnouncementTargetType.All)
            {
                return await _authorizer.AuthorizeAsync(Permissions.Announcements.Publish, new ResourceContext(ScopeType.Global), cancellationToken);
            }

            if (target.TargetId is not { } id)
            {
                return Result.Fail(CommunicationErrors.TargetInvalid);
            }

            switch (target.Type)
            {
                case AnnouncementTargetType.Faculty:
                    return await _faculties.GetByIdAsync(id, cancellationToken) is null
                        ? Result.Fail(CommunicationErrors.TargetNotFound)
                        : await InScopeAsync(ScopeType.Faculty, id, cancellationToken);

                case AnnouncementTargetType.Department:
                    return await _departments.GetByIdAsync(id, cancellationToken) is null
                        ? Result.Fail(CommunicationErrors.TargetNotFound)
                        : await InScopeAsync(ScopeType.Department, id, cancellationToken);

                case AnnouncementTargetType.Program:
                    var program = await _programs.GetByIdAsync(id, cancellationToken);
                    return program is null
                        ? Result.Fail(CommunicationErrors.TargetNotFound)
                        : await InScopeAsync(ScopeType.Department, program.DepartmentId, cancellationToken);

                case AnnouncementTargetType.Course:
                    var course = await _catalog.GetCourseAsync(id, cancellationToken);
                    return course.TryGetValue(out var courseInfo)
                        ? await InScopeAsync(ScopeType.Department, courseInfo.DepartmentId, cancellationToken)
                        : Result.Fail(CommunicationErrors.TargetNotFound);

                case AnnouncementTargetType.Section:
                    return await AuthorizeSectionAsync(id, cancellationToken);

                default:
                    return Result.Fail(CommunicationErrors.TargetInvalid);
            }
        }

        private async Task<Result> AuthorizeSectionAsync(Guid sectionId, CancellationToken cancellationToken)
        {
            var section = await _offerings.GetSectionAsync(sectionId, cancellationToken);
            if (!section.TryGetValue(out var info))
            {
                return Result.Fail(CommunicationErrors.TargetNotFound);
            }

            var bySection = await InScopeAsync(ScopeType.Section, sectionId, cancellationToken);
            if (bySection.IsSuccess)
            {
                return bySection;
            }

            var version = await _catalog.GetVersionAsync(info.CourseVersionId, cancellationToken);
            if (!version.TryGetValue(out var courseVersion))
            {
                return Result.Fail(CommunicationErrors.TargetNotFound);
            }

            var byDepartment = await InScopeAsync(ScopeType.Department, courseVersion.DepartmentId, cancellationToken);

            return byDepartment.IsSuccess ? byDepartment : bySection;
        }

        private Task<Result> InScopeAsync(ScopeType scope, Guid scopeId, CancellationToken cancellationToken)
            => _authorizer.AuthorizeAsync(Permissions.Announcements.Publish, ResourceContext.InScope(scope, scopeId), cancellationToken);
    }
}
