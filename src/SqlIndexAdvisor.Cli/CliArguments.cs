using System.Globalization;

using SqlIndexAdvisor.Core.Rules;

namespace SqlIndexAdvisor.Cli;

internal enum ApprovalMode
{
    Interactive,
    Listed,
    ReportOnly,
}

internal sealed record CliArguments(
    RuleOptions RuleOptions,
    string? AiProvider,
    ApprovalMode Mode,
    IReadOnlyList<string> ApprovedIds,
    string AuditLogPath,
    string ScriptsDirectory,
    bool Online,
    bool ShowHelp)
{
    public const string DefaultAuditLogPath = "audit/advisor-audit.jsonl";
    public const string DefaultScriptsDirectory = "scripts";

    public const string Usage =
        """
        Usage: SqlIndexAdvisor.Cli [options]
          --min-window-hours <n>   hours of usage statistics required (default 168)
          --min-seeks <n>          seeks before a missing index counts (default 10)
          --ai <provider>          None, Anthropic, OpenAI, AzureOpenAI or Ollama (default: Ai:Provider, else None)
          --approve <id>           approve this finding id without prompting; repeat for more ids
          --report-only            print the report only: approve nothing, write no audit record
          --audit-log <path>       audit log file (default audit/advisor-audit.jsonl)
          --scripts-dir <path>     folder for apply/rollback scripts, one subfolder per approval (default scripts)
          --online                 build and drop indexes with ONLINE = ON (Enterprise or Developer edition only)
          --help                   show this help
        """;

    public static CliArguments Parse(string[] arguments)
    {
        var parsed = new CliArguments(
            new RuleOptions(), AiProvider: null, ApprovalMode.Interactive, ApprovedIds: [], DefaultAuditLogPath,
            DefaultScriptsDirectory, Online: false, ShowHelp: false);
        var reportOnly = false;

        for (var i = 0; i < arguments.Length; i++)
        {
            parsed = arguments[i] switch
            {
                "--min-window-hours" => parsed with
                {
                    RuleOptions = parsed.RuleOptions with { MinimumStatisticsWindow = TimeSpan.FromHours(Number(arguments, ++i)) },
                },
                "--min-seeks" => parsed with
                {
                    RuleOptions = parsed.RuleOptions with { MinimumMissingIndexSeeks = (long)Number(arguments, ++i) },
                },
                "--ai" => parsed with { AiProvider = Value(arguments, ++i) },
                "--approve" => parsed with { ApprovedIds = [.. parsed.ApprovedIds, Id(arguments, ++i)] },
                "--audit-log" => parsed with { AuditLogPath = Value(arguments, ++i) },
                "--scripts-dir" => parsed with { ScriptsDirectory = Value(arguments, ++i) },
                "--online" => parsed with { Online = true },
                "--report-only" => parsed,
                "--help" or "-h" or "-?" => parsed with { ShowHelp = true },
                _ => throw Invalid($"Unknown option '{arguments[i]}'."),
            };
            reportOnly |= arguments[i] == "--report-only";
        }

        if (reportOnly && parsed.ApprovedIds.Count > 0)
        {
            throw Invalid("--report-only and --approve cannot be combined.");
        }

        return parsed with
        {
            Mode = reportOnly ? ApprovalMode.ReportOnly
                : parsed.ApprovedIds.Count > 0 ? ApprovalMode.Listed
                : ApprovalMode.Interactive,
        };
    }

    // One id per option: ids are not split on commas because a missing-index id lists its key columns with commas.
    private static string Id(string[] arguments, int position) =>
        Value(arguments, position).Trim() is { Length: > 0 } id
            ? id
            : throw Invalid("Option '--approve' needs a finding id.");

    private static string Value(string[] arguments, int position) =>
        position < arguments.Length
            ? arguments[position]
            : throw Invalid($"Option '{arguments[position - 1]}' needs a value.");

    private static double Number(string[] arguments, int position) =>
        double.TryParse(Value(arguments, position), CultureInfo.InvariantCulture, out var value) && value >= 0
            ? value
            : throw Invalid($"Option '{arguments[position - 1]}' needs a non-negative number.");

    private static CliException Invalid(string message) => new(message, ExitCode.Usage);
}
