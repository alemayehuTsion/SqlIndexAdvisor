namespace SqlIndexAdvisor.Core.Measurement;

public sealed record TableComparison(string Table, long ReadsBefore, long ReadsAfter)
{
    public long Change => ReadsAfter - ReadsBefore;
}

public sealed record MeasurementComparison(
    WorkloadMeasurement Before,
    WorkloadMeasurement After,
    IReadOnlyList<TableComparison> Tables,
    IReadOnlyList<string> Warnings)
{
    // A comparison only means something for the same workload on the same database returning the same rows; an index
    // change must never change results, so a different row count is called out rather than averaged away.
    public static MeasurementComparison Of(WorkloadMeasurement before, WorkloadMeasurement after)
    {
        var tables = before.Tables.Select(table => table.Table)
            .Union(after.Tables.Select(table => table.Table), StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(table => new TableComparison(table, ReadsOf(before, table), ReadsOf(after, table)))
            .ToList();

        List<string> warnings = [];
        if (before.WorkloadSha256 != after.WorkloadSha256)
        {
            warnings.Add("The workload changed between the measurements, so the numbers are not comparable.");
        }

        if (!string.Equals(before.Database, after.Database, StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add($"The measurements are from different databases: {before.Database} and {after.Database}.");
        }

        if (before.RowsReturned != after.RowsReturned)
        {
            warnings.Add($"The workload returned {before.RowsReturned:N0} rows before and {after.RowsReturned:N0} after; " +
                         "an index change should not change results, so check whether the data changed.");
        }

        return new MeasurementComparison(before, after, tables, warnings);
    }

    private static long ReadsOf(WorkloadMeasurement measurement, string table) =>
        measurement.Tables.FirstOrDefault(candidate => string.Equals(candidate.Table, table, StringComparison.OrdinalIgnoreCase))?.LogicalReads ?? 0;
}
