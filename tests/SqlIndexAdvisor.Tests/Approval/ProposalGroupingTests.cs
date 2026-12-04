using SqlIndexAdvisor.Core.Approval;
using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Rules;
using SqlIndexAdvisor.Core.Validation;

using SqlIndexAdvisor.Tests.Rules;

using static SqlIndexAdvisor.Tests.Rules.SnapshotBuilder;

namespace SqlIndexAdvisor.Tests.Approval;

public class ProposalGroupingTests
{
    private static DatabaseSnapshot Shop() =>
        Snapshot()
            .WithIndex("Customers", "PK_Customers", keys: ["CustomerId"], isClustered: true, isPrimaryKey: true)
            .WithIndex("Customers", "IX_Customers_Email", keys: ["Email"])
            .WithIndex("Customers", "IX_Customers_Email_Copy", keys: ["Email"])
            .WithIndex("Orders", "PK_Orders", keys: ["OrderId"], isClustered: true, isPrimaryKey: true)
            .WithIndex("Orders", "IX_Orders_CustomerId", keys: ["CustomerId"])
            .WithIndex("Orders", "IX_Orders_Status", keys: ["Status"])
            .Build();

    [Fact]
    public void GroupsDropsOfIndexesWithTheSameLeadingColumn()
    {
        var groups = ProposalGrouping.Group(Shop(),
        [
            Proposal(Drop("Customers", "IX_Customers_Email")),
            Proposal(Drop("Customers", "IX_Customers_Email_Copy")),
        ]);

        var group = Assert.Single(groups);
        Assert.Equal(Dbo("Customers"), group.Table);
        Assert.Equal("Email", group.LeadingColumn);
        Assert.Equal(["IX_Customers_Email", "IX_Customers_Email_Copy"], IndexNames(group));
    }

    [Fact]
    public void GroupsACreateWithTheDropOfTheIndexItReplaces()
    {
        var groups = ProposalGrouping.Group(Shop(),
        [
            Proposal(Create("Orders", "IX_Orders_CustomerId_OrderDate", "CustomerId", "OrderDate")),
            Proposal(Drop("Orders", "IX_Orders_CustomerId")),
        ]);

        Assert.Equal(["IX_Orders_CustomerId_OrderDate", "IX_Orders_CustomerId"], IndexNames(Assert.Single(groups)));
    }

    [Fact]
    public void KeepsDifferentLeadingColumnsApart()
    {
        var groups = ProposalGrouping.Group(Shop(),
        [
            Proposal(Drop("Orders", "IX_Orders_CustomerId")),
            Proposal(Drop("Orders", "IX_Orders_Status")),
        ]);

        Assert.Equal(2, groups.Count);
    }

    [Fact]
    public void KeepsTablesApartEvenWithTheSameLeadingColumn()
    {
        var groups = ProposalGrouping.Group(Shop(),
        [
            Proposal(Create("Customers", "IX_Customers_CustomerId_Name", "CustomerId", "Name")),
            Proposal(Drop("Orders", "IX_Orders_CustomerId")),
        ]);

        Assert.Equal(2, groups.Count);
    }

    [Fact]
    public void ComparesLeadingColumnsIgnoringCase()
    {
        var groups = ProposalGrouping.Group(Shop(),
        [
            Proposal(Create("Orders", "IX_Orders_customerid_OrderDate", "customerid", "OrderDate")),
            Proposal(Drop("Orders", "ix_orders_customerid")),
        ]);

        Assert.Single(groups);
    }

    [Fact]
    public void KeepsADropOfAnUnknownIndexOnItsOwn()
    {
        var groups = ProposalGrouping.Group(Shop(),
        [
            Proposal(Drop("Orders", "IX_Orders_Gone")),
            Proposal(Drop("Orders", "IX_Orders_AlsoGone")),
        ]);

        Assert.Equal(2, groups.Count);
        Assert.All(groups, group => Assert.Null(group.LeadingColumn));
    }

    [Fact]
    public void KeepsRejectedProposalsSoTheyCanBeShown()
    {
        var rejected = Proposal(Drop("Orders", "PK_Orders"), ValidationIssue.Error("drop-protected", "Protected."));

        var group = Assert.Single(ProposalGrouping.Group(Shop(), [rejected]));

        Assert.False(Assert.Single(group.Proposals).IsAccepted);
    }

    [Fact]
    public void SkipsFindingsWithoutAProposedChange()
    {
        var info = new ProposalValidation(
            new Finding("test", Severity.Info, Dbo("Orders"), "Nothing", "Nothing to do.", [], ProposedChange: null), []);

        Assert.Empty(ProposalGrouping.Group(Shop(), [info]));
    }

    [Fact]
    public void KeepsTheOrderOfFirstAppearance()
    {
        var groups = ProposalGrouping.Group(Shop(),
        [
            Proposal(Drop("Orders", "IX_Orders_Status")),
            Proposal(Drop("Customers", "IX_Customers_Email_Copy")),
            Proposal(Drop("Customers", "IX_Customers_Email")),
        ]);

        Assert.Equal(["IX_Orders_Status"], IndexNames(groups[0]));
        Assert.Equal(["IX_Customers_Email_Copy", "IX_Customers_Email"], IndexNames(groups[1]));
    }

    private static ProposalValidation Proposal(IndexChange change, params ValidationIssue[] issues) =>
        new(new Finding("test", Severity.Medium, change.Table, change.IndexName, "Test proposal.", [], change), issues);

    private static DropIndex Drop(string table, string name) => new(Dbo(table), name);

    private static CreateIndex Create(string table, string name, params string[] keys) =>
        new(Dbo(table), name, keys.Select(key => new IndexKeyColumn(key, IsDescending: false)).ToList(), []);

    private static IEnumerable<string> IndexNames(ProposalGroup group) =>
        group.Proposals.Select(proposal => proposal.Finding.ProposedChange!.IndexName);
}
