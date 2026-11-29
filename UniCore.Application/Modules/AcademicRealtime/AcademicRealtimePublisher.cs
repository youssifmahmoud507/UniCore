using UniCore.Application.Common.Repositories;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Students;

namespace UniCore.Application.Modules.AcademicRealtime
{
    // Finds who a signal is for and sends it. A student without a login account has no open page, so nothing is sent.
    // Sending never fails the event: the sender swallows transport errors, and the data is in the database anyway.
    public sealed class AcademicRealtimePublisher(IAcademicRealtimeSender sender, IAggregateRepository<Student> students)
    {
        private readonly IAcademicRealtimeSender _sender = sender;
        private readonly IAggregateRepository<Student> _students = students;

        public async Task<Result> ToStudentAsync(Guid studentId, AcademicUpdate update, CancellationToken cancellationToken)
        {
            var student = await _students.GetByIdAsync(studentId, cancellationToken);

            if (student?.UserId is not { } userId)
            {
                return Result.Ok();
            }

            await _sender.SendAsync(userId, update, cancellationToken);

            return Result.Ok();
        }

        public async Task<Result> ToUsersAsync(IEnumerable<Guid> userIds, AcademicUpdate update, CancellationToken cancellationToken)
        {
            foreach (var userId in userIds.Distinct())
            {
                await _sender.SendAsync(userId, update, cancellationToken);
            }

            return Result.Ok();
        }
    }
}
