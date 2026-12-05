using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace SqlIndexAdvisor.Core.Measurement;

// A workload is measured against a real database, so it must not change anything. Instead of looking for dangerous
// statements, only known read-only shapes are allowed: SELECT without INTO, DECLARE, and sp_executesql whose SQL
// text passes the same check. Everything else, including EXEC of a string, is refused.
public static class ReadOnlyWorkload
{
    public static IReadOnlyList<string> Problems(string sql)
    {
        var fragment = new TSql150Parser(initialQuotedIdentifiers: true).Parse(new StringReader(sql), out var errors);
        if (errors.Count > 0)
        {
            return errors.Select(error => $"line {error.Line}: {error.Message}").ToList();
        }

        var statements = ((TSqlScript)fragment).Batches.SelectMany(batch => batch.Statements).ToList();
        return statements.Count == 0
            ? ["The workload contains no statements."]
            : statements.SelectMany(StatementProblems).ToList();
    }

    private static IEnumerable<string> StatementProblems(TSqlStatement statement) =>
        statement switch
        {
            SelectStatement { Into: null } => [],
            SelectStatement => [$"line {statement.StartLine}: SELECT ... INTO creates a table."],
            DeclareVariableStatement => [],
            ExecuteStatement execute when DynamicSql(execute) is { } inner =>
                Problems(inner).Select(problem => $"line {statement.StartLine}, inside sp_executesql: {problem}"),
            _ => [$"line {statement.StartLine}: {statement.GetType().Name.Replace("Statement", "")} is not allowed; " +
                  "use SELECT, DECLARE or sp_executesql of a SELECT."],
        };

    // The SQL text of EXEC [sys.]sp_executesql N'...', or null for any other EXEC.
    private static string? DynamicSql(ExecuteStatement execute)
    {
        if (execute.ExecuteSpecification.ExecutableEntity is not ExecutableProcedureReference procedure
            || procedure.ProcedureReference?.ProcedureReference?.Name is not { } name
            || !Is(name.BaseIdentifier, "sp_executesql")
            || (name.SchemaIdentifier is not null && !Is(name.SchemaIdentifier, "sys"))
            || name.DatabaseIdentifier is not null)
        {
            return null;
        }

        return procedure.Parameters.FirstOrDefault()?.ParameterValue is StringLiteral literal ? literal.Value : null;
    }

    private static bool Is(Identifier identifier, string name) =>
        string.Equals(identifier.Value, name, StringComparison.OrdinalIgnoreCase);
}
