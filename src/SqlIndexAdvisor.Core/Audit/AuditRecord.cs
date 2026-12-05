using SqlIndexAdvisor.Core.Advice;
using SqlIndexAdvisor.Core.Approval;
using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Rules;
using SqlIndexAdvisor.Core.Scripts;
using SqlIndexAdvisor.Core.Validation;

namespace SqlIndexAdvisor.Core.Audit;

// One approval session. The log is read by people and tools long after the code changed, so the record holds plain
// values copied out of the domain types rather than the domain types themselves.
public sealed record AuditRecord(
    int SchemaVersion,
    DateTimeOffset RecordedAt,
    string ApprovedBy,
    string Machine,
    AuditDatabase Database,
    AuditThresholds Thresholds,
    AuditAdvice Advice,
    IReadOnlyList<AuditDecision> Decisions,
    AuditScripts? Scripts)
{
    // 2: added Scripts. Version 1 records read back with Scripts null.
    public const int CurrentSchemaVersion = 2;

    public static AuditRecord Create(
        AuditContext context,
        DatabaseSnapshot snapshot,
        RuleOptions ruleOptions,
        AdviceResult advice,
        ApprovalCheck check,
        WrittenScripts? scripts) =>
        new(
            CurrentSchemaVersion,
            context.RecordedAt,
            context.ApprovedBy,
            context.Machine,
            new AuditDatabase(
                snapshot.DatabaseName,
                context.ServerVersion,
                snapshot.CollectedAt,
                snapshot.StatisticsSince,
                snapshot.StatisticsWindow.TotalHours),
            new AuditThresholds(ruleOptions.MinimumStatisticsWindow.TotalHours, ruleOptions.MinimumMissingIndexSeeks),
            new AuditAdvice(
                advice.Source,
                context.AiProvider,
                advice.ModelId ?? context.AiModel,
                advice.Issues.Select(issue => $"{issue.Code}: {issue.Message}").ToList()),
            check.Decisions.Select(decision => Decision(decision, advice, check)).ToList(),
            scripts is null ? null : new AuditScripts(scripts.Directory, scripts.ApplySha256, scripts.RollbackSha256));

    private static AuditDecision Decision(ProposalDecision decision, AdviceResult advice, ApprovalCheck check)
    {
        var finding = decision.Proposal.Finding;
        var assessment = advice.Assessments.FirstOrDefault(candidate => candidate.FindingId == finding.Id);
        var revalidated = check.Approved.FirstOrDefault(approved => approved.Original.Finding.Id == finding.Id)?.Revalidated;
        var explainedByModel = advice.Source == AdviceSource.Model && assessment is not null;

        return new AuditDecision(
            finding.Id,
            decision.Outcome,
            assessment?.Rank,
            finding.Severity,
            Change(finding.ProposedChange!),
            finding.Summary,
            finding.Evidence.Select(evidence => new AuditEvidence(evidence.Name, evidence.Value)).ToList(),
            Issues(decision.Proposal.Issues),
            revalidated is null ? null : Issues(revalidated.Issues),
            explainedByModel ? assessment!.Explanation : null,
            explainedByModel ? assessment!.Risks : null);
    }

    private static AuditChange Change(IndexChange change) =>
        change switch
        {
            CreateIndex create => new AuditChange(
                "create",
                create.Table.ToString(),
                create.IndexName,
                create.KeyColumns.Select(key => key.IsDescending ? $"{key.Name} DESC" : key.Name).ToList(),
                create.IncludedColumns),
            DropIndex drop => new AuditChange("drop", drop.Table.ToString(), drop.IndexName, [], []),
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, "Unknown index change."),
        };

    private static IReadOnlyList<AuditIssue> Issues(IEnumerable<ValidationIssue> issues) =>
        issues.Select(issue => new AuditIssue(issue.Level, issue.Code, issue.Message)).ToList();
}

public sealed record AuditDatabase(
    string Name,
    string ServerVersion,
    DateTimeOffset CollectedAt,
    DateTimeOffset StatisticsSince,
    double StatisticsWindowHours);

public sealed record AuditThresholds(double MinimumStatisticsWindowHours, long MinimumMissingIndexSeeks);

public sealed record AuditAdvice(AdviceSource Source, string Provider, string? Model, IReadOnlyList<string> Issues);

// RevalidationIssues is null when the proposal was not approved: it was never re-validated, which differs from an
// approved proposal that came back clean.
public sealed record AuditDecision(
    string FindingId,
    DecisionOutcome Outcome,
    int? Rank,
    Severity Severity,
    AuditChange Change,
    string Summary,
    IReadOnlyList<AuditEvidence> Evidence,
    IReadOnlyList<AuditIssue> ValidationIssues,
    IReadOnlyList<AuditIssue>? RevalidationIssues,
    string? AiExplanation,
    string? AiRisks);

public sealed record AuditChange(
    string Kind,
    string Table,
    string IndexName,
    IReadOnlyList<string> KeyColumns,
    IReadOnlyList<string> IncludedColumns);

public sealed record AuditEvidence(string Name, string Value);

// Null when nothing was approved. The hashes tie each script file to the approval that produced it.
public sealed record AuditScripts(string Directory, string ApplySha256, string RollbackSha256);

public sealed record AuditIssue(ValidationLevel Level, string Code, string Message);
