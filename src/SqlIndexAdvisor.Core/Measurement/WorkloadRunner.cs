using System.Data;
using System.Diagnostics;

using Microsoft.Data.SqlClient;

namespace SqlIndexAdvisor.Core.Measurement;

// Runs a read-only workload with STATISTICS IO on and reports logical reads per table. Two independent safeguards:
// the workload must pass ReadOnlyWorkload, and it runs inside a transaction that is always rolled back.
public sealed class WorkloadRunner(SqlConnection connection)
{
    public async Task<WorkloadMeasurement> MeasureAsync(string label, string workload, CancellationToken cancellationToken = default)
    {
        var problems = ReadOnlyWorkload.Problems(workload);
        if (problems.Count > 0)
        {
            throw new ArgumentException($"The workload is not read-only: {string.Join("; ", problems)}", nameof(workload));
        }

        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        var messages = new List<string>();
        void Collect(object sender, SqlInfoMessageEventArgs info) => messages.AddRange(info.Errors.Cast<SqlError>().Select(error => error.Message));

        connection.InfoMessage += Collect;
        try
        {
            var measuredAt = DateTimeOffset.UtcNow;
            await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
            await ExecuteAsync("SET STATISTICS IO ON;", transaction, cancellationToken);

            var stopwatch = Stopwatch.StartNew();
            var rows = await ReadAllRowsAsync(workload, transaction, cancellationToken);
            stopwatch.Stop();

            await ExecuteAsync("SET STATISTICS IO OFF;", transaction, cancellationToken);
            await transaction.RollbackAsync(cancellationToken);

            return new WorkloadMeasurement(
                label, measuredAt, connection.Database, Sha256Text.Of(workload), rows, stopwatch.Elapsed.TotalMilliseconds,
                StatisticsIoMessages.Parse(messages));
        }
        finally
        {
            connection.InfoMessage -= Collect;
        }
    }

    // Every row is read so the server finishes each query; reads are only reported for work actually done.
    private async Task<long> ReadAllRowsAsync(string workload, SqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(workload, connection, transaction) { CommandTimeout = 0 };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        long rows = 0;
        do
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                rows++;
            }
        }
        while (await reader.NextResultAsync(cancellationToken));

        return rows;
    }

    private async Task ExecuteAsync(string sql, SqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
