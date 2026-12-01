namespace UniCore.Application.Modules.AcademicRealtime
{
    // A small "something changed" signal for a person's open pages. It carries no marks, no names and no text: the page asks the REST
    // API (which checks the permissions) for the details. Like the notification push, a signal that is lost loses nothing.
    public sealed record AcademicUpdate(string Kind, string ReferenceType, Guid ReferenceId, DateTimeOffset OccurredAt);

    public static class AcademicUpdateKinds
    {
        public const string RegistrationEnrolled = "registration.enrolled";
        public const string RegistrationDropped = "registration.dropped";
        public const string RegistrationWithdrawn = "registration.withdrawn";
        public const string GradePublished = "grade.published";
        public const string GradeCorrected = "grade.corrected";
        public const string AnnouncementPublished = "announcement.published";
        public const string MessageReceived = "message.received";
    }

    // Pushes a signal to every open connection of a person. Implemented with SignalR in Infrastructure (AcademicHub).
    public interface IAcademicRealtimeSender
    {
        Task SendAsync(Guid userId, AcademicUpdate update, CancellationToken cancellationToken = default);
    }
}
