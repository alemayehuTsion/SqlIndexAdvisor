using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SqlIndexAdvisor.Core.Scripts;

// Microsoft's own T-SQL parser, at the SQL Server 2019 level this project supports. It checks syntax only: whether
// tables and columns exist is the drift checks' job when the script runs.
public static class SqlSyntax
{
    public static IReadOnlyList<string> Errors(string script)
    {
        var parser = new TSql150Parser(initialQuotedIdentifiers: true);
        parser.Parse(new StringReader(script), out var errors);
        return errors.Select(error => $"line {error.Line}, column {error.Column}: {error.Message}").ToList();
    }

    public static void ThrowIfInvalid(string script, string scriptName)
    {
        var errors = Errors(script);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"Generated {scriptName} does not parse: {string.Join("; ", errors)}");
        }
    }
}
