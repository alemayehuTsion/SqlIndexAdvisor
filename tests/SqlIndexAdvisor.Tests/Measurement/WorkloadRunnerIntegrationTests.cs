using Microsoft.Data.SqlClient;

using SqlIndexAdvisor.Core.Measurement;

using SqlIndexAdvisor.Tests.Collection;

namespace SqlIndexAdvisor.Tests.Measurement;

[Trait("Category", "Integration")]
public class WorkloadRunnerIntegrationTests(ShopDatabaseFixture database) : IClassFixture<ShopDatabaseFixture>
{
    private const string SlowQuery =
        """
        EXEC sys.sp_executesql
            N'SELECT o.OrderId FROM dbo.Orders o WHERE o.CustomerId = @CustomerId AND o.OrderDate >= @From AND o.OrderDate < @To;',
            N'@CustomerId int, @From datetime2(0), @To datetime2(0)',
            @CustomerId = 1008, @From = '2024-01-01', @To = '2025-01-01';
        """;

    [Fact]
    public async Task MeasuresLogicalReadsPerTableAndRepeatsExactly()
    {
        var first = await Measure(SlowQuery);
        var second = await Measure(SlowQuery);

        var orders = Assert.Single(first.Tables, table => table.Table == "Orders");
        Assert.True(orders.LogicalReads > 0);
        Assert.True(first.RowsReturned > 0);
        Assert.Equal("SqlIndexAdvisorShop", first.Database);
        Assert.Equal(first.Tables, second.Tables);
        Assert.Equal(first.RowsReturned, second.RowsReturned);
    }

    [Fact]
    public async Task RefusesAWorkloadThatIsNotReadOnlyBeforeConnecting()
    {
        await using var connection = new SqlConnection(database.RequireConnectionString());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new WorkloadRunner(connection).MeasureAsync("x", "DELETE FROM dbo.Orders WHERE 1 = 0;", TestContext.Current.CancellationToken));
        Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
    }

    private async Task<WorkloadMeasurement> Measure(string workload)
    {
        await using var connection = new SqlConnection(database.RequireConnectionString());
        return await new WorkloadRunner(connection).MeasureAsync("test", workload, TestContext.Current.CancellationToken);
    }
}
