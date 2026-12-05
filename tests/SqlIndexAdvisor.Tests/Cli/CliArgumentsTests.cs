using SqlIndexAdvisor.Cli;

namespace SqlIndexAdvisor.Tests.Cli;

public class CliArgumentsTests
{
    [Fact]
    public void DefaultsToInteractiveApprovalWithTheDefaultAuditLog()
    {
        var arguments = CliArguments.Parse([]);

        Assert.Equal(ApprovalMode.Interactive, arguments.Mode);
        Assert.Equal(CliArguments.DefaultAuditLogPath, arguments.AuditLogPath);
        Assert.Empty(arguments.ApprovedIds);
    }

    [Fact]
    public void CollectsOneApprovedIdPerRepeatedOptionKeepingCommas()
    {
        var arguments = CliArguments.Parse(["--approve", "missing-index:dbo.Orders:CustomerId,OrderDate", "--approve", " c:dbo.T:Z "]);

        Assert.Equal(ApprovalMode.Listed, arguments.Mode);
        Assert.Equal(["missing-index:dbo.Orders:CustomerId,OrderDate", "c:dbo.T:Z"], arguments.ApprovedIds);
    }

    [Fact]
    public void ParsesReportOnlyAuditLogAndThresholds()
    {
        var arguments = CliArguments.Parse(["--report-only", "--audit-log", "x.jsonl", "--min-window-hours", "0", "--min-seeks", "1"]);

        Assert.Equal(ApprovalMode.ReportOnly, arguments.Mode);
        Assert.Equal("x.jsonl", arguments.AuditLogPath);
        Assert.Equal(TimeSpan.Zero, arguments.RuleOptions.MinimumStatisticsWindow);
        Assert.Equal(1, arguments.RuleOptions.MinimumMissingIndexSeeks);
    }

    [Theory]
    [InlineData("--bogus")]
    [InlineData("--approve")]
    [InlineData("--approve", " ")]
    [InlineData("--min-seeks", "-1")]
    [InlineData("--min-seeks", "many")]
    [InlineData("--report-only", "--approve", "a:dbo.T:X")]
    public void ReportsBadOptionsAsUsageErrors(params string[] args)
    {
        var error = Assert.Throws<CliException>(() => CliArguments.Parse(args));

        Assert.Equal(ExitCode.Usage, error.ExitCode);
    }

    [Fact]
    public void ScriptsDefaultToTheScriptsFolderWithoutOnline()
    {
        var defaults = CliArguments.Parse([]);
        var chosen = CliArguments.Parse(["--scripts-dir", "out", "--online"]);

        Assert.Equal((CliArguments.DefaultScriptsDirectory, false), (defaults.ScriptsDirectory, defaults.Online));
        Assert.Equal(("out", true), (chosen.ScriptsDirectory, chosen.Online));
    }

    [Fact]
    public void RecognisesHelp()
    {
        Assert.True(CliArguments.Parse(["--help"]).ShowHelp);
    }
}
