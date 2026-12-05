namespace SqlIndexAdvisor.Core.Collection;

// How an index is stored, beyond its columns: what a rollback script needs to recreate a dropped index exactly
// rather than with server defaults. FillFactor 0 means the server default, as in sys.indexes.
public sealed record IndexStorage(
    string DataSpace,
    bool IsPartitioned,
    byte FillFactor,
    bool IsPadded,
    string DataCompression,
    bool IgnoreDupKey,
    bool AllowRowLocks,
    bool AllowPageLocks,
    bool OptimizeForSequentialKey,
    bool StatisticsNoRecompute)
{
    public static IndexStorage Default { get; } = new(
        DataSpace: "PRIMARY",
        IsPartitioned: false,
        FillFactor: 0,
        IsPadded: false,
        DataCompression: "NONE",
        IgnoreDupKey: false,
        AllowRowLocks: true,
        AllowPageLocks: true,
        OptimizeForSequentialKey: false,
        StatisticsNoRecompute: false);
}
