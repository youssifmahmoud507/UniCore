using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using UniCore.Domain.Modules.Communication;

namespace UniCore.Infrastructure.Modules.Communication.Configurations
{
    // Schema "communication". Enums are stored as text by the convention in AppDbContext. The people are referenced by user id only
    // (no foreign key to Identity: modules do not reach into each other's tables).
    public sealed class AnnouncementConfiguration : IEntityTypeConfiguration<Announcement>
    {
        public void Configure(EntityTypeBuilder<Announcement> builder)
        {
            builder.ToTable("Announcements", "communication");

            builder.HasKey(a => a.Id);
            builder.Property(a => a.Id).ValueGeneratedNever();
            builder.Ignore(a => a.DomainEvents);

            builder.Property(a => a.Title).IsRequired().HasMaxLength(Announcement.TitleMaxLength);
            builder.Property(a => a.Body).IsRequired().HasMaxLength(Announcement.BodyMaxLength);
            builder.Property(a => a.AuthorUserId).IsRequired();
            builder.Property(a => a.Status).IsRequired();
            builder.Property(a => a.CreatedAt).IsRequired();
            builder.Property(a => a.UpdatedAt).IsRequired();

            builder.Property<byte[]>("RowVersion").IsRowVersion();

            builder.HasIndex(a => new { a.AuthorUserId, a.UpdatedAt });
            builder.HasIndex(a => new { a.Status, a.PublishedAt });

            builder.HasMany(a => a.Targets).WithOne().HasForeignKey(t => t.AnnouncementId).IsRequired().OnDelete(DeleteBehavior.Cascade);
            builder.Navigation(a => a.Targets).UsePropertyAccessMode(PropertyAccessMode.Field);
        }
    }

    public sealed class AnnouncementTargetConfiguration : IEntityTypeConfiguration<AnnouncementTarget>
    {
        public void Configure(EntityTypeBuilder<AnnouncementTarget> builder)
        {
            builder.ToTable("AnnouncementTargets", "communication");

            builder.HasKey(t => t.Id);
            builder.Property(t => t.Id).ValueGeneratedNever();

            builder.Property(t => t.TargetType).IsRequired();

            builder.HasIndex(t => t.AnnouncementId);
            builder.HasIndex(t => new { t.TargetType, t.TargetId });
        }
    }

    public sealed class MessageThreadConfiguration : IEntityTypeConfiguration<MessageThread>
    {
        public void Configure(EntityTypeBuilder<MessageThread> builder)
        {
            builder.ToTable("MessageThreads", "communication");

            builder.HasKey(t => t.Id);
            builder.Property(t => t.Id).ValueGeneratedNever();
            builder.Ignore(t => t.DomainEvents);

            builder.Property(t => t.Subject).IsRequired().HasMaxLength(MessageThread.SubjectMaxLength);
            builder.Property(t => t.CreatedByUserId).IsRequired();
            builder.Property(t => t.CreatedAt).IsRequired();
            builder.Property(t => t.LastMessageAt).IsRequired();

            // Two people writing at the same moment both touch LastMessageAt: the second save retries on a fresh copy.
            builder.Property<byte[]>("RowVersion").IsRowVersion();

            builder.HasIndex(t => t.LastMessageAt);

            builder.HasMany(t => t.Participants).WithOne().HasForeignKey(p => p.ThreadId).IsRequired().OnDelete(DeleteBehavior.Cascade);
            builder.Navigation(t => t.Participants).UsePropertyAccessMode(PropertyAccessMode.Field);
        }
    }

    public sealed class ThreadParticipantConfiguration : IEntityTypeConfiguration<ThreadParticipant>
    {
        public void Configure(EntityTypeBuilder<ThreadParticipant> builder)
        {
            builder.ToTable("ThreadParticipants", "communication");

            builder.HasKey(p => p.Id);
            builder.Property(p => p.Id).ValueGeneratedNever();

            builder.Property(p => p.UserId).IsRequired();
            builder.Property(p => p.JoinedAt).IsRequired();

            // A person sits once in a conversation; the list of a person's conversations reads by user.
            builder.HasIndex(p => new { p.ThreadId, p.UserId }).IsUnique();
            builder.HasIndex(p => p.UserId);
        }
    }

    public sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
    {
        public void Configure(EntityTypeBuilder<Message> builder)
        {
            builder.ToTable("Messages", "communication");

            builder.HasKey(m => m.Id);
            builder.Property(m => m.Id).ValueGeneratedNever();
            builder.Ignore(m => m.DomainEvents);

            builder.Property(m => m.ThreadId).IsRequired();
            builder.Property(m => m.SenderUserId).IsRequired();
            builder.Property(m => m.Body).IsRequired().HasMaxLength(Message.BodyMaxLength);
            builder.Property(m => m.SentAt).IsRequired();

            builder.HasOne<MessageThread>().WithMany().HasForeignKey(m => m.ThreadId).IsRequired().OnDelete(DeleteBehavior.Cascade);
            builder.HasIndex(m => new { m.ThreadId, m.SentAt });
        }
    }
}
