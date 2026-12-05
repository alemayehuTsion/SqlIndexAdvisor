using Microsoft.Data.SqlClient;

using SqlIndexAdvisor.Core.Measurement;

namespace SqlIndexAdvisor.Cli;

// --measure: runs the read-only workload, saves logical reads under a label and optionally compares with another.
internal static class MeasureRun
{
    public static async Task<ExitCode> ExecuteAsync(CliArguments arguments, string connectionString, TextWriter output)
    {
        var label = arguments.MeasureLabel!;
        var workload = ReadWorkload(arguments.WorkloadPath);
        var store = new MeasurementStore(arguments.MeasurementsDirectory);
        var baseline = arguments.CompareLabel is null ? null : store.Load(arguments.CompareLabel);

        await using var connection = new SqlConnection(connectionString);
        var measurement = await new WorkloadRunner(connection).MeasureAsync(label, workload);

        var replaced = store.Exists(label);
        store.Save(measurement);

        PrintMeasurement(measurement, output);
        output.WriteLine($"{(replaced ? "Replaced" : "Saved")} {store.PathOf(label)}");

        if (baseline is not null)
        {
            PrintComparison(MeasurementComparison.Of(baseline, measurement), output);
        }

        return ExitCode.Success;
    }

    private static string ReadWorkload(string path)
    {
        if (!File.Exists(path))
        {
            throw new CliException($"Workload file {Path.GetFullPath(path)} does not exist. Pass one with --workload <path>.", ExitCode.Measurement);
        }

        var workload = File.ReadAllText(path);
        var problems = ReadOnlyWorkload.Problems(workload);
        return problems.Count == 0
            ? workload
            : throw new CliException(
                $"Workload {Path.GetFullPath(path)} was refused, nothing was run:{Environment.NewLine}  {string.Join($"{Environment.NewLine}  ", problems)}",
                ExitCode.Measurement);
    }

    private static void PrintMeasurement(WorkloadMeasurement measurement, TextWriter output)
    {
        output.WriteLine(
            $"Measured '{measurement.Label}' on {measurement.Database}: {measurement.RowsReturned:N0} rows, " +
            $"{measurement.TotalLogicalReads:N0} logical reads, {measurement.ElapsedMilliseconds:N0} ms (elapsed time varies between runs)");
        foreach (var table in measurement.Tables)
        {
            output.WriteLine($"  {table.Table,-24} {table.LogicalReads,10:N0} logical reads, {table.Scans:N0} scans");
        }
    }

    private static void PrintComparison(MeasurementComparison comparison, TextWriter output)
    {
        output.WriteLine();
        output.WriteLine($"Compared with '{comparison.Before.Label}' ({comparison.Before.MeasuredAt:yyyy-MM-dd HH:mm} UTC), logical reads:");
        output.WriteLine($"  {"Table",-24} {"Before",10} {"After",10} {"Change",10}");
        foreach (var table in comparison.Tables)
        {
            output.WriteLine($"  {table.Table,-24} {table.ReadsBefore,10:N0} {table.ReadsAfter,10:N0} {Change(table.ReadsBefore, table.ReadsAfter),10}");
        }

        output.WriteLine(
            $"  {"Total",-24} {comparison.Before.TotalLogicalReads,10:N0} {comparison.After.TotalLogicalReads,10:N0} " +
            $"{Change(comparison.Before.TotalLogicalReads, comparison.After.TotalLogicalReads),10}");

        foreach (var warning in comparison.Warnings)
        {
            output.WriteLine($"WARNING: {warning}");
        }
    }

    private static string Change(long before, long after) =>
        before == 0 ? (after == 0 ? "0" : "new") : $"{(after - before) / (double)before:+0.0%;-0.0%;0%}";
}
