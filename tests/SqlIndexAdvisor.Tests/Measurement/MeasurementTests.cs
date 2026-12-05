using SqlIndexAdvisor.Core.Measurement;

namespace SqlIndexAdvisor.Tests.Measurement;

public class MeasurementTests
{
    [Fact]
    public void ParsesAndSumsStatisticsIoMessagesPerTable()
    {
        var tables = StatisticsIoMessages.Parse(
        [
            "Table 'Orders'. Scan count 1, logical reads 2643, physical reads 0, page server reads 0, read-ahead reads 0, lob logical reads 0.",
            "Table 'Worktable'. Scan count 0, logical reads 0, physical reads 0.",
            "SQL Server parse and compile time: CPU time = 0 ms, elapsed time = 1 ms.",
            "Table 'Orders'. Scan count 2, logical reads 7, physical reads 3.",
            "Table 'OrderItems'. Scan count 7, logical reads 21, physical reads 0.",
        ]);

        Assert.Equal(
            [new TableReads("OrderItems", 7, 21), new TableReads("Orders", 3, 2650), new TableReads("Worktable", 0, 0)],
            tables);
    }

    [Fact]
    public void ComparesEveryTableFromEitherSide()
    {
        var comparison = MeasurementComparison.Of(
            Measurement("before", [new TableReads("Orders", 1, 2643), new TableReads("Products", 7, 14)]),
            Measurement("after", [new TableReads("Orders", 1, 4), new TableReads("OrderItems", 7, 21)]));

        Assert.Equal(
            [new TableComparison("OrderItems", 0, 21), new TableComparison("Orders", 2643, 4), new TableComparison("Products", 14, 0)],
            comparison.Tables);
        Assert.Equal(-2639, comparison.Tables[1].Change);
        Assert.Empty(comparison.Warnings);
    }

    [Fact]
    public void WarnsWhenTheMeasurementsAreNotComparable()
    {
        var before = Measurement("before", []);
        var after = before with { Label = "after", WorkloadSha256 = "other", Database = "OtherDb", RowsReturned = 8 };

        var warnings = MeasurementComparison.Of(before, after).Warnings;

        Assert.Equal(3, warnings.Count);
        Assert.Contains(warnings, warning => warning.Contains("workload changed"));
        Assert.Contains(warnings, warning => warning.Contains("OtherDb"));
        Assert.Contains(warnings, warning => warning.Contains("7 rows before and 8 after"));
    }

    private static WorkloadMeasurement Measurement(string label, IReadOnlyList<TableReads> tables) =>
        new(label, new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero), "SqlIndexAdvisorShop", "abc", 7, 12.5, tables);
}
