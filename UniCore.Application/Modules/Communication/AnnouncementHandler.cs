using UniCore.Application.Common.Abstractions;
using UniCore.Application.Common.Handlers;
using UniCore.Application.Common.Pagination;
using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Communication.Specifications;
using UniCore.Application.Modules.Students.Specifications;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Communication;
using UniCore.Domain.Modules.Identity;
using UniCore.Domain.Modules.Students;

namespace UniCore.Application.Modules.Communication
{
    // Announcements. The author writes and publishes (Announcements.Publish, and the right on every target, see AnnouncementAccess);
    // everybody who signs in reads (Announcements.Read) the published ones that concern them. Publishing raises
    // AnnouncementPublished: the notification handler tells the people after the save.
    // Somebody else's announcement is shown as "not found" to the people who may not manage it.
    public sealed class AnnouncementHandler(
        AnnouncementAccess access, AnnouncementAudienceResolver audience, IAggregateRepository<Announcement> announcements,
        IAggregateRepository<Student> students, ICurrentUser user, IUnitOfWork unitOfWork, IClock clock, IAuditWriter audit)
    {
        private readonly AnnouncementAccess _access = access;
        private readonly AnnouncementAudienceResolver _audience = audience;
        private readonly IAggregateRepository<Announcement> _announcements = announcements;
        private readonly IAggregateRepository<Student> _students = students;
        private readonly ICurrentUser _user = user;
        private readonly IUnitOfWork _unitOfWork = unitOfWork;
        private readonly IClock _clock = clock;
        private readonly IAuditWriter _audit = audit;

        public async Task<Result<AnnouncementDto>> CreateAsync(string? title, string? body, IReadOnlyList<TargetSpec>? targets, RequestInfo info, CancellationToken cancellationToken = default)
        {
            if (_user.UserId is not { } userId)
            {
                return CommunicationErrors.ActorRequired;
            }

            var allowed = await _access.RequireAsync(Permissions.Announcements.Publish, cancellationToken);
            if (allowed.IsFailure)
            {
                return Result<AnnouncementDto>.Fail(allowed.Errors);
            }

            var created = Announcement.Create(userId, title, body, targets, _clock.UtcNow);
            if (!created.TryGetValue(out var announcement))
            {
                return Result<AnnouncementDto>.Fail(created.Errors);
            }

            var targetsAllowed = await _access.AuthorizeTargetsAsync(targets!, cancellationToken);
            if (targetsAllowed.IsFailure)
            {
                return Result<AnnouncementDto>.Fail(targetsAllowed.Errors);
            }

            _announcements.Add(announcement);

            var entry = new AuditEntry(CommunicationAuditActions.AnnouncementCreated, userId, nameof(Announcement), announcement.Id.ToString(), info.IpAddress, info.UserAgent, null, $"Targets={announcement.Targets.Count}");
            var committed = await ChangeSupport.CommitAsync(_unitOfWork, _audit, entry, cancellationToken);

            return committed.IsFailure ? Result<AnnouncementDto>.Fail(committed.Errors) : CommunicationMapper.ToDto(announcement);
        }

        public async Task<Result<AnnouncementDto>> UpdateAsync(Guid announcementId, string? title, string? body, IReadOnlyList<TargetSpec>? targets, RequestInfo info, CancellationToken cancellationToken = default)
        {
            var loaded = await LoadOwnAsync(announcementId, cancellationToken);
            if (!loaded.TryGetValue(out var announcement))
            {
                return Result<AnnouncementDto>.Fail(loaded.Errors);
            }

            var edited = announcement.Edit(title, body, targets, _clock.UtcNow);
            if (edited.IsFailure)
            {
                return Result<AnnouncementDto>.Fail(edited.Errors);
            }

            var targetsAllowed = await _access.AuthorizeTargetsAsync(targets!, cancellationToken);
            if (targetsAllowed.IsFailure)
            {
                return Result<AnnouncementDto>.Fail(targetsAllowed.Errors);
            }

            _announcements.Update(announcement);

            var entry = new AuditEntry(CommunicationAuditActions.AnnouncementUpdated, _user.UserId, nameof(Announcement), announcement.Id.ToString(), info.IpAddress, info.UserAgent, null, $"Targets={announcement.Targets.Count}");
            var committed = await ChangeSupport.CommitAsync(_unitOfWork, _audit, entry, cancellationToken);

            return committed.IsFailure ? Result<AnnouncementDto>.Fail(committed.Errors) : CommunicationMapper.ToDto(announcement);
        }

        public async Task<Result<AnnouncementDto>> PublishAsync(Guid announcementId, RequestInfo info, CancellationToken cancellationToken = default)
        {
            var loaded = await LoadOwnAsync(announcementId, cancellationToken);
            if (!loaded.TryGetValue(out var announcement))
            {
                return Result<AnnouncementDto>.Fail(loaded.Errors);
            }

            // The rights are checked again: they may have changed since the draft was written.
            var targetsAllowed = await _access.AuthorizeTargetsAsync(announcement.Targets.Select(t => new TargetSpec(t.TargetType, t.TargetId)), cancellationToken);
            if (targetsAllowed.IsFailure)
            {
                return Result<AnnouncementDto>.Fail(targetsAllowed.Errors);
            }

            var published = announcement.Publish(_clock.UtcNow);
            if (published.IsFailure)
            {
                return Result<AnnouncementDto>.Fail(published.Errors);
            }

            _announcements.Update(announcement);

            var entry = new AuditEntry(CommunicationAuditActions.AnnouncementPublished, _user.UserId, nameof(Announcement), announcement.Id.ToString(), info.IpAddress, info.UserAgent, "Status=Draft", "Status=Published");
            var committed = await ChangeSupport.CommitAsync(_unitOfWork, _audit, entry, cancellationToken);

            return committed.IsFailure ? Result<AnnouncementDto>.Fail(committed.Errors) : CommunicationMapper.ToDto(announcement);
        }

        public async Task<Result<AnnouncementDto>> ArchiveAsync(Guid announcementId, RequestInfo info, CancellationToken cancellationToken = default)
        {
            var loaded = await LoadOwnAsync(announcementId, cancellationToken);
            if (!loaded.TryGetValue(out var announcement))
            {
                return Result<AnnouncementDto>.Fail(loaded.Errors);
            }

            var previous = announcement.Status;
            var archived = announcement.Archive(_clock.UtcNow);
            if (archived.IsFailure)
            {
                return Result<AnnouncementDto>.Fail(archived.Errors);
            }

            _announcements.Update(announcement);

            var entry = new AuditEntry(CommunicationAuditActions.AnnouncementArchived, _user.UserId, nameof(Announcement), announcement.Id.ToString(), info.IpAddress, info.UserAgent, $"Status={previous}", "Status=Archived");
            var committed = await ChangeSupport.CommitAsync(_unitOfWork, _audit, entry, cancellationToken);

            return committed.IsFailure ? Result<AnnouncementDto>.Fail(committed.Errors) : CommunicationMapper.ToDto(announcement);
        }

        // The author reads their own in any state; everybody else only a published one that concerns them.
        public async Task<Result<AnnouncementDto>> GetAsync(Guid announcementId, CancellationToken cancellationToken = default)
        {
            if (_user.UserId is not { } userId)
            {
                return CommunicationErrors.ActorRequired;
            }

            var allowed = await _access.RequireAsync(Permissions.Announcements.Read, cancellationToken);
            if (allowed.IsFailure)
            {
                return Result<AnnouncementDto>.Fail(allowed.Errors);
            }

            var announcement = await _announcements.FirstOrDefaultAsync(new AnnouncementByIdSpecification(announcementId), cancellationToken);
            if (announcement is null)
            {
                return CommunicationErrors.AnnouncementNotFound;
            }

            if (announcement.AuthorUserId == userId)
            {
                return CommunicationMapper.ToDto(announcement);
            }

            if (announcement.Status != AnnouncementStatus.Published)
            {
                return CommunicationErrors.AnnouncementNotFound;
            }

            var profile = await ProfileOfAsync(userId, cancellationToken);

            return profile.Matches(announcement) ? CommunicationMapper.ToDto(announcement) : CommunicationErrors.AnnouncementNotFound;
        }

        // What the author wrote (drafts too).
        public async Task<Result<PagedResult<AnnouncementDto>>> ListMineAsync(PaginationQuery query, AnnouncementStatus? status, CancellationToken cancellationToken = default)
        {
            if (_user.UserId is not { } userId)
            {
                return CommunicationErrors.ActorRequired;
            }

            var allowed = await _access.RequireAsync(Permissions.Announcements.Publish, cancellationToken);
            if (allowed.IsFailure)
            {
                return Result<PagedResult<AnnouncementDto>>.Fail(allowed.Errors);
            }

            var items = await _announcements.ListAsync(new AnnouncementsOfAuthorSpecification(query, userId, status), cancellationToken);
            var total = await _announcements.CountAsync(new AnnouncementsOfAuthorCountSpecification(userId, status), cancellationToken);

            return PagedResult<AnnouncementDto>.Create([.. items.Select(CommunicationMapper.ToDto)], query, total);
        }

        // The published announcements that concern the reader, newest first. Only the newest 100 published ones are looked at.
        public async Task<Result<PagedResult<AnnouncementDto>>> FeedAsync(PaginationQuery query, CancellationToken cancellationToken = default)
        {
            if (_user.UserId is not { } userId)
            {
                return CommunicationErrors.ActorRequired;
            }

            var allowed = await _access.RequireAsync(Permissions.Announcements.Read, cancellationToken);
            if (allowed.IsFailure)
            {
                return Result<PagedResult<AnnouncementDto>>.Fail(allowed.Errors);
            }

            var recent = await _announcements.ListAsync(new RecentPublishedAnnouncementsSpecification(), cancellationToken);
            var profile = await ProfileOfAsync(userId, cancellationToken);
            var mine = recent.Where(profile.Matches).ToList();
            var page = mine.Skip(query.Skip).Take(query.NormalizedPageSize).Select(CommunicationMapper.ToDto).ToList();

            return PagedResult<AnnouncementDto>.Create(page, query, mine.Count);
        }

        // A student is matched on what they belong to; any other signed-in user only on the announcements for everybody.
        private async Task<AnnouncementAudienceResolver.AudienceProfile> ProfileOfAsync(Guid userId, CancellationToken cancellationToken)
        {
            var student = await _students.FirstOrDefaultAsync(new StudentByUserSpecification(userId), cancellationToken);

            return student is null
                ? new AnnouncementAudienceResolver.AudienceProfile(new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                : await _audience.BuildProfileAsync(student, cancellationToken);
        }

        // Permission alone, then load, then "is it mine". Anything else is "not found".
        private async Task<Result<Announcement>> LoadOwnAsync(Guid announcementId, CancellationToken cancellationToken)
        {
            if (_user.UserId is not { } userId)
            {
                return CommunicationErrors.ActorRequired;
            }

            var allowed = await _access.RequireAsync(Permissions.Announcements.Publish, cancellationToken);
            if (allowed.IsFailure)
            {
                return Result<Announcement>.Fail(allowed.Errors);
            }

            var announcement = await _announcements.FirstOrDefaultAsync(new AnnouncementByIdSpecification(announcementId, tracking: true), cancellationToken);

            return announcement is null || announcement.AuthorUserId != userId ? CommunicationErrors.AnnouncementNotFound : announcement;
        }
    }
}
