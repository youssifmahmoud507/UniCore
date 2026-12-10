using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Registrations;
using UniCore.Application.Modules.Scheduling.Specifications;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Scheduling;

namespace UniCore.Application.Modules.Scheduling
{
    // The student-conflict rule used by the Registration pipeline (step 9). It replaces the "never a conflict" default.
    // A section without meetings (not scheduled yet) cannot conflict. Meetings that only touch (one ends when the other
    // starts) do not conflict.
    public sealed class ScheduleConflictService(IAggregateRepository<CourseSectionSchedule> meetings) : IScheduleConflictService
    {
        private readonly IAggregateRepository<CourseSectionSchedule> _meetings = meetings;

        public async Task<Result<bool>> HasConflictAsync(Guid studentId, Guid semesterId, Guid courseSectionId, IReadOnlyCollection<Guid> enrolledSectionIds, CancellationToken cancellationToken = default)
        {
            // Nothing held yet: nothing to conflict with, and no query is needed.
            var held = enrolledSectionIds.Where(id => id != courseSectionId).Distinct().ToList();
            if (held.Count == 0)
            {
                return false;
            }

            // The candidate section and the held ones in ONE query (it used to be two), split here.
            var all = await _meetings.ListAsync(new MeetingsOfSectionsSpecification([courseSectionId, .. held]), cancellationToken);
            var candidate = all.Where(m => m.CourseSectionId == courseSectionId).ToList();
            if (candidate.Count == 0)
            {
                return false;
            }

            var heldMeetings = all.Where(m => m.CourseSectionId != courseSectionId).ToList();

            return candidate.Any(c => heldMeetings.Any(h => h.Overlaps(c.DayOfWeek, c.StartTime, c.EndTime)));
        }
    }
}
