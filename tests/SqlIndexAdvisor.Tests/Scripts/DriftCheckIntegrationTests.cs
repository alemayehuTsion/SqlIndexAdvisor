using Microsoft.Data.SqlClient;
using Microsoft.SqlServer.TransactSql.ScriptDom;

using SqlIndexAdvisor.Core.Audit;
using SqlIndexAdvisor.Core.Rules;
using SqlIndexAdvisor.Core.Scripts;
using SqlIndexAdvisor.Core.Validation;

using SqlIndexAdvisor.Tests.Collection;

namespace SqlIndexAdvisor.Tests.Scripts;

// Runs only the drift-check section of generated scripts against the Shop database: checks are read-only, and the
// section is proven free of DDL with the T-SQL parser before it is sent. The changes themselves are never run.
[Trait("Category", "Integration")]
public class DriftCheckIntegrationTests(ShopDatabaseFixture database) : IClassFixture<ShopDatabaseFixture>
{
    private static readonly AuditContext Context =
        new(DateTimeOffset.UtcNow, "SHOP\\reviewer", "TEST-PC", "test", "None", AiModel: null);

    [Fact]
    public async Task DriftChecksPassAgainstTheDatabaseTheyWereGeneratedFrom()
    {
        var scripts = DemoScripts();

        await RunChecks(DriftChecks(scripts.Apply));
        await RunChecks(DriftChecks(scripts.Rollback));
    }

    [Fact]
    public async Task DriftChecksStopWhenAnIndexNoLongerMatches()
    {
        var checks = DriftChecks(DemoScripts().Apply);
        var tampered = checks.Replace("<> N'Email'", "<> N'Email DESC'", StringComparison.Ordinal);
        Assert.NotEqual(checks, tampered);

        var error = await Assert.ThrowsAsync<SqlException>(() => RunChecks(tampered));

        Assert.Equal(50002, error.Number);
        Assert.Contains("nothing was changed", error.Message);
    }

    private ChangeScripts DemoScripts()
    {
        var snapshot = database.RequireSnapshot();
        var findings = RulesEngine.Default.Evaluate(
            snapshot, new RuleOptions { MinimumStatisticsWindow = TimeSpan.Zero, MinimumMissingIndexSeeks = 1 });
        var accepted = new ProposalValidator().Validate(snapshot, findings)
            .Where(validation => validation.IsAccepted)
            .Select(validation => validation.Finding)
            .ToList();

        if (accepted.Count == 0)
        {
            Assert.Skip("No proposals: usage counters were reset. Rebuild with database/run-all.ps1 -Recreate.");
        }

        return new ScriptGenerator().Generate(snapshot, accepted, Context);
    }

    private static string DriftChecks(string script)
    {
        var checks = script[..script.IndexOf("-- Changes\n", StringComparison.Ordinal)];
        EnsureOnlyChecks(checks);
        return checks;
    }

    private static void EnsureOnlyChecks(string sql)
    {
        var fragment = new TSql150Parser(initialQuotedIdentifiers: true).Parse(new StringReader(sql), out var errors);
        Assert.Empty(errors);

        var statements = ((TSqlScript)fragment).Batches.SelectMany(batch => batch.Statements);
        Assert.All(statements, statement => Assert.True(
            statement is PredicateSetStatement or UseStatement or IfStatement { ThenStatement: ThrowStatement, ElseStatement: null },
            $"Not a check: {statement.GetType().Name}"));
    }

    private async Task RunChecks(string checks)
    {
        await using var connection = new SqlConnection(database.RequireConnectionString());
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new SqlCommand(checks, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }
}
