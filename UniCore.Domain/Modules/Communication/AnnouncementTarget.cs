using UniCore.Domain.Common.Entities;

namespace UniCore.Domain.Modules.Communication
{
    // One audience of an announcement. Rows are replaced as a set while the announcement is a draft.
    public sealed class AnnouncementTarget : BaseEntity
    {
        private AnnouncementTarget()
        {
        }

        public Guid AnnouncementId { get; private set; }
        public AnnouncementTargetType TargetType { get; private set; }

        // Null only for All.
        public Guid? TargetId { get; private set; }

        internal static AnnouncementTarget Create(Guid announcementId, TargetSpec spec)
            => new() { Id = Guid.NewGuid(), AnnouncementId = announcementId, TargetType = spec.Type, TargetId = spec.TargetId };
    }
}
