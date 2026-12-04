namespace SqlIndexAdvisor.Core.Approval;

public sealed record ApprovalCheck(IReadOnlyList<ProposalDecision> Decisions, IReadOnlyList<ApprovedProposal> Approved)
{
    public bool HasErrors => Approved.Any(proposal => !proposal.Revalidated.IsAccepted);

    public bool NeedsConfirmation => Approved.Any(proposal => proposal.NewIssues.Count > 0);
}
