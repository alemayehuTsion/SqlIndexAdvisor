using System.Globalization;
using System.Text;

using SqlIndexAdvisor.Core.Audit;
using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Rules;

namespace SqlIndexAdvisor.Core.Scripts;

// Writes the apply and rollback scripts for approved changes. It never runs them: a person reviews and runs them.
//
// Each script is a single batch with XACT_ABORT on, and every drift check runs before any change, so a failed check
// stops the script before it touches anything. The checks only reject an index that exists with a different
// definition; a missing index passes, so after a partial failure the same script can simply be run again.
public sealed class ScriptGenerator(ScriptOptions? options = null)
{
    private static readonly HashSet<string> KnownCompressions = new(["NONE", "ROW", "PAGE"], StringComparer.OrdinalIgnoreCase);

    private readonly ScriptOptions _options = options ?? new();

    private sealed record PlannedChange(Finding Finding, IndexInfo Index, bool IsCreate);

    public ChangeScripts Generate(DatabaseSnapshot snapshot, IReadOnlyList<Finding> approved, AuditContext context)
    {
        // Creates run before drops, so a wider index exists before the narrower one it replaces is dropped.
        var plan = approved
            .Where(finding => finding.ProposedChange is not null)
            .OrderBy(finding => finding.ProposedChange is CreateIndex ? 0 : 1)
            .Select(finding => Plan(snapshot, finding))
            .ToList();

        if (plan.Count == 0)
        {
            throw new ArgumentException("Nothing was approved, so there is nothing to script.", nameof(approved));
        }

        var apply = Script("apply.sql", "Applies the approved index changes.", "Changes:", snapshot, context, plan,
            plan.Select(change => change.IsCreate ? CreateStatement(change.Index, withOriginalStorage: false) : DropStatement(change.Index)));
        var rollback = Script("rollback.sql", "Undoes apply.sql: drops what it created and recreates what it dropped, with the original options.",
            "Undoes these changes made by apply.sql:", snapshot, context, plan,
            Enumerable.Reverse(plan).Select(change => change.IsCreate ? DropStatement(change.Index) : CreateStatement(change.Index, withOriginalStorage: true)));

        SqlSyntax.ThrowIfInvalid(apply, "apply.sql");
        SqlSyntax.ThrowIfInvalid(rollback, "rollback.sql");
        return new ChangeScripts(apply, rollback);
    }

    private static PlannedChange Plan(DatabaseSnapshot snapshot, Finding finding) =>
        finding.ProposedChange switch
        {
            CreateIndex create => new PlannedChange(finding, NewIndex(create), IsCreate: true),
            DropIndex drop => new PlannedChange(finding, ExistingIndex(snapshot, drop), IsCreate: false),
            _ => throw new ArgumentOutOfRangeException(nameof(finding), finding.ProposedChange, "Unknown index change."),
        };

    private static IndexInfo NewIndex(CreateIndex create) =>
        new(create.Table, create.IndexName, IsClustered: false, IsUnique: false, IsPrimaryKey: false,
            create.KeyColumns, create.IncludedColumns, new IndexUsage(0, 0, 0, 0, 0), IsDisabled: false, FilterDefinition: null,
            IndexStorage.Default);

    // The validator rejects these cases before approval; reaching them here means a caller skipped validation.
    private static IndexInfo ExistingIndex(DatabaseSnapshot snapshot, DropIndex drop)
    {
        var index = snapshot.Indexes.SingleOrDefault(index =>
                index.Table == drop.Table && string.Equals(index.Name, drop.IndexName, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"{drop.Table}.{drop.IndexName} is not in the snapshot, so it cannot be scripted.");

        if (index.IsClustered || index.Storage.IsPartitioned)
        {
            throw new InvalidOperationException($"{index.Table}.{index.Name} is clustered or partitioned; its rollback cannot be scripted.");
        }

        return index;
    }

    private static string Script(
        string name, string purpose, string changesHeading, DatabaseSnapshot snapshot, AuditContext context,
        IReadOnlyList<PlannedChange> plan, IEnumerable<string> statements)
    {
        var script = new StringBuilder();
        script.AppendLine($"-- SQL Index Advisor: {name}");
        script.AppendLine($"-- {purpose}");
        script.AppendLine($"-- Database:    {OneLine(snapshot.DatabaseName)}");
        script.AppendLine($"-- Snapshot:    {Timestamp(snapshot.CollectedAt)}");
        script.AppendLine($"-- Approved by: {OneLine(context.ApprovedBy)} on {OneLine(context.Machine)} at {Timestamp(context.RecordedAt)}");
        script.AppendLine("--");
        script.AppendLine("-- Generated for review. SQL Index Advisor never runs this script: read it, then run it yourself,");
        script.AppendLine($"-- for example: sqlcmd -b -S <server> -E -i {name}");
        script.AppendLine("-- It is one batch: every check runs before any change, and it is safe to run again after a failure.");
        script.AppendLine("--");
        script.AppendLine($"-- {changesHeading}");
        foreach (var change in plan)
        {
            script.AppendLine($"--   {(change.IsCreate ? "create" : "drop")} {OneLine(change.Index.Name)}: {OneLine(change.Finding.Id)}");
            script.AppendLine($"--     {OneLine(change.Finding.Summary)}");
            if (change.Finding.Evidence.Count > 0)
            {
                script.AppendLine($"--     Evidence: {OneLine(string.Join(", ", change.Finding.Evidence.Select(evidence => $"{evidence.Name}={evidence.Value}")))}");
            }
        }

        script.AppendLine();
        script.AppendLine("SET XACT_ABORT ON;");
        script.AppendLine("SET NOCOUNT ON;");
        script.AppendLine($"USE {SqlIdentifier.Quote(snapshot.DatabaseName)};");
        script.AppendLine();
        script.AppendLine("-- Drift checks: stop before any change if the database no longer matches the snapshot.");
        foreach (var table in plan.Select(change => change.Index.Table).Distinct())
        {
            script.AppendLine($"IF OBJECT_ID({Literal(table.ToString())}, N'U') IS NULL");
            script.AppendLine($"    THROW 50001, {Literal($"Table {table} no longer exists; nothing was changed. Run the advisor again.")}, 1;");
        }

        foreach (var change in plan)
        {
            script.AppendLine(DriftCheck(change.Index, snapshot.CollectedAt));
        }

        script.AppendLine();
        script.AppendLine("-- Changes");
        foreach (var statement in statements)
        {
            script.AppendLine(statement);
        }

        // Raw string literals carry the source file's line endings; one style keeps the script's hash stable.
        return script.ToString().ReplaceLineEndings("\n");
    }

    private static string DriftCheck(IndexInfo index, DateTimeOffset snapshotTime) =>
        $"""
        IF EXISTS (SELECT 1 FROM sys.indexes AS i
                   WHERE i.object_id = OBJECT_ID({Literal(index.Table.ToString())}) AND i.name = {Literal(index.Name)}
                     AND (ISNULL(i.filter_definition, N'') <> {Literal(index.FilterDefinition ?? "")}
                          OR ISNULL((SELECT STRING_AGG(IIF(ic.is_included_column = 1, N'INCLUDE ' + c.name,
                                                           c.name + IIF(ic.is_descending_key = 1, N' DESC', N'')), N', ')
                                            WITHIN GROUP (ORDER BY ic.is_included_column, ic.key_ordinal, c.name COLLATE Latin1_General_BIN2)
                                     FROM sys.index_columns AS ic
                                     JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                                     WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id), N'') <> {Literal(ColumnSignature(index))}))
            THROW 50002, {Literal($"{index.Table}.{SqlIdentifier.Quote(index.Name)} differs from the snapshot of {Timestamp(snapshotTime)}; nothing was changed. Run the advisor again.")}, 1;
        """;

    // Must produce exactly what the STRING_AGG in DriftCheck builds from sys.index_columns.
    private static string ColumnSignature(IndexInfo index) =>
        string.Join(", ",
            index.KeyColumns.Select(key => key.IsDescending ? $"{key.Name} DESC" : key.Name)
                .Concat(index.IncludedColumns.Order(StringComparer.Ordinal).Select(column => $"INCLUDE {column}")));

    private string CreateStatement(IndexInfo index, bool withOriginalStorage)
    {
        var keys = string.Join(", ", index.KeyColumns.Select(key => $"{SqlIdentifier.Quote(key.Name)} {(key.IsDescending ? "DESC" : "ASC")}"));
        var statement = new StringBuilder();
        statement.AppendLine($"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID({Literal(index.Table.ToString())}) AND name = {Literal(index.Name)})");
        statement.Append($"    CREATE {(index.IsUnique ? "UNIQUE " : "")}NONCLUSTERED INDEX {SqlIdentifier.Quote(index.Name)} ON {index.Table} ({keys})");

        if (index.IncludedColumns.Count > 0)
        {
            statement.Append($"{Environment.NewLine}        INCLUDE ({string.Join(", ", index.IncludedColumns.Select(SqlIdentifier.Quote))})");
        }

        if (index.FilterDefinition is not null)
        {
            statement.Append($"{Environment.NewLine}        WHERE {index.FilterDefinition}");
        }

        List<string> settings = withOriginalStorage ? StorageSettings(index) : [];
        if (_options.Online)
        {
            settings = [.. settings, "ONLINE = ON"];
        }

        if (settings.Count > 0)
        {
            statement.Append($"{Environment.NewLine}        WITH ({string.Join(", ", settings)})");
        }

        if (withOriginalStorage)
        {
            statement.Append($"{Environment.NewLine}        ON {SqlIdentifier.Quote(index.Storage.DataSpace)}");
        }

        return statement.Append(';').ToString();
    }

    private static List<string> StorageSettings(IndexInfo index)
    {
        var storage = index.Storage;
        if (!KnownCompressions.Contains(storage.DataCompression))
        {
            throw new InvalidOperationException($"{index.Table}.{index.Name} uses {storage.DataCompression} compression, which cannot be scripted.");
        }

        List<string> settings = [$"PAD_INDEX = {OnOff(storage.IsPadded)}"];
        if (storage.FillFactor > 0)
        {
            settings.Add($"FILLFACTOR = {storage.FillFactor.ToString(CultureInfo.InvariantCulture)}");
        }

        if (index.IsUnique)
        {
            settings.Add($"IGNORE_DUP_KEY = {OnOff(storage.IgnoreDupKey)}");
        }

        settings.Add($"STATISTICS_NORECOMPUTE = {OnOff(storage.StatisticsNoRecompute)}");
        settings.Add($"ALLOW_ROW_LOCKS = {OnOff(storage.AllowRowLocks)}");
        settings.Add($"ALLOW_PAGE_LOCKS = {OnOff(storage.AllowPageLocks)}");
        settings.Add($"OPTIMIZE_FOR_SEQUENTIAL_KEY = {OnOff(storage.OptimizeForSequentialKey)}");
        settings.Add($"DATA_COMPRESSION = {storage.DataCompression.ToUpperInvariant()}");
        return settings;
    }

    private static string DropStatement(IndexInfo index) =>
        $"""
        IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID({Literal(index.Table.ToString())}) AND name = {Literal(index.Name)})
            DROP INDEX {SqlIdentifier.Quote(index.Name)} ON {index.Table};
        """;

    private static string OnOff(bool value) => value ? "ON" : "OFF";

    private static string Literal(string value) => $"N'{value.Replace("'", "''")}'";

    // Text from the database or the rules goes into -- comments, where a line break would end the comment early.
    private static string OneLine(string text) => text.ReplaceLineEndings(" ");

    private static string Timestamp(DateTimeOffset time) => time.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
}
