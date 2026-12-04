using SqlIndexAdvisor.Core.Approval;
using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Rules;
using SqlIndexAdvisor.Core.Validation;

using SqlIndexAdvisor.Tests.Rules;

using static SqlIndexAdvisor.Tests.Rules.SnapshotBuilder;

namespace SqlIndexAdvisor.Tests.Approval;

public class ApprovalReviewTests
{
    private const string WideCreate = "test:dbo.Orders:IX_Orders_CustomerId_OrderDate";
    private const string NarrowDrop = "test:dbo.Orders:IX_Orders_CustomerId";
    private const string ProtectedDrop = "test:dbo.Orders:PK_Orders";

    private static DatabaseSnapshot Orders() =>
        Snapshot()
            .WithColumn("Orders", "OrderId")
            .WithColumn("Orders", "CustomerId")
            .WithColumn("Orders", "OrderDate", type: "datetime2", maxLengthBytes: 6)
            .WithIndex("Orders", "PK_Orders", keys: ["OrderId"], isClustered: true, isPrimaryKey: true)
            .WithIndex("Orders", "IX_Orders_CustomerId", keys: ["CustomerId"])
            .WithForeignKey("FK_Orders_Customers", "Orders", ["CustomerId"], "Customers")
            .Build();

    // Replacing the narrow foreign key index with a wider one: fine together, but the drop alone unindexes the key.
    private static (DatabaseSnapshot Snapshot, IReadOnlyList<ProposalValidation> Proposals) ReplaceNarrowIndex(
        ProposalValidator? validator = null)
    {
        var snapshot = Orders();
        var proposals = (validator ?? new ProposalValidator()).Validate(snapshot,
        [
            Proposal(new CreateIndex(Dbo("Orders"), "IX_Orders_CustomerId_OrderDate",
                [new IndexKeyColumn("CustomerId", IsDescending: false), new IndexKeyColumn("OrderDate", IsDescending: false)], [])),
            Proposal(new DropIndex(Dbo("Orders"), "IX_Orders_CustomerId")),
            Proposal(new DropIndex(Dbo("Orders"), "PK_Orders")),
        ]);
        return (snapshot, proposals);
    }

    [Fact]
    public void RecordsAnOutcomeForEveryProposal()
    {
        var (snapshot, proposals) = ReplaceNarrowIndex();

        var check = new ApprovalReview(new ProposalValidator()).Check(snapshot, proposals, [WideCreate]);

        Assert.Equal(
            [DecisionOutcome.Approved, DecisionOutcome.Declined, DecisionOutcome.BlockedByValidation],
            check.Decisions.Select(decision => decision.Outcome));
        Assert.Equal([WideCreate], check.Approved.Select(proposal => proposal.Original.Finding.Id));
    }

    [Fact]
    public void ApprovingTheWholeBatchRaisesNothingNew()
    {
        var (snapshot, proposals) = ReplaceNarrowIndex();

        var check = new ApprovalReview(new ProposalValidator()).Check(snapshot, proposals, [WideCreate, NarrowDrop]);

        Assert.All(check.Approved, proposal => Assert.Empty(proposal.Revalidated.Issues));
        Assert.False(check.NeedsConfirmation);
        Assert.False(check.HasErrors);
    }

    [Fact]
    public void ApprovingADropWithoutItsReplacementRaisesANewWarning()
    {
        var (snapshot, proposals) = ReplaceNarrowIndex();

        var check = new ApprovalReview(new ProposalValidator()).Check(snapshot, proposals, [NarrowDrop]);

        var drop = Assert.Single(check.Approved);
        Assert.Empty(drop.Original.Issues);
        Assert.Equal(["drop-unindexes-foreign-key"], drop.NewIssues.Select(issue => issue.Code));
        Assert.True(check.NeedsConfirmation);
        Assert.False(check.HasErrors);
    }

    [Fact]
    public void ApprovingLessCanClearAWarning()
    {
        var validator = new ProposalValidator(new ValidatorOptions { MaxNonclusteredIndexesPerTable = 2 });
        var snapshot = Orders();
        var proposals = validator.Validate(snapshot,
        [
            Proposal(new CreateIndex(Dbo("Orders"), "IX_Orders_OrderDate", [new IndexKeyColumn("OrderDate", IsDescending: false)], [])),
            Proposal(new CreateIndex(Dbo("Orders"), "IX_Orders_OrderId_OrderDate",
                [new IndexKeyColumn("OrderId", IsDescending: false), new IndexKeyColumn("OrderDate", IsDescending: false)], [])),
        ]);
        var first = proposals[0];

        var check = new ApprovalReview(validator).Check(snapshot, proposals, [first.Finding.Id]);

        var approved = Assert.Single(check.Approved);
        Assert.Equal(["too-many-indexes"], first.Issues.Select(issue => issue.Code));
        Assert.Equal(["too-many-indexes"], approved.ClearedIssues.Select(issue => issue.Code));
        Assert.Empty(approved.Revalidated.Issues);
        Assert.False(check.NeedsConfirmation);
    }

    [Fact]
    public void DecliningADropCanRaiseTooManyIndexes()
    {
        var validator = new ProposalValidator(new ValidatorOptions { MaxNonclusteredIndexesPerTable = 1 });
        var snapshot = Orders();
        var proposals = validator.Validate(snapshot,
        [
            Proposal(new CreateIndex(Dbo("Orders"), "IX_Orders_OrderDate", [new IndexKeyColumn("OrderDate", IsDescending: false)], [])),
            Proposal(new DropIndex(Dbo("Orders"), "IX_Orders_CustomerId")),
        ]);
        var create = proposals[0];

        var check = new ApprovalReview(validator).Check(snapshot, proposals, [create.Finding.Id]);

        var approved = Assert.Single(check.Approved);
        Assert.Empty(create.Issues);
        Assert.Equal(["too-many-indexes"], approved.NewIssues.Select(issue => issue.Code));
        Assert.Empty(approved.ClearedIssues);

        var both = new ApprovalReview(validator).Check(snapshot, proposals, [create.Finding.Id, proposals[1].Finding.Id]);
        Assert.False(both.NeedsConfirmation);
    }

    [Fact]
    public void ApprovingNothingDeclinesEveryAcceptedProposal()
    {
        var (snapshot, proposals) = ReplaceNarrowIndex();

        var check = new ApprovalReview(new ProposalValidator()).Check(snapshot, proposals, []);

        Assert.Empty(check.Approved);
        Assert.Equal(2, check.Decisions.Count(decision => decision.Outcome == DecisionOutcome.Declined));
    }

    [Fact]
    public void MatchesIdsIgnoringCase()
    {
        var (snapshot, proposals) = ReplaceNarrowIndex();

        var check = new ApprovalReview(new ProposalValidator()).Check(snapshot, proposals, [WideCreate.ToUpperInvariant()]);

        Assert.Single(check.Approved);
    }

    [Fact]
    public void RefusesUnknownIds()
    {
        var (snapshot, proposals) = ReplaceNarrowIndex();

        var error = Assert.Throws<ArgumentException>(() =>
            new ApprovalReview(new ProposalValidator()).Check(snapshot, proposals, ["test:dbo.Orders:IX_Nope"]));

        Assert.Contains("IX_Nope", error.Message);
    }

    [Fact]
    public void RefusesToApproveAProposalRejectedByValidation()
    {
        var (snapshot, proposals) = ReplaceNarrowIndex();

        var error = Assert.Throws<ArgumentException>(() =>
            new ApprovalReview(new ProposalValidator()).Check(snapshot, proposals, [ProtectedDrop]));

        Assert.Contains("PK_Orders", error.Message);
    }

    private static Finding Proposal(IndexChange change) =>
        new("test", Severity.Medium, change.Table, change.IndexName, "Test proposal.", [], change);
}
