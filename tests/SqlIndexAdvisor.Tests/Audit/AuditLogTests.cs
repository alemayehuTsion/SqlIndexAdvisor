using System.Text.Json.Nodes;

using SqlIndexAdvisor.Core.Advice;
using SqlIndexAdvisor.Core.Approval;
using SqlIndexAdvisor.Core.Audit;
using SqlIndexAdvisor.Core.Collection;
using SqlIndexAdvisor.Core.Rules;
using SqlIndexAdvisor.Core.Scripts;
using SqlIndexAdvisor.Core.Validation;

using SqlIndexAdvisor.Tests.Rules;

using static SqlIndexAdvisor.Tests.Rules.SnapshotBuilder;

namespace SqlIndexAdvisor.Tests.Audit;

public sealed class AuditLogTests : IDisposable
{
    private static readonly DateTimeOffset RecordedAt = new(2026, 12, 5, 9, 30, 0, TimeSpan.Zero);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"SqlIndexAdvisorTests-{Guid.NewGuid():N}");

    private string LogPath => Path.Combine(_directory, "audit", "advisor-audit.jsonl");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void RecordsWhoApprovedWhatOnWhichEvidence()
    {
        var record = Record(AdviceSource.Model);

        Assert.Equal("SHOP\\reviewer", record.ApprovedBy);
        Assert.Equal("TestDb", record.Database.Name);
        Assert.Equal(720, record.Database.StatisticsWindowHours);
        Assert.Equal("claude-test", record.Advice.Model);

        var create = record.Decisions[0];
        Assert.Equal(DecisionOutcome.Approved, create.Outcome);
        Assert.Equal(1, create.Rank);
        Assert.Equal("create", create.Change.Kind);
        Assert.Equal("[dbo].[Orders]", create.Change.Table);
        Assert.Equal("IX_Orders_CustomerId_OrderDate", create.Change.IndexName);
        Assert.Equal(["CustomerId", "OrderDate DESC"], create.Change.KeyColumns);
        Assert.Equal(["Status"], create.Change.IncludedColumns);
        Assert.Equal([new AuditEvidence("seeks", "120")], create.Evidence);
        Assert.Equal("Cuts reads on the slow query.", create.AiExplanation);
        Assert.NotNull(create.RevalidationIssues);

        var drop = record.Decisions[1];
        Assert.Equal(DecisionOutcome.Declined, drop.Outcome);
        Assert.Null(drop.RevalidationIssues);
    }

    [Fact]
    public void LeavesOutExplanationsThatNoModelWrote()
    {
        var record = Record(AdviceSource.Deterministic);

        Assert.All(record.Decisions, decision =>
        {
            Assert.Null(decision.AiExplanation);
            Assert.Null(decision.AiRisks);
        });
    }

    [Fact]
    public void AppendsOneLinePerRecordAndReadsThemBack()
    {
        AuditLog.Append(LogPath, Record(AdviceSource.Model));
        AuditLog.Append(LogPath, Record(AdviceSource.Deterministic));

        Assert.Equal(2, File.ReadAllLines(LogPath).Length);
        var records = AuditLog.Read(LogPath);
        Assert.Equal([AdviceSource.Model, AdviceSource.Deterministic], records.Select(record => record.Advice.Source));
        Assert.Equal(DecisionOutcome.Declined, records[0].Decisions[1].Outcome);
    }

    [Fact]
    public void WritesEnumsAsKebabCaseText()
    {
        AuditLog.Append(LogPath, Record(AdviceSource.Model));

        var line = File.ReadAllText(LogPath);
        Assert.Contains("\"outcome\":\"approved\"", line);
        Assert.Contains("\"source\":\"model\"", line);
        Assert.Contains("\"level\":\"warning\"", line);
    }

    [Fact]
    public void ChainsEachRecordToTheOneBeforeIt()
    {
        AuditLog.Append(LogPath, Record(AdviceSource.Model));
        AuditLog.Append(LogPath, Record(AdviceSource.Model));

        var hashes = File.ReadAllLines(LogPath).Select(line => JsonNode.Parse(line)!["previousHash"]?.GetValue<string>()).ToList();
        Assert.Null(hashes[0]);
        Assert.Matches("^[0-9a-f]{64}$", hashes[1]);

        var verification = AuditLog.Verify(LogPath);
        Assert.True(verification.IsIntact);
        Assert.Equal(2, verification.RecordCount);
    }

    [Fact]
    public void DetectsAnEditedRecord()
    {
        AppendThree();
        var lines = File.ReadAllLines(LogPath);
        lines[0] = lines[0].Replace("\"outcome\":\"declined\"", "\"outcome\":\"approved\"");
        WriteLines(lines);

        var verification = AuditLog.Verify(LogPath);

        Assert.False(verification.IsIntact);
        Assert.Equal(2, verification.BrokenLine);
    }

    [Fact]
    public void DetectsARemovedRecord()
    {
        AppendThree();
        WriteLines(File.ReadAllLines(LogPath).Where((_, index) => index != 1));

        Assert.Equal(2, AuditLog.Verify(LogPath).BrokenLine);
    }

    [Fact]
    public void DetectsAnIncompleteLastRecordAndRefusesToAppend()
    {
        AppendThree();
        File.AppendAllText(LogPath, "{\"schemaVersion\":1,\"recorded");

        var verification = AuditLog.Verify(LogPath);
        Assert.Equal(4, verification.BrokenLine);
        Assert.Equal(3, verification.RecordCount);

        Assert.Throws<InvalidDataException>(() => AuditLog.Append(LogPath, Record(AdviceSource.Model)));
    }

    [Fact]
    public void DetectsALineThatIsNotJson()
    {
        AppendThree();
        WriteLines(File.ReadAllLines(LogPath).Append("not json"));

        Assert.Equal(4, AuditLog.Verify(LogPath).BrokenLine);
    }

    [Fact]
    public void RecordsTheScriptsWrittenForTheApproval()
    {
        var record = Record(AdviceSource.Model, new WrittenScripts("scripts/20261205-093000", "aa11", "bb22"));
        AuditLog.Append(LogPath, record);

        var read = Assert.Single(AuditLog.Read(LogPath));
        Assert.Equal(AuditRecord.CurrentSchemaVersion, read.SchemaVersion);
        Assert.Equal(new AuditScripts("scripts/20261205-093000", "aa11", "bb22"), read.Scripts);
        Assert.Null(Record(AdviceSource.Model).Scripts);
    }

    [Fact]
    public void ReadsVersionOneRecordsWithoutScripts()
    {
        AuditLog.Append(LogPath, Record(AdviceSource.Model));
        var line = JsonNode.Parse(File.ReadAllText(LogPath))!.AsObject();
        line["schemaVersion"] = 1;
        line.Remove("scripts");
        File.WriteAllText(LogPath, line.ToJsonString() + "\n");

        var read = Assert.Single(AuditLog.Read(LogPath));

        Assert.Equal(1, read.SchemaVersion);
        Assert.Null(read.Scripts);
    }

    [Fact]
    public void TreatsAMissingLogAsEmptyAndIntact()
    {
        Assert.True(AuditLog.Verify(LogPath).IsIntact);
        Assert.Empty(AuditLog.Read(LogPath));
    }

    private void AppendThree()
    {
        for (var index = 0; index < 3; index++)
        {
            AuditLog.Append(LogPath, Record(AdviceSource.Model));
        }
    }

    private void WriteLines(IEnumerable<string> lines) => File.WriteAllText(LogPath, string.Concat(lines.Select(line => line + "\n")));

    private static AuditRecord Record(AdviceSource source, WrittenScripts? scripts = null)
    {
        var snapshot = Snapshot()
            .WithColumn("Orders", "OrderId")
            .WithColumn("Orders", "CustomerId")
            .WithColumn("Orders", "OrderDate", type: "datetime2", maxLengthBytes: 6)
            .WithColumn("Orders", "Status", type: "varchar", maxLengthBytes: 20)
            .WithIndex("Orders", "PK_Orders", keys: ["OrderId"], isClustered: true, isPrimaryKey: true)
            .WithIndex("Orders", "IX_Orders_Status", keys: ["Status"])
            .Build();

        var create = new Finding("missing-index", Severity.High, Dbo("Orders"), "IX_Orders_CustomerId_OrderDate",
            "Seeks on CustomerId and OrderDate.", [Evidence.From("seeks", 120)],
            new CreateIndex(Dbo("Orders"), "IX_Orders_CustomerId_OrderDate",
                [new IndexKeyColumn("CustomerId", IsDescending: false), new IndexKeyColumn("OrderDate", IsDescending: true)], ["Status"]));
        var drop = new Finding("unused-index", Severity.Medium, Dbo("Orders"), "IX_Orders_Status",
            "Never read.", [Evidence.From("reads", 0)], new DropIndex(Dbo("Orders"), "IX_Orders_Status"));

        var validator = new ProposalValidator(new ValidatorOptions { MaxNonclusteredIndexesPerTable = 1 });
        var proposals = validator.Validate(snapshot, [create, drop]);
        var check = new ApprovalReview(validator).Check(snapshot, proposals, [create.Id]);

        var advice = new AdviceResult(
            source,
            [new Assessment(create.Id, 1, "Cuts reads on the slow query.", "More writes."), new Assessment(drop.Id, 2, "Unused.", "")],
            [],
            source == AdviceSource.Model ? "claude-test" : null);

        return AuditRecord.Create(
            new AuditContext(RecordedAt, "SHOP\\reviewer", "TEST-PC", "17.0.1000.7", "Anthropic", AiModel: null),
            snapshot,
            new RuleOptions(),
            advice,
            check,
            scripts);
    }
}
