namespace NovaProject.Core.Infrastructure.Data.Shared.DTOs;

public record ConversationHistoryDto(
    string ConversationContext,
    List<MessageData> Messages
    );