namespace SqlIndexAdvisor.Core.Audit;

public sealed record AuditVerification(int RecordCount, int? BrokenLine, string? Problem)
{
    public bool IsIntact => BrokenLine is null;
}
