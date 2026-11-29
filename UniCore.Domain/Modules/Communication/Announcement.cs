using UniCore.Domain.Common.Entities;
using UniCore.Domain.Common.Results;

namespace UniCore.Domain.Modules.Communication
{
    // A message from the university to a group of students. Draft -> Published -> Archived (a draft can be archived too).
    // Who the targets are, and who may publish to them, is decided in the application layer; here only the shape is checked.
    public sealed class Announcement : AggregateRoot
    {
        public const int TitleMaxLength = 200;
        public const int BodyMaxLength = 4000;
        public const int MaxTargets = 10;

        private readonly List<AnnouncementTarget> _targets = [];

        private Announcement()
        {
        }

        public string Title { get; private set; } = string.Empty;
        public string Body { get; private set; } = string.Empty;
        public Guid AuthorUserId { get; private set; }
        public AnnouncementStatus Status { get; private set; }
        public DateTimeOffset CreatedAt { get; private set; }
        public DateTimeOffset UpdatedAt { get; private set; }
        public DateTimeOffset? PublishedAt { get; private set; }
        public DateTimeOffset? ArchivedAt { get; private set; }

        public IReadOnlyList<AnnouncementTarget> Targets => _targets;

        public static Result<Announcement> Create(Guid authorUserId, string? title, string? body, IEnumerable<TargetSpec>? targets, DateTimeOffset now)
        {
            if (authorUserId == Guid.Empty)
            {
                return CommunicationErrors.ActorRequired;
            }

            var valid = Validate(title, body, targets);
            if (!valid.TryGetValue(out var content))
            {
                return Result<Announcement>.Fail(valid.Errors);
            }

            var announcement = new Announcement
            {
                Id = Guid.NewGuid(),
                AuthorUserId = authorUserId,
                Title = content.Title,
                Body = content.Body,
                Status = AnnouncementStatus.Draft,
                CreatedAt = now,
                UpdatedAt = now
            };
            announcement.ReplaceTargets(content.Targets);

            return announcement;
        }

        // Only a draft changes.
        public Result Edit(string? title, string? body, IEnumerable<TargetSpec>? targets, DateTimeOffset now)
        {
            if (Status != AnnouncementStatus.Draft)
            {
                return Result.Fail(CommunicationErrors.InvalidState);
            }

            var valid = Validate(title, body, targets);
            if (!valid.TryGetValue(out var content))
            {
                return Result.Fail(valid.Errors);
            }

            Title = content.Title;
            Body = content.Body;
            ReplaceTargets(content.Targets);
            UpdatedAt = now;

            return Result.Ok();
        }

        public Result Publish(DateTimeOffset now)
        {
            if (Status != AnnouncementStatus.Draft)
            {
                return Result.Fail(CommunicationErrors.InvalidState);
            }

            Status = AnnouncementStatus.Published;
            PublishedAt = now;
            UpdatedAt = now;
            RaiseDomainEvent(new AnnouncementPublished(Guid.NewGuid(), now, Id, AuthorUserId));

            return Result.Ok();
        }

        public Result Archive(DateTimeOffset now)
        {
            if (Status == AnnouncementStatus.Archived)
            {
                return Result.Fail(CommunicationErrors.InvalidState);
            }

            Status = AnnouncementStatus.Archived;
            ArchivedAt = now;
            UpdatedAt = now;

            return Result.Ok();
        }

        private void ReplaceTargets(IReadOnlyList<TargetSpec> specs)
        {
            _targets.Clear();
            _targets.AddRange(specs.Select(spec => AnnouncementTarget.Create(Id, spec)));
        }

        private sealed record Content(string Title, string Body, IReadOnlyList<TargetSpec> Targets);

        private static Result<Content> Validate(string? title, string? body, IEnumerable<TargetSpec>? targets)
        {
            var cleanTitle = title?.Trim();
            if (string.IsNullOrEmpty(cleanTitle))
            {
                return CommunicationErrors.TitleRequired;
            }

            if (cleanTitle.Length > TitleMaxLength)
            {
                return CommunicationErrors.TitleTooLong;
            }

            var cleanBody = body?.Trim();
            if (string.IsNullOrEmpty(cleanBody))
            {
                return CommunicationErrors.BodyRequired;
            }

            if (cleanBody.Length > BodyMaxLength)
            {
                return CommunicationErrors.BodyTooLong;
            }

            var list = targets?.Distinct().ToList() ?? [];
            if (list.Count == 0)
            {
                return CommunicationErrors.TargetsRequired;
            }

            if (list.Count > MaxTargets)
            {
                return CommunicationErrors.TargetsTooMany;
            }

            foreach (var target in list)
            {
                var isAll = target.Type == AnnouncementTargetType.All;
                if (!Enum.IsDefined(target.Type) || (isAll && target.TargetId is not null) || (!isAll && (target.TargetId is null || target.TargetId == Guid.Empty)))
                {
                    return CommunicationErrors.TargetInvalid;
                }
            }

            // "All" already covers everybody: mixing it with other targets is a mistake.
            if (list.Count > 1 && list.Any(t => t.Type == AnnouncementTargetType.All))
            {
                return CommunicationErrors.TargetInvalid;
            }

            return new Content(cleanTitle, cleanBody, list);
        }
    }
}
