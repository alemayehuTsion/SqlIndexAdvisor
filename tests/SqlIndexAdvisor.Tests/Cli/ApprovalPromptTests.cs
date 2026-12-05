using SqlIndexAdvisor.Cli;
using SqlIndexAdvisor.Core.Approval;
using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Rules;
using SqlIndexAdvisor.Core.Validation;

using SqlIndexAdvisor.Tests.Rules;

using static SqlIndexAdvisor.Tests.Rules.SnapshotBuilder;

namespace SqlIndexAdvisor.Tests.Cli;

public class ApprovalPromptTests
{
    private static readonly ProposalValidation First = Proposal("IX_A");
    private static readonly ProposalValidation Rejected = Proposal("PK_T", ValidationIssue.Error("drop-protected", "Protected."));
    private static readonly ProposalValidation Third = Proposal("IX_C");
    private static readonly IReadOnlyList<ProposalValidation> Group = [First, Rejected, Third];

    [Theory]
    [InlineData("")]
    [InlineData("n")]
    [InlineData("none")]
    public void AnEmptyOrNoAnswerApprovesNothing(string answer)
    {
        Assert.Empty(ApprovalPrompt.ParseSelection(answer, Group).Selected!);
    }

    [Fact]
    public void AllApprovesOnlyAcceptedProposals()
    {
        Assert.Equal([First, Third], ApprovalPrompt.ParseSelection("a", Group).Selected!);
    }

    [Theory]
    [InlineData("1,3")]
    [InlineData("3 1")]
    [InlineData("1, 3, 1")]
    public void NumbersSelectByPositionInOrderWithoutRepeats(string answer)
    {
        Assert.Equal([First, Third], ApprovalPrompt.ParseSelection(answer, Group).Selected!);
    }

    [Theory]
    [InlineData("4", "not a number from 1 to 3")]
    [InlineData("0", "not a number from 1 to 3")]
    [InlineData("x", "not a number from 1 to 3")]
    [InlineData("2", "rejected by validation")]
    public void RefusesAnswersThatCannotBeUsed(string answer, string problem)
    {
        var (selected, message) = ApprovalPrompt.ParseSelection(answer, Group);

        Assert.Null(selected);
        Assert.Contains(problem, message);
    }

    [Fact]
    public void AsksAgainUntilTheAnswerIsUsable()
    {
        var output = new StringWriter();
        var prompt = new ApprovalPrompt(new StringReader("2\n9\n3\n"), output);

        var approved = prompt.ChooseApprovals([new ProposalGroup(Dbo("T"), "Id", Group)]);

        Assert.Equal([Third.Finding.Id], approved);
        Assert.Contains("[REJECTED]", output.ToString());
    }

    [Fact]
    public void SkipsGroupsWithNothingToApprove()
    {
        var prompt = new ApprovalPrompt(new StringReader(""), new StringWriter());

        Assert.Empty(prompt.ChooseApprovals([new ProposalGroup(Dbo("T"), "Id", [Rejected])]));
    }

    [Fact]
    public void EndOfInputCancelsWithoutRecording()
    {
        var prompt = new ApprovalPrompt(new StringReader("a\n"), new StringWriter());

        var error = Assert.Throws<CliException>(() => prompt.ChooseApprovals(
            [new ProposalGroup(Dbo("T"), "A", [First]), new ProposalGroup(Dbo("T"), "C", [Third])]));

        Assert.Equal(ExitCode.Cancelled, error.ExitCode);
    }

    [Theory]
    [InlineData("y\n", "Record")]
    [InlineData("c\n", "Change")]
    [InlineData("\n", "Cancel")]
    [InlineData("maybe\nn\n", "Cancel")]
    public void ConfirmationDefaultsToCancel(string input, string expected)
    {
        var prompt = new ApprovalPrompt(new StringReader(input), new StringWriter());

        Assert.Equal(Enum.Parse<Confirmation>(expected), prompt.ConfirmNewIssues());
    }

    private static ProposalValidation Proposal(string indexName, params ValidationIssue[] issues)
    {
        var change = new DropIndex(Dbo("T"), indexName);
        return new(new Finding("test", Severity.Medium, change.Table, indexName, "Test proposal.", [], change), issues);
    }
}
