using UniCore.Application.Common.Abstractions;
using UniCore.Application.Common.Handlers;
using UniCore.Application.Common.Pagination;
using UniCore.Application.Common.Repositories;
using UniCore.Application.Modules.Communication.Specifications;
using UniCore.Application.Modules.Documents;
using UniCore.Application.Modules.Identity;
using UniCore.Domain.Common.Results;
using UniCore.Domain.Modules.Communication;
using UniCore.Domain.Modules.Identity;

namespace UniCore.Application.Modules.Communication
{
    // Conversations between people of the university. Permission: Messages.Use. A conversation belongs to its people: anybody
    // else gets "not found" (they must not learn that it exists). The people are fixed when it starts and must have active accounts.
    public sealed class MessagingHandler(
        IPermissionAuthorizer authorizer, IAggregateRepository<MessageThread> threads, IAggregateRepository<Message> messages, IUserDirectory users,
        ICurrentUser user, IUnitOfWork unitOfWork, IClock clock, IAuditWriter audit)
    {
        private readonly IPermissionAuthorizer _authorizer = authorizer;
        private readonly IAggregateRepository<MessageThread> _threads = threads;
        private readonly IAggregateRepository<Message> _messages = messages;
        private readonly IUserDirectory _users = users;
        private readonly ICurrentUser _user = user;
        private readonly IUnitOfWork _unitOfWork = unitOfWork;
        private readonly IClock _clock = clock;
        private readonly IAuditWriter _audit = audit;

        // Starts a conversation with its first message.
        public async Task<Result<ThreadSummary>> StartAsync(string? subject, IReadOnlyList<Guid>? recipientUserIds, string? firstMessage, RequestInfo info, CancellationToken cancellationToken = default)
        {
            var actor = await AuthorizeAsync(cancellationToken);
            if (!actor.TryGetValue(out var userId))
            {
                return Result<ThreadSummary>.Fail(actor.Errors);
            }

            var now = _clock.UtcNow;
            var created = MessageThread.Create(userId, subject, recipientUserIds, now);
            if (!created.TryGetValue(out var thread))
            {
                return Result<ThreadSummary>.Fail(created.Errors);
            }

            var first = Message.Create(thread.Id, userId, firstMessage, now);
            if (!first.TryGetValue(out var message))
            {
                return Result<ThreadSummary>.Fail(first.Errors);
            }

            foreach (var participant in thread.Participants.Where(p => p.UserId != userId))
            {
                if (!await _users.IsActiveAsync(participant.UserId, cancellationToken))
                {
                    return CommunicationErrors.RecipientNotFound;
                }
            }

            _threads.Add(thread);
            _messages.Add(message);

            var entry = new AuditEntry(CommunicationAuditActions.ThreadStarted, userId, nameof(MessageThread), thread.Id.ToString(), info.IpAddress, info.UserAgent, null, $"Participants={thread.Participants.Count}");
            var committed = await ChangeSupport.CommitAsync(_unitOfWork, _audit, entry, cancellationToken);

            return committed.IsFailure ? Result<ThreadSummary>.Fail(committed.Errors) : CommunicationMapper.ToSummary(thread, userId);
        }

        public async Task<Result<MessageDto>> SendAsync(Guid threadId, string? body, CancellationToken cancellationToken = default)
        {
            var actor = await AuthorizeAsync(cancellationToken);
            if (!actor.TryGetValue(out var userId))
            {
                return Result<MessageDto>.Fail(actor.Errors);
            }

            var thread = await _threads.FirstOrDefaultAsync(new MessageThreadByIdSpecification(threadId, tracking: true), cancellationToken);
            if (thread is null || !thread.HasParticipant(userId))
            {
                return CommunicationErrors.ThreadNotFound;
            }

            var now = _clock.UtcNow;
            var created = Message.Create(thread.Id, userId, body, now);
            if (!created.TryGetValue(out var message))
            {
                return Result<MessageDto>.Fail(created.Errors);
            }

            var recorded = thread.RecordMessage(userId, now);
            if (recorded.IsFailure)
            {
                return Result<MessageDto>.Fail(recorded.Errors);
            }

            _messages.Add(message);
            _threads.Update(thread);

            var saved = await _unitOfWork.SaveChangesAsync(cancellationToken);

            return saved.IsFailure ? Result<MessageDto>.Fail(saved.Errors) : CommunicationMapper.ToDto(message);
        }

        public async Task<Result<PagedResult<ThreadSummary>>> ListAsync(PaginationQuery query, CancellationToken cancellationToken = default)
        {
            var actor = await AuthorizeAsync(cancellationToken);
            if (!actor.TryGetValue(out var userId))
            {
                return Result<PagedResult<ThreadSummary>>.Fail(actor.Errors);
            }

            var items = await _threads.ListAsync(new MessageThreadsOfUserSpecification(query, userId), cancellationToken);
            var total = await _threads.CountAsync(new MessageThreadsOfUserCountSpecification(userId), cancellationToken);

            return PagedResult<ThreadSummary>.Create([.. items.Select(t => CommunicationMapper.ToSummary(t, userId))], query, total);
        }

        // Opening a conversation reads it: newest messages first.
        public async Task<Result<PagedResult<MessageDto>>> OpenAsync(Guid threadId, PaginationQuery query, CancellationToken cancellationToken = default)
        {
            var actor = await AuthorizeAsync(cancellationToken);
            if (!actor.TryGetValue(out var userId))
            {
                return Result<PagedResult<MessageDto>>.Fail(actor.Errors);
            }

            var thread = await _threads.FirstOrDefaultAsync(new MessageThreadByIdSpecification(threadId, tracking: true), cancellationToken);
            if (thread is null || !thread.HasParticipant(userId))
            {
                return CommunicationErrors.ThreadNotFound;
            }

            if (thread.MarkRead(userId, _clock.UtcNow).IsSuccess)
            {
                _threads.Update(thread);
                var saved = await _unitOfWork.SaveChangesAsync(cancellationToken);
                if (saved.IsFailure)
                {
                    return Result<PagedResult<MessageDto>>.Fail(saved.Errors);
                }
            }

            var items = await _messages.ListAsync(new MessagesOfThreadSpecification(query, thread.Id), cancellationToken);
            var total = await _messages.CountAsync(new MessagesOfThreadCountSpecification(thread.Id), cancellationToken);

            return PagedResult<MessageDto>.Create([.. items.Select(CommunicationMapper.ToDto)], query, total);
        }

        private async Task<Result<Guid>> AuthorizeAsync(CancellationToken cancellationToken)
        {
            if (_user.UserId is not { } userId)
            {
                return CommunicationErrors.ActorRequired;
            }

            var allowed = await _authorizer.AuthorizeAsync(Permissions.Messages.Use, null, cancellationToken);

            return allowed.IsFailure ? Result<Guid>.Fail(allowed.Errors) : userId;
        }
    }
}
