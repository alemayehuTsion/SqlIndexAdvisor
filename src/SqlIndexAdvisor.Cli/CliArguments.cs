using System.Globalization;
using System.Text.RegularExpressions;

using SqlIndexAdvisor.Core.Rules;

namespace SqlIndexAdvisor.Cli;

internal enum RunMode
{
    Interactive,
    Listed,
    ReportOnly,
    Measure,
}

internal sealed partial record CliArguments(
    RuleOptions RuleOptions,
    string? AiProvider,
    RunMode Mode,
    IReadOnlyList<string> ApprovedIds,
    string AuditLogPath,
    string ScriptsDirectory,
    bool Online,
    string? MeasureLabel,
    string? CompareLabel,
    string WorkloadPath,
    string MeasurementsDirectory,
    bool ShowHelp)
{
    public const string DefaultAuditLogPath = "audit/advisor-audit.jsonl";
    public const string DefaultScriptsDirectory = "scripts";
    public const string DefaultWorkloadPath = "database/workload.sql";
    public const string DefaultMeasurementsDirectory = "measurements";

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

        Measuring (runs a read-only workload instead of advising):
          --measure <label>        measure logical reads and save them as <label>, e.g. before or after
          --compare <label>        also compare with the saved measurement <label>
          --workload <path>        SELECT-only workload file (default database/workload.sql)
          --measurements-dir <p>   folder for saved measurements (default measurements)

          --help                   show this help
        """;

    public static CliArguments Parse(string[] arguments)
    {
        var parsed = new CliArguments(
            new RuleOptions(), AiProvider: null, RunMode.Interactive, ApprovedIds: [], DefaultAuditLogPath,
            DefaultScriptsDirectory, Online: false, MeasureLabel: null, CompareLabel: null, DefaultWorkloadPath,
            DefaultMeasurementsDirectory, ShowHelp: false);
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
                "--measure" => parsed with { MeasureLabel = Label(arguments, ++i) },
                "--compare" => parsed with { CompareLabel = Label(arguments, ++i) },
                "--workload" => parsed with { WorkloadPath = Value(arguments, ++i) },
                "--measurements-dir" => parsed with { MeasurementsDirectory = Value(arguments, ++i) },
                "--help" or "-h" or "-?" => parsed with { ShowHelp = true },
                _ => throw Invalid($"Unknown option '{arguments[i]}'."),
            };
            reportOnly |= arguments[i] == "--report-only";
        }

        return parsed with { Mode = ModeOf(parsed, reportOnly) };
    }

    private static RunMode ModeOf(CliArguments parsed, bool reportOnly)
    {
        var measuring = parsed.MeasureLabel is not null;
        var approving = parsed.ApprovedIds.Count > 0;

        if (parsed.CompareLabel is not null && !measuring)
        {
            throw Invalid("--compare needs --measure: it compares the new measurement with a saved one.");
        }

        if (new[] { measuring, approving, reportOnly }.Count(chosen => chosen) > 1)
        {
            throw Invalid("Choose one of --measure, --approve and --report-only.");
        }

        return measuring ? RunMode.Measure
            : reportOnly ? RunMode.ReportOnly
            : approving ? RunMode.Listed
            : RunMode.Interactive;
    }

    // One id per option: ids are not split on commas because a missing-index id lists its key columns with commas.
    private static string Id(string[] arguments, int position) =>
        Value(arguments, position).Trim() is { Length: > 0 } id
            ? id
            : throw Invalid("Option '--approve' needs a finding id.");

    // Labels become file names, so they are kept to characters that are safe everywhere.
    private static string Label(string[] arguments, int position) =>
        Value(arguments, position) is var label && SafeLabel().IsMatch(label)
            ? label
            : throw Invalid($"Option '{arguments[position - 1]}' needs a label of letters, digits, '-' or '_' (at most 64).");

    private static string Value(string[] arguments, int position) =>
        position < arguments.Length
            ? arguments[position]
            : throw Invalid($"Option '{arguments[position - 1]}' needs a value.");

    private static double Number(string[] arguments, int position) =>
        double.TryParse(Value(arguments, position), CultureInfo.InvariantCulture, out var value) && value >= 0
            ? value
            : throw Invalid($"Option '{arguments[position - 1]}' needs a non-negative number.");

    private static CliException Invalid(string message) => new(message, ExitCode.Usage);

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex SafeLabel();
}
