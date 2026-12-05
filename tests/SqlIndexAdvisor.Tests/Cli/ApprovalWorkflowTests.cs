using SqlIndexAdvisor.Cli;
using SqlIndexAdvisor.Core.Approval;
using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Rules;
using SqlIndexAdvisor.Core.Validation;

using SqlIndexAdvisor.Tests.Rules;

using static SqlIndexAdvisor.Tests.Rules.SnapshotBuilder;

namespace SqlIndexAdvisor.Tests.Cli;

public class ApprovalWorkflowTests
{
    private static readonly DatabaseSnapshot Orders =
        Snapshot()
            .WithColumn("Orders", "OrderId")
            .WithColumn("Orders", "CustomerId")
            .WithColumn("Orders", "OrderDate", type: "datetime2", maxLengthBytes: 6)
            .WithIndex("Orders", "PK_Orders", keys: ["OrderId"], isClustered: true, isPrimaryKey: true)
            .WithIndex("Orders", "IX_Orders_CustomerId", keys: ["CustomerId"])
            .WithForeignKey("FK_Orders_Customers", "Orders", ["CustomerId"], "Customers")
            .Build();

    // A wider index replacing the narrow foreign key index: one group, because both lead on CustomerId.
    private static readonly IReadOnlyList<ProposalValidation> Proposals = new ProposalValidator().Validate(Orders,
    [
        Proposal(new CreateIndex(Dbo("Orders"), "IX_Orders_CustomerId_OrderDate",
            [new IndexKeyColumn("CustomerId", IsDescending: false), new IndexKeyColumn("OrderDate", IsDescending: false)], [])),
        Proposal(new DropIndex(Dbo("Orders"), "IX_Orders_CustomerId")),
    ]);

    private static string DropId => Proposals[1].Finding.Id;

    [Fact]
    public void RecordsWithoutAskingWhenNothingNewComesUp()
    {
        var (workflow, _) = Workflow("a\n");

        var check = workflow.Interactive(Orders, Proposals);

        Assert.Equal(2, check.Approved.Count);
    }

    [Fact]
    public void LetsTheHumanChangeChoicesAfterANewWarning()
    {
        var (workflow, output) = Workflow("2\nc\na\n");

        var check = workflow.Interactive(Orders, Proposals);

        Assert.Equal(2, check.Approved.Count);
        Assert.Contains("new Warning: drop-unindexes-foreign-key", output.ToString());
    }

    [Fact]
    public void RecordsANewWarningOnlyWhenConfirmed()
    {
        var (workflow, _) = Workflow("2\ny\n");

        var check = workflow.Interactive(Orders, Proposals);

        Assert.True(check.NeedsConfirmation);
        Assert.Equal([DropId], check.Approved.Select(proposal => proposal.Original.Finding.Id));
    }

    [Fact]
    public void CancellingAfterANewWarningRecordsNothing()
    {
        var (workflow, _) = Workflow("2\nn\n");

        var error = Assert.Throws<CliException>(() => workflow.Interactive(Orders, Proposals));

        Assert.Equal(ExitCode.Cancelled, error.ExitCode);
    }

    [Fact]
    public void ListedIdsAreRecordedWithTheirNewWarnings()
    {
        var (workflow, output) = Workflow("");

        var check = workflow.Listed(Orders, Proposals, [DropId]);

        Assert.True(check.NeedsConfirmation);
        Assert.Contains("drop-unindexes-foreign-key", output.ToString());
    }

    [Fact]
    public void ListedUnknownIdsAreUsageErrorsThatNameTheApprovableIds()
    {
        var (workflow, _) = Workflow("");

        var error = Assert.Throws<CliException>(() => workflow.Listed(Orders, Proposals, ["test:dbo.Orders:IX_Nope"]));

        Assert.Equal(ExitCode.Usage, error.ExitCode);
        Assert.Contains(DropId, error.Message);
    }

    private static (ApprovalWorkflow Workflow, StringWriter Output) Workflow(string answers)
    {
        var output = new StringWriter();
        var workflow = new ApprovalWorkflow(
            new ApprovalReview(new ProposalValidator()),
            new ApprovalPrompt(new StringReader(answers), output),
            new ReportPrinter(output));
        return (workflow, output);
    }

    private static Finding Proposal(IndexChange change) =>
        new("test", Severity.Medium, change.Table, change.IndexName, "Test proposal.", [], change);
}
