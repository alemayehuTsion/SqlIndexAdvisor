namespace SqlIndexAdvisor.Core.Measurement;

// Logical reads are what an index change affects and repeat exactly between runs; elapsed time depends on caching
// and load, so it is kept for context only.
public sealed record WorkloadMeasurement(
    string Label,
    DateTimeOffset MeasuredAt,
    string Database,
    string WorkloadSha256,
    long RowsReturned,
    double ElapsedMilliseconds,
    IReadOnlyList<TableReads> Tables)
{
    public long TotalLogicalReads => Tables.Sum(table => table.LogicalReads);
}

public sealed record TableReads(string Table, long Scans, long LogicalReads);
