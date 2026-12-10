using UniCore.Application.Modules.Courses;
using UniCore.Application.Modules.Grading;
using UniCore.Application.Modules.Transcripts.Specifications;
using UniCore.Application.Common.Repositories;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Calendar;
using UniCore.Domain.Modules.Transcripts;

namespace UniCore.Application.Modules.Transcripts
{
    // The student's academic history as calculated now: the published grades (IGradeReadService), the semesters' dates and labels,
    // the course codes and titles. Everything else (GPA, standing) comes from GpaCalculator. Reads only; no permission check.
    public sealed record HistoryCourse(GradeAttempt Attempt, string CourseCode, string CourseTitle, bool IsCounted);

    public sealed record HistorySemester(Guid SemesterId, string Label, DateOnly StartDate, GpaSummary Semester, GpaSummary Cumulative, IReadOnlyList<HistoryCourse> Courses);

    public sealed record AcademicHistory(GpaPolicy Policy, GpaSummary Cumulative, IReadOnlyList<HistorySemester> Semesters);

    public sealed class AcademicHistoryBuilder(
        IGradeReadService grades, ICourseCatalogReadService catalog,
        IRepository<AcademicSemester> semesters, IRepository<AcademicYear> years, IRepository<AcademicTerm> terms)
    {
        private readonly IGradeReadService _grades = grades;
        private readonly ICourseCatalogReadService _catalog = catalog;
        private readonly IRepository<AcademicSemester> _semesters = semesters;
        private readonly IRepository<AcademicYear> _years = years;
        private readonly IRepository<AcademicTerm> _terms = terms;

        public async Task<Result<AcademicHistory>> BuildAsync(Guid studentId, GpaPolicy policy, CancellationToken cancellationToken)
        {
            var published = await _grades.GetPublishedGradesAsync(studentId, null, cancellationToken);
            if (!published.TryGetValue(out var records))
            {
                return Result<AcademicHistory>.Fail(published.Errors);
            }

            // Three queries for all the semesters, years and terms (not one set per semester).
            var semesterIds = records.Select(r => r.AcademicSemesterId).Distinct().ToList();
            var foundSemesters = (await _semesters.ListAsync(new SemestersByIdsSpecification(semesterIds), cancellationToken)).ToDictionary(s => s.Id);
            var foundYears = (await _years.ListAsync(new YearsByIdsSpecification([.. foundSemesters.Values.Select(s => s.AcademicYearId).Distinct()]), cancellationToken)).ToDictionary(y => y.Id);
            var foundTerms = (await _terms.ListAsync(new TermsByIdsSpecification([.. foundSemesters.Values.Select(s => s.AcademicTermId).Distinct()]), cancellationToken)).ToDictionary(t => t.Id);

            var info = new Dictionary<Guid, (DateOnly Start, string Label)>();
            foreach (var semesterId in semesterIds)
            {
                if (!foundSemesters.TryGetValue(semesterId, out var semester))
                {
                    return TranscriptErrors.SemesterNotFound;
                }

                var label = foundYears.TryGetValue(semester.AcademicYearId, out var year) && foundTerms.TryGetValue(semester.AcademicTermId, out var term)
                    ? $"{year.Name} - {term.Name}"
                    : $"Semester starting {semester.StartDate:yyyy-MM-dd}";

                info[semesterId] = (semester.StartDate, label);
            }

            // One batch for all the courses on the transcript (it used to be one lookup per course).
            var foundCourses = await _catalog.GetCoursesAsync([.. records.Select(r => r.CourseId).Distinct()], cancellationToken);
            if (!foundCourses.TryGetValue(out var courseInfos))
            {
                return Result<AcademicHistory>.Fail(foundCourses.Errors);
            }

            var courses = new Dictionary<Guid, (string Code, string Title)>();
            foreach (var courseId in records.Select(r => r.CourseId).Distinct())
            {
                if (!courseInfos.TryGetValue(courseId, out var found))
                {
                    return TranscriptErrors.CourseNotFound;
                }

                courses[courseId] = (found.Code, found.Title);
            }

            var attempts = records
                .Select(r => new GradeAttempt(r.GradeId, r.CourseId, r.AcademicSemesterId, info[r.AcademicSemesterId].Start, r.Credits, r.Percentage, r.Letter, r.GradePoints, r.IsPassing, r.PublishedAt))
                .ToList();

            var cumulative = GpaCalculator.Summarize(attempts, policy);
            var semesterList = GpaCalculator.BySemester(attempts, policy)
                .Select(s => new HistorySemester(
                    s.SemesterId, info[s.SemesterId].Label, s.SemesterStart, s.Semester, s.Cumulative,
                    [.. s.Outcomes.OrderBy(o => courses[o.Attempt.CourseId].Code, StringComparer.Ordinal)
                        .Select(o => new HistoryCourse(o.Attempt, courses[o.Attempt.CourseId].Code, courses[o.Attempt.CourseId].Title, o.IsCounted))]))
                .ToList();

            return new AcademicHistory(policy, cumulative, semesterList);
        }
    }
}
