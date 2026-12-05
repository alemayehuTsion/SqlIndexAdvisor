using SqlIndexAdvisor.Core.Approval;
using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Validation;

namespace SqlIndexAdvisor.Cli;

internal sealed class ApprovalWorkflow(ApprovalReview review, ApprovalPrompt prompt, ReportPrinter report)
{
    public ApprovalCheck Interactive(DatabaseSnapshot snapshot, IReadOnlyList<ProposalValidation> proposals)
    {
        var groups = ProposalGrouping.Group(snapshot, proposals);

        while (true)
        {
            var check = review.Check(snapshot, proposals, prompt.ChooseApprovals(groups));
            report.PrintRevalidation(check);
            EnsureNoErrors(check);

            if (!check.NeedsConfirmation)
            {
                return check;
            }

            switch (prompt.ConfirmNewIssues())
            {
                case Confirmation.Record:
                    return check;
                case Confirmation.Cancel:
                    throw new CliException("Approval cancelled; nothing was recorded.", ExitCode.Cancelled);
            }
        }
    }

    // Listed ids come from a script, so there is nobody to confirm new warnings; they are printed and recorded.
    public ApprovalCheck Listed(DatabaseSnapshot snapshot, IReadOnlyList<ProposalValidation> proposals, IReadOnlyList<string> approvedIds)
    {
        EnsureApprovable(proposals, approvedIds);

        var check = review.Check(snapshot, proposals, approvedIds);
        report.PrintRevalidation(check);
        EnsureNoErrors(check);
        return check;
    }

    private static void EnsureApprovable(IReadOnlyList<ProposalValidation> proposals, IReadOnlyList<string> approvedIds)
    {
        var approvable = proposals.Where(proposal => proposal.IsAccepted).Select(proposal => proposal.Finding.Id).ToList();
        var refused = approvedIds.Where(id => !approvable.Contains(id, StringComparer.OrdinalIgnoreCase)).ToList();

        if (refused.Count > 0)
        {
            throw new CliException(
                $"Cannot approve {string.Join(", ", refused)}: not a proposal that passed validation. " +
                $"Approvable ids: {(approvable.Count > 0 ? string.Join(", ", approvable) : "none")}.",
                ExitCode.Usage);
        }
    }

    // Errors depend only on the snapshot, so they cannot appear for a subset of accepted proposals; if one does, a
    // check changed and the approval must not be recorded on a guess.
    private static void EnsureNoErrors(ApprovalCheck check)
    {
        if (check.HasErrors)
        {
            throw new CliException("Re-validation rejected an approved proposal; nothing was recorded.", ExitCode.Validation);
        }
    }
}
