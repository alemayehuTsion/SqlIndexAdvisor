namespace SqlIndexAdvisor.Core.Audit;

public sealed record AuditContext(
    DateTimeOffset RecordedAt,
    string ApprovedBy,
    string Machine,
    string ServerVersion,
    string AiProvider,
    string? AiModel);
