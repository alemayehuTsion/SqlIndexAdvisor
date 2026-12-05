using SqlIndexAdvisor.Core.Audit;
using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Rules;
using SqlIndexAdvisor.Core.Scripts;

using SqlIndexAdvisor.Tests.Rules;

using static SqlIndexAdvisor.Tests.Rules.SnapshotBuilder;

namespace SqlIndexAdvisor.Tests.Scripts;

public class ScriptGeneratorTests
{
    private static readonly AuditContext Context =
        new(new DateTimeOffset(2026, 12, 5, 9, 30, 0, TimeSpan.Zero), "SHOP\\reviewer", "TEST-PC", "17.0.1155.3", "None", AiModel: null);

    private static readonly IndexStorage LookupStorage = IndexStorage.Default with
    {
        FillFactor = 90,
        IsPadded = true,
        DataCompression = "PAGE",
        AllowPageLocks = false,
        OptimizeForSequentialKey = true,
        StatisticsNoRecompute = true,
    };

    private static readonly DatabaseSnapshot Shop =
        Snapshot()
            .WithIndex("Customers", "PK_Customers", keys: ["CustomerId"], isClustered: true, isPrimaryKey: true)
            .WithIndex("Customers", "IX_Customers_Email", keys: ["Email"])
            .WithIndex("Customers", "IX_Customers_EmailLookup", keys: ["Email"], storage: LookupStorage)
            .WithIndex("Customers", "IX_Customers_Active", keys: ["Email"], includes: ["Name", "City"], filter: "([IsActive]=(1))")
            .Build();

    private static readonly Finding CreateOrders = Create("IX_Orders_CustomerId_OrderDate", ["CustomerId", "OrderDate DESC"], ["Status"]);
    private static readonly Finding DropLookup = Drop("IX_Customers_EmailLookup");

    [Fact]
    public void BothScriptsParse()
    {
        var scripts = Generate(DropLookup, CreateOrders);

        Assert.Empty(SqlSyntax.Errors(scripts.Apply));
        Assert.Empty(SqlSyntax.Errors(scripts.Rollback));
    }

    [Fact]
    public void ApplyCreatesBeforeItDrops()
    {
        var apply = Generate(DropLookup, CreateOrders).Apply;

        Assert.True(apply.IndexOf("CREATE NONCLUSTERED INDEX [IX_Orders_CustomerId_OrderDate]", StringComparison.Ordinal)
                    < apply.IndexOf("DROP INDEX [IX_Customers_EmailLookup]", StringComparison.Ordinal));
    }

    [Fact]
    public void RollbackReversesApplyAndRestoresTheOriginalOptions()
    {
        var rollback = Generate(DropLookup, CreateOrders).Rollback;

        Assert.True(rollback.IndexOf("CREATE NONCLUSTERED INDEX [IX_Customers_EmailLookup]", StringComparison.Ordinal)
                    < rollback.IndexOf("DROP INDEX [IX_Orders_CustomerId_OrderDate]", StringComparison.Ordinal));
        Assert.Contains(
            "WITH (PAD_INDEX = ON, FILLFACTOR = 90, STATISTICS_NORECOMPUTE = ON, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = OFF, " +
            "OPTIMIZE_FOR_SEQUENTIAL_KEY = ON, DATA_COMPRESSION = PAGE)",
            rollback);
        Assert.Contains("ON [PRIMARY];", rollback);
        Assert.Contains("-- Undoes these changes made by apply.sql:\n--   create IX_Orders_CustomerId_OrderDate", rollback);
    }

    [Fact]
    public void ApplyCreatesWithServerDefaults()
    {
        var apply = Generate(CreateOrders).Apply;

        Assert.Contains(
            "CREATE NONCLUSTERED INDEX [IX_Orders_CustomerId_OrderDate] ON [dbo].[Orders] ([CustomerId] ASC, [OrderDate] DESC)\n" +
            "        INCLUDE ([Status]);",
            apply);
        Assert.DoesNotContain("WITH (", apply);
    }

    [Fact]
    public void OnlineIsAddedOnlyWhenAskedFor()
    {
        var scripts = new ScriptGenerator(new ScriptOptions { Online = true }).Generate(Shop, [DropLookup, CreateOrders], Context);

        Assert.Contains("WITH (ONLINE = ON);", scripts.Apply);
        Assert.Contains("DATA_COMPRESSION = PAGE, ONLINE = ON)", scripts.Rollback);
        Assert.DoesNotContain("ONLINE", Generate(DropLookup, CreateOrders).Apply);
    }

    [Fact]
    public void EveryDriftCheckRunsBeforeAnyChange()
    {
        var scripts = Generate(DropLookup, CreateOrders);

        foreach (var script in new[] { scripts.Apply, scripts.Rollback })
        {
            var changes = script.IndexOf("-- Changes\n", StringComparison.Ordinal);
            Assert.True(changes > 0);
            Assert.Equal(2, Occurrences(script[..changes], "THROW 50001")); // Orders and Customers exist
            Assert.Equal(2, Occurrences(script[..changes], "THROW 50002")); // both indexes match the snapshot
            Assert.Equal(0, Occurrences(script[changes..], "THROW"));
        }
    }

    [Fact]
    public void DriftChecksCompareTheExactColumnsAndFilter()
    {
        var apply = Generate(Drop("IX_Customers_Active"), CreateOrders).Apply;

        Assert.Contains("<> N'CustomerId, OrderDate DESC, INCLUDE Status'", apply);
        Assert.Contains("<> N'Email, INCLUDE City, INCLUDE Name'", apply);
        Assert.Contains("ISNULL(i.filter_definition, N'') <> N'([IsActive]=(1))'", apply);
    }

    [Fact]
    public void RollbackRecreatesTheFilter()
    {
        var rollback = Generate(Drop("IX_Customers_Active")).Rollback;

        Assert.Contains("INCLUDE ([Name], [City])\n        WHERE ([IsActive]=(1))", rollback);
    }

    [Fact]
    public void QuotesAwkwardNamesSafely()
    {
        var awkward = Create("IX_O'Brien]Index", ["Last]Name"], []);

        var scripts = Generate(awkward);

        Assert.Empty(SqlSyntax.Errors(scripts.Apply));
        Assert.Contains("[IX_O'Brien]]Index]", scripts.Apply);
        Assert.Contains("N'IX_O''Brien]Index'", scripts.Apply);
    }

    [Fact]
    public void TextFromFindingsCannotEscapeItsComment()
    {
        var hostile = CreateOrders with { Summary = "Looks harmless.\nDROP TABLE dbo.Orders; --" };

        var apply = Generate(hostile).Apply;

        Assert.DoesNotContain(apply.Split('\n'), line => line.StartsWith("DROP TABLE", StringComparison.Ordinal));
        Assert.Contains("--     Looks harmless. DROP TABLE dbo.Orders; --", apply);
    }

    [Fact]
    public void UsesOneLineEndingThroughout()
    {
        Assert.DoesNotContain("\r", Generate(DropLookup, CreateOrders).Apply);
    }

    [Fact]
    public void RefusesAnEmptyApproval()
    {
        Assert.Throws<ArgumentException>(() => Generate());
    }

    [Fact]
    public void RefusesToScriptAPartitionedDrop()
    {
        var snapshot = Snapshot()
            .WithIndex("Orders", "IX_Orders_OrderDate", keys: ["OrderDate"],
                storage: IndexStorage.Default with { DataSpace = "PS_OrderDate", IsPartitioned = true })
            .Build();

        Assert.Throws<InvalidOperationException>(() => new ScriptGenerator().Generate(snapshot, [Drop("IX_Orders_OrderDate", "Orders")], Context));
    }

    [Fact]
    public void TheParserCatchesBrokenSql()
    {
        Assert.NotEmpty(SqlSyntax.Errors("CREATE INDEX ON;"));
    }

    private static ChangeScripts Generate(params Finding[] approved) => new ScriptGenerator().Generate(Shop, approved, Context);

    private static Finding Create(string name, string[] keys, string[] includes)
    {
        var change = new CreateIndex(Dbo("Orders"), name,
            keys.Select(key => key.EndsWith(" DESC", StringComparison.Ordinal)
                ? new IndexKeyColumn(key[..^5], IsDescending: true)
                : new IndexKeyColumn(key, IsDescending: false)).ToList(),
            includes);
        return new Finding("missing-index", Severity.High, change.Table, name, "Seeks on CustomerId.", [Evidence.From("seeks", 120)], change);
    }

    private static Finding Drop(string name, string table = "Customers")
    {
        var change = new DropIndex(Dbo(table), name);
        return new Finding("duplicate-index", Severity.Medium, change.Table, name, "Duplicate.", [Evidence.From("reads", 0)], change);
    }

    private static int Occurrences(string text, string value) => text.Split(value).Length - 1;
}
