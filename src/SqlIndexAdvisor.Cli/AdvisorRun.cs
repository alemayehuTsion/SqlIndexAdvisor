using Dapper;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

using SqlIndexAdvisor.Core.Advice;
using SqlIndexAdvisor.Core.Approval;
using SqlIndexAdvisor.Core.Audit;
using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Rules;
using SqlIndexAdvisor.Core.Scripts;
using SqlIndexAdvisor.Core.Validation;

namespace SqlIndexAdvisor.Cli;

// Pipeline: collect -> rules -> validator -> AI -> human -> re-validate the approved subset -> audit log.
internal static class AdvisorRun
{
    public static async Task<ExitCode> ExecuteAsync(string[] args, TextReader input, TextWriter output)
    {
        var arguments = CliArguments.Parse(args);
        if (arguments.ShowHelp)
        {
            output.WriteLine(CliArguments.Usage);
            return ExitCode.Success;
        }

        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<Program>()
            .AddEnvironmentVariables(prefix: "SQLINDEXADVISOR_")
            .Build();

        var connectionString = configuration.GetConnectionString("Shop")
            ?? throw new CliException(
                "Connection string 'Shop' is not configured. Set it with " +
                "'dotnet user-secrets set ConnectionStrings:Shop <value>' or the environment variable " +
                "SQLINDEXADVISOR_ConnectionStrings__Shop.",
                ExitCode.Configuration);

        if (arguments.Mode == RunMode.Measure)
        {
            return await MeasureRun.ExecuteAsync(arguments, connectionString, output);
        }

        var aiProvider = arguments.AiProvider ?? configuration["Ai:Provider"] ?? "None";
        using var chatClient = ChatClientFactory.Create(aiProvider, configuration);
        var aiModel = chatClient is null ? null : ChatClientFactory.ModelFor(aiProvider, configuration);

        await using var connection = new SqlConnection(connectionString);
        var server = await connection.QuerySingleAsync<(string Version, string Edition)>(
            """
            SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)),
                   CAST(SERVERPROPERTY('Edition') AS nvarchar(128));
            """);
        var snapshot = await new DatabaseCollector(connection).CollectSnapshotAsync();

        var report = new ReportPrinter(output);
        report.PrintSnapshot(snapshot, server.Version, server.Edition, arguments.RuleOptions);

        var findings = RulesEngine.Default.Evaluate(snapshot, arguments.RuleOptions);
        var validator = new ProposalValidator();
        var validations = validator.Validate(snapshot, findings);
        var advice = chatClient is null
            ? DeterministicAdvice.For(findings, validations, [new AdviceIssue("ai-disabled", "AI provider is None.")])
            : await new AiAdvisor(chatClient).AdviseAsync(findings, validations);

        report.PrintFindings(findings, validations, advice, $"{advice.ModelId ?? aiModel} ({aiProvider})");

        if (arguments.Mode == RunMode.ReportOnly)
        {
            output.WriteLine();
            output.WriteLine("Report only: nothing approved, no audit record written.");
            return ExitCode.Success;
        }

        if (validations.Count == 0)
        {
            output.WriteLine();
            output.WriteLine("No proposed changes to approve; no audit record written.");
            return ExitCode.Success;
        }

        var proposals = InRankOrder(validations, advice);
        var workflow = new ApprovalWorkflow(new ApprovalReview(validator), new ApprovalPrompt(input, output), report);
        var check = arguments.Mode == RunMode.Listed
            ? workflow.Listed(snapshot, proposals, arguments.ApprovedIds)
            : workflow.Interactive(snapshot, proposals);

        var context = new AuditContext(
            DateTimeOffset.UtcNow,
            $"{Environment.UserDomainName}\\{Environment.UserName}",
            Environment.MachineName,
            server.Version,
            aiProvider,
            aiModel);
        var scripts = WriteScripts(arguments, snapshot, check, context);
        try
        {
            RecordAudit(arguments.AuditLogPath, AuditRecord.Create(context, snapshot, arguments.RuleOptions, advice, check, scripts), output);
        }
        catch (CliException exception) when (scripts is not null)
        {
            throw WithoutUnrecordedScripts(exception, scripts);
        }

        PrintScripts(scripts, output);
        return ExitCode.Success;
    }

    private static WrittenScripts? WriteScripts(CliArguments arguments, DatabaseSnapshot snapshot, ApprovalCheck check, AuditContext context)
    {
        if (check.Approved.Count == 0)
        {
            return null;
        }

        var scripts = new ScriptGenerator(new ScriptOptions { Online = arguments.Online })
            .Generate(snapshot, check.Approved.Select(proposal => proposal.Original.Finding).ToList(), context);
        try
        {
            return ScriptFolder.Write(arguments.ScriptsDirectory, context.RecordedAt, scripts);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new CliException(
                $"Could not write scripts under {Path.GetFullPath(arguments.ScriptsDirectory)}: {exception.Message} Nothing was recorded.",
                ExitCode.Scripts, exception);
        }
    }

    // Scripts the audit log does not know about would be unapproved changes waiting to be run, so they go too.
    private static CliException WithoutUnrecordedScripts(CliException exception, WrittenScripts scripts)
    {
        try
        {
            Directory.Delete(scripts.Directory, recursive: true);
            return new CliException($"{exception.Message} The scripts were removed.", exception.ExitCode, exception);
        }
        catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
        {
            return new CliException(
                $"{exception.Message} The scripts in {scripts.Directory} could not be removed ({cleanup.Message}); " +
                "delete them by hand, they are not approved.",
                exception.ExitCode, exception);
        }
    }

    private static void PrintScripts(WrittenScripts? scripts, TextWriter output)
    {
        if (scripts is null)
        {
            output.WriteLine("Nothing approved, so no scripts were written.");
            return;
        }

        var apply = Path.Combine(scripts.Directory, ScriptFolder.ApplyFileName);
        output.WriteLine();
        output.WriteLine("Scripts for review. SQL Index Advisor does not run them:");
        output.WriteLine($"  {apply}");
        output.WriteLine($"    sha256 {scripts.ApplySha256}");
        output.WriteLine($"  {Path.Combine(scripts.Directory, ScriptFolder.RollbackFileName)}");
        output.WriteLine($"    sha256 {scripts.RollbackSha256}");
        output.WriteLine($"Read apply.sql, then run it yourself, for example: sqlcmd -b -S <server> -E -i \"{apply}\"");
    }

    private static IReadOnlyList<ProposalValidation> InRankOrder(IReadOnlyList<ProposalValidation> validations, AdviceResult advice) =>
        validations
            .OrderBy(validation =>
                advice.Assessments.FirstOrDefault(assessment => assessment.FindingId == validation.Finding.Id)?.Rank ?? int.MaxValue)
            .ToList();

    private static void RecordAudit(string path, AuditRecord record, TextWriter output)
    {
        try
        {
            var existing = AuditLog.Verify(path);
            if (!existing.IsIntact)
            {
                output.WriteLine(
                    $"WARNING: the audit log is broken at line {existing.BrokenLine}: {existing.Problem} " +
                    "Appending anyway; the break stays detectable.");
            }

            AuditLog.Append(path, record);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new CliException($"Could not write the audit log {Path.GetFullPath(path)}: {exception.Message}", ExitCode.AuditLog, exception);
        }

        var outcomes = record.Decisions.GroupBy(decision => decision.Outcome).ToDictionary(group => group.Key, group => group.Count());
        output.WriteLine();
        output.WriteLine(
            $"Recorded {outcomes.GetValueOrDefault(DecisionOutcome.Approved)} approved, " +
            $"{outcomes.GetValueOrDefault(DecisionOutcome.Declined)} declined and " +
            $"{outcomes.GetValueOrDefault(DecisionOutcome.BlockedByValidation)} blocked in {Path.GetFullPath(path)}");
    }
}
