using UniCore.Domain.Modules.Communication;

namespace UniCore.Api.Contracts.Communication
{
    // One audience: TargetType All has no TargetId; the others name a faculty, department, program, course or section.
    public sealed record AnnouncementTargetRequest(AnnouncementTargetType TargetType, Guid? TargetId);

    public sealed record SaveAnnouncementRequest(string? Title, string? Body, IReadOnlyList<AnnouncementTargetRequest>? Targets);

    public sealed record StartThreadRequest(string? Subject, IReadOnlyList<Guid>? RecipientUserIds, string? Message);

    public sealed record SendMessageRequest(string? Body);
}
