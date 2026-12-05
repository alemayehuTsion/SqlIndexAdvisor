using System.Security.Cryptography;

using SqlIndexAdvisor.Core.Scripts;

namespace SqlIndexAdvisor.Tests.Scripts;

public sealed class ScriptFolderTests : IDisposable
{
    private static readonly DateTimeOffset ApprovedAt = new(2026, 12, 5, 12, 30, 15, TimeSpan.FromHours(3));
    private static readonly ChangeScripts Scripts = new("-- apply\nSELECT 1;\n", "-- rollback, naïve\nSELECT 2;\n");

    private readonly string _parent = Path.Combine(Path.GetTempPath(), $"SqlIndexAdvisorTests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_parent))
        {
            Directory.Delete(_parent, recursive: true);
        }
    }

    [Fact]
    public void WritesBothScriptsIntoAFolderNamedAfterTheApprovalTimeInUtc()
    {
        var written = ScriptFolder.Write(_parent, ApprovedAt, Scripts);

        Assert.Equal(Path.Combine(_parent, "20261205-093015"), written.Directory);
        Assert.Equal(Scripts.Apply, File.ReadAllText(Path.Combine(written.Directory, "apply.sql")));
        Assert.Equal(Scripts.Rollback, File.ReadAllText(Path.Combine(written.Directory, "rollback.sql")));
    }

    [Fact]
    public void HashesMatchTheBytesOnDisk()
    {
        var written = ScriptFolder.Write(_parent, ApprovedAt, Scripts);

        Assert.Equal(FileHash(Path.Combine(written.Directory, "apply.sql")), written.ApplySha256);
        Assert.Equal(FileHash(Path.Combine(written.Directory, "rollback.sql")), written.RollbackSha256);
    }

    [Fact]
    public void WritesWithoutAByteOrderMark()
    {
        var written = ScriptFolder.Write(_parent, ApprovedAt, Scripts);

        Assert.Equal((byte)'-', File.ReadAllBytes(Path.Combine(written.Directory, "apply.sql"))[0]);
    }

    [Fact]
    public void NeverReusesAnExistingFolder()
    {
        var first = ScriptFolder.Write(_parent, ApprovedAt, Scripts);
        var second = ScriptFolder.Write(_parent, ApprovedAt, Scripts);

        Assert.Equal(first.Directory + "-2", second.Directory);
    }

    private static string FileHash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
}
