using System.Globalization;

namespace SqlIndexAdvisor.Core.Scripts;

public sealed record WrittenScripts(string Directory, string ApplySha256, string RollbackSha256);

public static class ScriptFolder
{
    public const string ApplyFileName = "apply.sql";
    public const string RollbackFileName = "rollback.sql";

    // One new folder per approval, never reused: an existing folder may hold scripts someone already reviewed.
    public static WrittenScripts Write(string parentDirectory, DateTimeOffset approvedAt, ChangeScripts scripts)
    {
        var directory = CreateNewFolder(parentDirectory, approvedAt.ToUniversalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));

        File.WriteAllText(Path.Combine(directory, ApplyFileName), scripts.Apply, Sha256Text.Encoding);
        File.WriteAllText(Path.Combine(directory, RollbackFileName), scripts.Rollback, Sha256Text.Encoding);

        return new WrittenScripts(directory, Sha256Text.Of(scripts.Apply), Sha256Text.Of(scripts.Rollback));
    }

    private static string CreateNewFolder(string parentDirectory, string name)
    {
        for (var attempt = 1; ; attempt++)
        {
            var candidate = Path.GetFullPath(Path.Combine(parentDirectory, attempt == 1 ? name : $"{name}-{attempt}"));
            if (!Directory.Exists(candidate))
            {
                Directory.CreateDirectory(candidate);
                return candidate;
            }
        }
    }
}
