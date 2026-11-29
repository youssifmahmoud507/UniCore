namespace UniCore.Domain.Modules.Communication
{
    // Who an announcement is for. All has no TargetId; the others name one faculty, department, program, course or section.
    public enum AnnouncementTargetType
    {
        All = 0,
        Faculty = 1,
        Department = 2,
        Program = 3,
        Course = 4,
        Section = 5
    }

    // Draft: only the author's. Published: delivered (a notification per recipient) and never edited again. Archived: hidden from the feeds.
    public enum AnnouncementStatus
    {
        Draft = 0,
        Published = 1,
        Archived = 2
    }

    // One target as the caller states it, before it becomes an AnnouncementTarget row.
    public readonly record struct TargetSpec(AnnouncementTargetType Type, Guid? TargetId);
}
