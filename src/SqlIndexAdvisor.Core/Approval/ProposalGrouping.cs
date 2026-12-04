using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Rules;
using SqlIndexAdvisor.Core.Validation;

namespace SqlIndexAdvisor.Core.Approval;

// Indexes that start with the same key column serve the same seeks, so proposals on them compete: approving each one
// on its own can drop both of two duplicate indexes, or keep a narrow index next to its wider replacement. The human
// decides such proposals together.
public static class ProposalGrouping
{
    // Groups and the proposals inside them keep the order they arrive in, so a ranking chosen by the caller survives.
    public static IReadOnlyList<ProposalGroup> Group(DatabaseSnapshot snapshot, IEnumerable<ProposalValidation> proposals) =>
        proposals
            .Where(proposal => proposal.Finding.ProposedChange is not null)
            .Select(proposal => (Proposal: proposal, LeadingColumn: LeadingColumn(snapshot, proposal.Finding.ProposedChange!)))
            .GroupBy(item => GroupKey(item.Proposal.Finding, item.LeadingColumn))
            .Select(group => new ProposalGroup(
                group.First().Proposal.Finding.ProposedChange!.Table,
                group.First().LeadingColumn,
                group.Select(item => item.Proposal).ToList()))
            .ToList();

    private static string? LeadingColumn(DatabaseSnapshot snapshot, IndexChange change) =>
        change switch
        {
            CreateIndex create => create.KeyColumns.FirstOrDefault()?.Name,
            DropIndex drop => snapshot.Indexes
                .FirstOrDefault(index => index.Table == drop.Table && SameName(index.Name, drop.IndexName))
                ?.KeyColumns.FirstOrDefault()?.Name,
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, "Unknown index change."),
        };

    // Without a leading column there is nothing to compare, so the proposal stands alone; finding ids are unique.
    private static (QualifiedName Table, string Identity) GroupKey(Finding finding, string? leadingColumn) =>
        (finding.ProposedChange!.Table, leadingColumn?.ToUpperInvariant() ?? $"finding:{finding.Id}");

    private static bool SameName(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
}
