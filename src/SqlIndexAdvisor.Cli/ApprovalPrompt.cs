using SqlIndexAdvisor.Core.Approval;
using SqlIndexAdvisor.Core.Validation;

namespace SqlIndexAdvisor.Cli;

internal enum Confirmation
{
    Record,
    Change,
    Cancel,
}

internal sealed class ApprovalPrompt(TextReader input, TextWriter output)
{
    public IReadOnlyList<string> ChooseApprovals(IReadOnlyList<ProposalGroup> groups)
    {
        var approvedIds = new List<string>();

        for (var index = 0; index < groups.Count; index++)
        {
            var group = groups[index];
            PrintGroup(group, index + 1, groups.Count);

            if (!group.Proposals.Any(proposal => proposal.IsAccepted))
            {
                output.WriteLine("  Nothing here can be approved: every proposal was rejected by validation.");
                continue;
            }

            approvedIds.AddRange(AskSelection(group.Proposals).Select(proposal => proposal.Finding.Id));
        }

        return approvedIds;
    }

    public Confirmation ConfirmNewIssues()
    {
        while (true)
        {
            output.Write("The approved set raises new issues. Record it anyway? y = yes, c = change choices, n = cancel [n]: ");
            switch (ReadAnswer())
            {
                case "y" or "yes":
                    return Confirmation.Record;
                case "c" or "change":
                    return Confirmation.Change;
                case "" or "n" or "no":
                    return Confirmation.Cancel;
                default:
                    output.WriteLine("Please answer y, c or n.");
                    break;
            }
        }
    }

    // Numbers are 1-based positions within the group, as printed. Returns the chosen proposals or why the answer
    // cannot be used; an empty answer approves nothing, so pressing Enter is always the safe choice.
    internal static (IReadOnlyList<ProposalValidation>? Selected, string? Problem) ParseSelection(
        string answer, IReadOnlyList<ProposalValidation> proposals)
    {
        switch (answer)
        {
            case "" or "n" or "none":
                return ([], null);
            case "a" or "all":
                return (proposals.Where(proposal => proposal.IsAccepted).ToList(), null);
        }

        var positions = new SortedSet<int>();
        foreach (var token in answer.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(token, out var position) || position < 1 || position > proposals.Count)
            {
                return (null, $"'{token}' is not a number from 1 to {proposals.Count}.");
            }

            if (!proposals[position - 1].IsAccepted)
            {
                return (null, $"{position} was rejected by validation and cannot be approved.");
            }

            positions.Add(position);
        }

        return (positions.Select(position => proposals[position - 1]).ToList(), null);
    }

    private IReadOnlyList<ProposalValidation> AskSelection(IReadOnlyList<ProposalValidation> proposals)
    {
        while (true)
        {
            output.Write("  Approve which? a = all, n = none, or numbers such as 1,3 [n]: ");
            var (selected, problem) = ParseSelection(ReadAnswer(), proposals);
            if (selected is not null)
            {
                return selected;
            }

            output.WriteLine($"  {problem}");
        }
    }

    private void PrintGroup(ProposalGroup group, int number, int count)
    {
        output.WriteLine();
        output.WriteLine(group.LeadingColumn is null
            ? $"Group {number} of {count}: {group.Table}"
            : $"Group {number} of {count}: {group.Table}, indexes leading on {group.LeadingColumn}");

        for (var index = 0; index < group.Proposals.Count; index++)
        {
            var proposal = group.Proposals[index];
            var state = proposal.IsAccepted ? "" : " [REJECTED]";
            output.WriteLine($"  {index + 1}. {ReportPrinter.Describe(proposal.Finding.ProposedChange!)}{state}");
            output.WriteLine($"     {proposal.Finding.Id}");
            foreach (var issue in proposal.Issues)
            {
                output.WriteLine($"     {issue.Level}: {issue.Code} - {issue.Message}");
            }
        }
    }

    private string ReadAnswer() =>
        input.ReadLine()?.Trim().ToLowerInvariant()
        ?? throw new CliException("Input ended before every question was answered; nothing was recorded.", ExitCode.Cancelled);
}
