using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Communication.Specifications;
using UniCore.Application.Modules.Registrations;
using UniCore.Application.Modules.University.Specifications;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Communication;
using UniCore.Domain.Modules.Registrations;
using UniCore.Domain.Modules.Students;
using UniCore.Domain.Modules.University;

namespace UniCore.Application.Modules.Communication
{
    // Turns the targets of an announcement into people (the students' login accounts), and the other way round: which targets
    // concern one student. Only active students count; a student without an account has nobody to tell.
    // Every module is reached through its own repository or contract: no table of another module is read directly.
    public sealed class AnnouncementAudienceResolver(
        IAggregateRepository<Student> students, IAggregateRepository<Registration> registrations, IRepository<Department> departments,
        IRepository<AcademicProgram> programs, IEnrollmentReadService enrollments)
    {
        private readonly IAggregateRepository<Student> _students = students;
        private readonly IAggregateRepository<Registration> _registrations = registrations;
        private readonly IRepository<Department> _departments = departments;
        private readonly IRepository<AcademicProgram> _programs = programs;
        private readonly IEnrollmentReadService _enrollments = enrollments;

        // What one student belongs to. The feed compares the targets of each announcement with it.
        public sealed record AudienceProfile(IReadOnlySet<Guid> FacultyIds, IReadOnlySet<Guid> DepartmentIds, IReadOnlySet<Guid> ProgramIds, IReadOnlySet<Guid> CourseIds, IReadOnlySet<Guid> SectionIds)
        {
            public static readonly AudienceProfile Empty = new(new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());

            public bool Matches(Announcement announcement)
                => announcement.Targets.Any(t => t.TargetType switch
                {
                    AnnouncementTargetType.All => true,
                    AnnouncementTargetType.Faculty => t.TargetId is { } f && FacultyIds.Contains(f),
                    AnnouncementTargetType.Department => t.TargetId is { } d && DepartmentIds.Contains(d),
                    AnnouncementTargetType.Program => t.TargetId is { } p && ProgramIds.Contains(p),
                    AnnouncementTargetType.Course => t.TargetId is { } c && CourseIds.Contains(c),
                    AnnouncementTargetType.Section => t.TargetId is { } s && SectionIds.Contains(s),
                    _ => false
                });
        }

        // The user ids of everybody the announcement is for.
        public async Task<Result<IReadOnlyList<Guid>>> ResolveUserIdsAsync(Announcement announcement, CancellationToken cancellationToken)
        {
            var userIds = new HashSet<Guid>();
            var programIds = new HashSet<Guid>();
            var departmentIds = new HashSet<Guid>();
            var studentIds = new HashSet<Guid>();

            foreach (var target in announcement.Targets)
            {
                switch (target.TargetType)
                {
                    case AnnouncementTargetType.All:
                        var everybody = await _students.ListAsync(new ActiveStudentsSpecification(), cancellationToken);
                        userIds.UnionWith(everybody.Where(s => s.UserId.HasValue).Select(s => s.UserId!.Value));
                        break;

                    case AnnouncementTargetType.Faculty when target.TargetId is { } facultyId:
                        var inFaculty = await _departments.ListAsync(new ActiveDepartmentsOfFacultySpecification(facultyId), cancellationToken);
                        departmentIds.UnionWith(inFaculty.Select(d => d.Id));
                        break;

                    case AnnouncementTargetType.Department when target.TargetId is { } departmentId:
                        departmentIds.Add(departmentId);
                        break;

                    case AnnouncementTargetType.Program when target.TargetId is { } programId:
                        programIds.Add(programId);
                        break;

                    case AnnouncementTargetType.Course when target.TargetId is { } courseId:
                        var registered = await _registrations.ListAsync(new RegistrationsWithCourseSpecification(courseId), cancellationToken);
                        studentIds.UnionWith(registered.Select(r => r.StudentId));
                        break;

                    case AnnouncementTargetType.Section when target.TargetId is { } sectionId:
                        var roster = await _enrollments.GetRosterAsync(sectionId, cancellationToken);
                        if (!roster.TryGetValue(out var entries))
                        {
                            return Result<IReadOnlyList<Guid>>.Fail(roster.Errors);
                        }

                        studentIds.UnionWith(entries.Select(e => e.StudentId));
                        break;
                }
            }

            if (departmentIds.Count > 0)
            {
                var ofDepartments = await _programs.ListAsync(new ProgramsOfDepartmentsSpecification(departmentIds), cancellationToken);
                programIds.UnionWith(ofDepartments.Select(p => p.Id));
            }

            if (programIds.Count > 0)
            {
                var inPrograms = await _students.ListAsync(new ActiveStudentsOfProgramsSpecification(programIds), cancellationToken);
                userIds.UnionWith(inPrograms.Where(s => s.UserId.HasValue).Select(s => s.UserId!.Value));
            }

            if (studentIds.Count > 0)
            {
                var byIds = await _students.ListAsync(new ActiveStudentsByIdsSpecification(studentIds), cancellationToken);
                userIds.UnionWith(byIds.Where(s => s.UserId.HasValue).Select(s => s.UserId!.Value));
            }

            return Result<IReadOnlyList<Guid>>.Ok([.. userIds]);
        }

        // The student's open programs, their departments and faculties, and the courses and sections they are registered in.
        public async Task<AudienceProfile> BuildProfileAsync(Student student, CancellationToken cancellationToken)
        {
            var programIds = student.ProgramHistory.Where(h => h.IsOpen).Select(h => h.AcademicProgramId).ToHashSet();
            var departmentIds = new HashSet<Guid>();
            var facultyIds = new HashSet<Guid>();

            foreach (var programId in programIds)
            {
                var program = await _programs.GetByIdAsync(programId, cancellationToken);
                if (program is null)
                {
                    continue;
                }

                departmentIds.Add(program.DepartmentId);
                var department = await _departments.GetByIdAsync(program.DepartmentId, cancellationToken);
                if (department is not null)
                {
                    facultyIds.Add(department.FacultyId);
                }
            }

            var courseIds = new HashSet<Guid>();
            var sectionIds = new HashSet<Guid>();
            var registrations = await _registrations.ListAsync(new RegistrationsOfStudentWithEnrollmentsSpecification(student.Id), cancellationToken);
            foreach (var enrollment in registrations.SelectMany(r => r.Enrollments).Where(e => e.Status == EnrollmentStatus.Registered))
            {
                courseIds.Add(enrollment.CourseId);
                sectionIds.Add(enrollment.CourseSectionId);
            }

            return new AudienceProfile(facultyIds, departmentIds, programIds, courseIds, sectionIds);
        }
    }
}
