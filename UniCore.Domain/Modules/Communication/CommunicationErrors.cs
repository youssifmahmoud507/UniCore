using UniCore.Domain.Common.Results;

namespace UniCore.Domain.Modules.Communication
{
    public static class CommunicationErrors
    {
        public static readonly Error ActorRequired = Error.Forbidden("COMMUNICATION_ACTOR_REQUIRED", "A signed-in user is required.");

        public static readonly Error AnnouncementNotFound = Error.NotFound("ANNOUNCEMENT_NOT_FOUND", "The announcement was not found.");
        public static readonly Error TitleRequired = Error.Validation("ANNOUNCEMENT_TITLE_REQUIRED", "The title of the announcement is required.");
        public static readonly Error TitleTooLong = Error.Validation("ANNOUNCEMENT_TITLE_TOO_LONG", "The title of the announcement is too long.");
        public static readonly Error BodyRequired = Error.Validation("ANNOUNCEMENT_BODY_REQUIRED", "The text of the announcement is required.");
        public static readonly Error BodyTooLong = Error.Validation("ANNOUNCEMENT_BODY_TOO_LONG", "The text of the announcement is too long.");
        public static readonly Error TargetsRequired = Error.Validation("ANNOUNCEMENT_TARGETS_REQUIRED", "An announcement needs at least one target.");
        public static readonly Error TargetsTooMany = Error.Validation("ANNOUNCEMENT_TARGETS_TOO_MANY", "An announcement has too many targets.");
        public static readonly Error TargetInvalid = Error.Validation("ANNOUNCEMENT_TARGET_INVALID", "A target of the announcement is not valid.");
        public static readonly Error TargetNotFound = Error.NotFound("ANNOUNCEMENT_TARGET_NOT_FOUND", "A target of the announcement was not found.");
        public static readonly Error InvalidState = Error.BusinessRule("ANNOUNCEMENT_INVALID_STATE", "The announcement is not in a state that allows this.");

        public static readonly Error ThreadNotFound = Error.NotFound("MESSAGE_THREAD_NOT_FOUND", "The conversation was not found.");
        public static readonly Error SubjectRequired = Error.Validation("MESSAGE_SUBJECT_REQUIRED", "The subject of the conversation is required.");
        public static readonly Error SubjectTooLong = Error.Validation("MESSAGE_SUBJECT_TOO_LONG", "The subject of the conversation is too long.");
        public static readonly Error RecipientsRequired = Error.Validation("MESSAGE_RECIPIENTS_REQUIRED", "A conversation needs at least one other person.");
        public static readonly Error RecipientsTooMany = Error.Validation("MESSAGE_RECIPIENTS_TOO_MANY", "A conversation has too many people.");
        public static readonly Error RecipientNotFound = Error.NotFound("MESSAGE_RECIPIENT_NOT_FOUND", "A person of the conversation was not found.");
        public static readonly Error NotParticipant = Error.Forbidden("MESSAGE_NOT_PARTICIPANT", "Only the people of a conversation can write in it.");
        public static readonly Error MessageRequired = Error.Validation("MESSAGE_TEXT_REQUIRED", "The message is empty.");
        public static readonly Error MessageTooLong = Error.Validation("MESSAGE_TEXT_TOO_LONG", "The message is too long.");
    }

    public static class CommunicationAuditActions
    {
        public const string AnnouncementCreated = "ANNOUNCEMENT_CREATED";
        public const string AnnouncementUpdated = "ANNOUNCEMENT_UPDATED";
        public const string AnnouncementPublished = "ANNOUNCEMENT_PUBLISHED";
        public const string AnnouncementArchived = "ANNOUNCEMENT_ARCHIVED";
        public const string ThreadStarted = "MESSAGE_THREAD_STARTED";
    }
}
