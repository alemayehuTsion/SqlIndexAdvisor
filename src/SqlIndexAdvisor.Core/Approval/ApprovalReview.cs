using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Validation;

namespace SqlIndexAdvisor.Core.Approval;

// The first validation pass assumed every accepted proposal is applied together. A human usually approves less, and
// a smaller batch projects a different index set, so warnings are recomputed for exactly what was approved.
public sealed class ApprovalReview(ProposalValidator validator)
{
    public ApprovalCheck Check(
        DatabaseSnapshot snapshot, IReadOnlyList<ProposalValidation> proposals, IEnumerable<string> approvedFindingIds)
    {
        var approvedIds = new HashSet<string>(approvedFindingIds, StringComparer.OrdinalIgnoreCase);
        EnsureApprovable(proposals, approvedIds);

        var decisions = proposals.Select(proposal => Decide(proposal, approvedIds)).ToList();
        var approved = decisions
            .Where(decision => decision.Outcome == DecisionOutcome.Approved)
            .Select(decision => decision.Proposal)
            .ToList();

        var revalidated = validator.Validate(snapshot, approved.Select(proposal => proposal.Finding).ToList());

        return new ApprovalCheck(decisions, approved.Zip(revalidated, (original, again) => new ApprovedProposal(original, again)).ToList());
    }

    private static ProposalDecision Decide(ProposalValidation proposal, HashSet<string> approvedIds) =>
        new(proposal,
            !proposal.IsAccepted ? DecisionOutcome.BlockedByValidation
            : approvedIds.Contains(proposal.Finding.Id) ? DecisionOutcome.Approved
            : DecisionOutcome.Declined);

    private static void EnsureApprovable(IReadOnlyList<ProposalValidation> proposals, HashSet<string> approvedIds)
    {
        var known = proposals.ToDictionary(proposal => proposal.Finding.Id, StringComparer.OrdinalIgnoreCase);

        var unknown = approvedIds.Where(id => !known.ContainsKey(id)).ToList();
        if (unknown.Count > 0)
        {
            throw new ArgumentException($"Unknown proposal id(s): {string.Join(", ", unknown)}.", nameof(approvedIds));
        }

        var blocked = approvedIds.Where(id => !known[id].IsAccepted).ToList();
        if (blocked.Count > 0)
        {
            throw new ArgumentException(
                $"Proposal(s) rejected by validation cannot be approved: {string.Join(", ", blocked)}.", nameof(approvedIds));
        }
    }
}
