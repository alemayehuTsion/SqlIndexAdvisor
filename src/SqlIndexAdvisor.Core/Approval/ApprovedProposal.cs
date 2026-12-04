using SqlIndexAdvisor.Core.Validation;

namespace SqlIndexAdvisor.Core.Approval;

// Issues are compared as whole values: a warning whose message changed, such as a new index count, is reported as
// cleared and new rather than hidden.
public sealed record ApprovedProposal(ProposalValidation Original, ProposalValidation Revalidated)
{
    public IReadOnlyList<ValidationIssue> NewIssues => Revalidated.Issues.Except(Original.Issues).ToList();

    public IReadOnlyList<ValidationIssue> ClearedIssues => Original.Issues.Except(Revalidated.Issues).ToList();
}
