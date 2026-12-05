using SqlIndexAdvisor.Core.Measurement;

namespace SqlIndexAdvisor.Tests.Measurement;

public class ReadOnlyWorkloadTests
{
    [Theory]
    [InlineData("SELECT * FROM dbo.Orders WHERE CustomerId = 1008;")]
    [InlineData("WITH recent AS (SELECT * FROM dbo.Orders WHERE OrderDate >= '2024-01-01') SELECT COUNT(*) FROM recent;")]
    [InlineData("DECLARE @customer int = 1008; SELECT * FROM dbo.Orders WHERE CustomerId = @customer;")]
    [InlineData("EXEC sp_executesql N'SELECT 1 WHERE @x = 1', N'@x int', @x = 1;")]
    [InlineData("EXEC sys.sp_executesql N'SELECT 1;'")]
    [InlineData("SELECT 1;\nGO\nSELECT 2;")]
    public void AcceptsReadOnlyStatements(string sql)
    {
        Assert.Empty(ReadOnlyWorkload.Problems(sql));
    }

    [Theory]
    [InlineData("INSERT INTO dbo.Orders (CustomerId) VALUES (1);", "Insert")]
    [InlineData("UPDATE dbo.Orders SET Status = 'x';", "Update")]
    [InlineData("DELETE FROM dbo.Orders;", "Delete")]
    [InlineData("WITH x AS (SELECT * FROM dbo.Orders) DELETE FROM x;", "Delete")]
    [InlineData("SELECT * INTO dbo.Copy FROM dbo.Orders;", "INTO")]
    [InlineData("CREATE INDEX IX_X ON dbo.Orders (Status);", "CreateIndex")]
    [InlineData("DROP INDEX IX_Orders_Status ON dbo.Orders;", "DropIndex")]
    [InlineData("TRUNCATE TABLE dbo.Orders;", "TruncateTable")]
    [InlineData("EXEC dbo.DoSomething;", "Execute")]
    [InlineData("EXEC (N'DROP TABLE dbo.Orders');", "Execute")]
    [InlineData("EXEC sp_executesql N'DELETE FROM dbo.Orders';", "inside sp_executesql")]
    [InlineData("DECLARE @sql nvarchar(max) = N'DROP TABLE dbo.Orders'; EXEC sp_executesql @sql;", "Execute")]
    [InlineData("EXEC otherdb.sys.sp_executesql N'SELECT 1';", "Execute")]
    [InlineData("EXEC dbo.sp_executesql N'SELECT 1';", "Execute")]
    [InlineData("USE master; SELECT 1;", "Use")]
    [InlineData("SELECT 1;\nGO\nDROP TABLE dbo.Orders;", "DropTable")]
    public void RefusesAnythingElse(string sql, string reason)
    {
        Assert.Contains(ReadOnlyWorkload.Problems(sql), problem => problem.Contains(reason, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-- only a comment")]
    public void RefusesAnEmptyWorkload(string sql)
    {
        Assert.Equal(["The workload contains no statements."], ReadOnlyWorkload.Problems(sql));
    }

    [Fact]
    public void ReportsSyntaxErrors()
    {
        Assert.NotEmpty(ReadOnlyWorkload.Problems("SELEC * FROM dbo.Orders;"));
    }

    [Fact]
    public void AcceptsTheDemoWorkload()
    {
        var workload = File.ReadAllText(Path.Combine(RepositoryRoot(), "database", "workload.sql"));

        Assert.Empty(ReadOnlyWorkload.Problems(workload));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "SqlIndexAdvisor.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
