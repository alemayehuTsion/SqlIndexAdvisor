using SqlIndexAdvisor.Core.Advice;
using SqlIndexAdvisor.Core.Approval;
using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Rules;
using SqlIndexAdvisor.Core.Validation;

namespace SqlIndexAdvisor.Cli;

internal sealed class ReportPrinter(TextWriter output)
{
    public void PrintSnapshot(DatabaseSnapshot snapshot, string serverVersion, string serverEdition, RuleOptions options)
    {
        var windowStart = snapshot.StatisticsSince == snapshot.ServerStartTime ? "server start" : "database creation";
        output.WriteLine($"{snapshot.DatabaseName} on SQL Server {serverVersion} ({serverEdition})");
        output.WriteLine(
            $"Collected {snapshot.Indexes.Count} indexes, {snapshot.MissingIndexes.Count} missing-index suggestions, " +
            $"{snapshot.ForeignKeys.Count} foreign keys, {snapshot.Columns.Count} columns");
        output.WriteLine(
            $"Statistics cover {snapshot.StatisticsWindow.TotalHours:N1} hours " +
            $"(since {windowStart}, {snapshot.StatisticsSince:yyyy-MM-dd HH:mm zzz})");

        if (options != new RuleOptions())
        {
            output.WriteLine(
                $"Thresholds overridden: minimum window {options.MinimumStatisticsWindow.TotalHours:N1} hours, " +
                $"minimum seeks {options.MinimumMissingIndexSeeks:N0}");
        }
    }

    // The AI text is always printed under the deterministic summary, evidence and validation result: the parser
    // checks the reply's structure, not its facts, so the explanation must never stand alone.
    public void PrintFindings(
        IReadOnlyList<Finding> findings, IReadOnlyList<ProposalValidation> validations, AdviceResult advice, string aiLabel)
    {
        output.WriteLine();
        output.WriteLine(
            $"{findings.Count} findings, {validations.Count} proposed changes, " +
            $"{validations.Count(validation => validation.IsAccepted)} accepted by validation");
        output.WriteLine(advice.Source == AdviceSource.Model
            ? $"Ranked and explained by {aiLabel}"
            : $"Ranked deterministically: {string.Join(" ", advice.Issues.Select(issue => $"{issue.Code} - {issue.Message}"))}");

        foreach (var assessment in advice.Assessments)
        {
            var finding = findings.Single(candidate => candidate.Id == assessment.FindingId);

            output.WriteLine();
            output.WriteLine($"#{assessment.Rank} [{finding.Severity}] {finding.Id}");
            output.WriteLine($"  {finding.Summary}");
            if (finding.Evidence.Count > 0)
            {
                output.WriteLine($"  Evidence: {string.Join(", ", finding.Evidence.Select(evidence => $"{evidence.Name}={evidence.Value}"))}");
            }

            var validation = validations.FirstOrDefault(candidate => candidate.Finding.Id == finding.Id);
            if (finding.ProposedChange is not null && validation is not null)
            {
                output.WriteLine($"  Proposes: {Describe(finding.ProposedChange)} [{(validation.IsAccepted ? "accepted" : "REJECTED")}]");
                PrintIssues(validation.Issues, "    ");
            }

            if (advice.Source == AdviceSource.Model)
            {
                output.WriteLine($"  AI explanation: {assessment.Explanation}");
                if (assessment.Risks.Length > 0)
                {
                    output.WriteLine($"  AI risks: {assessment.Risks}");
                }
            }
        }
    }

    public void PrintRevalidation(ApprovalCheck check)
    {
        output.WriteLine();
        if (check.Approved.Count == 0)
        {
            output.WriteLine("Nothing approved.");
            return;
        }

        output.WriteLine($"Re-validated the {check.Approved.Count} approved proposal(s) as a batch of their own:");
        foreach (var proposal in check.Approved)
        {
            output.WriteLine($"  {Describe(proposal.Original.Finding.ProposedChange!)} ({proposal.Original.Finding.Id})");
            PrintIssues(proposal.NewIssues, "    new ");
            PrintIssues(proposal.Revalidated.Issues.Except(proposal.NewIssues), "    still ");
            PrintIssues(proposal.ClearedIssues, "    no longer ");
        }

        if (!check.NeedsConfirmation && !check.HasErrors)
        {
            output.WriteLine("  No new issues.");
        }
    }

    public static string Describe(IndexChange change) =>
        change switch
        {
            CreateIndex create =>
                $"create {create.IndexName} ({string.Join(", ", create.KeyColumns.Select(key => key.IsDescending ? $"{key.Name} DESC" : key.Name))})" +
                (create.IncludedColumns.Count > 0 ? $" INCLUDE ({string.Join(", ", create.IncludedColumns)})" : ""),
            DropIndex drop => $"drop {drop.IndexName}",
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, "Unknown index change."),
        };

    private void PrintIssues(IEnumerable<ValidationIssue> issues, string prefix)
    {
        foreach (var issue in issues)
        {
            output.WriteLine($"{prefix}{issue.Level}: {issue.Code} - {issue.Message}");
        }
    }
}
