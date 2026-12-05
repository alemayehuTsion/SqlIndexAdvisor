using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SqlIndexAdvisor.Core.Audit;

// JSON Lines, one record per approval session. Every line stores the SHA-256 of the line before it, so editing,
// inserting or deleting a record breaks the chain at that point. A chain cannot reveal records cut off the end of the
// file; that needs the last hash kept somewhere else.
public static class AuditLog
{
    private const string PreviousHashProperty = "previousHash";
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // The relaxed encoder keeps quotes and non-ASCII names readable; the log is never embedded in HTML.
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    public static void Append(string path, AuditRecord record)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

        // One handle for read and write, shared for reading only, so a second writer cannot slip in between.
        using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        var existing = ReadAll(stream);

        if (existing.Length > 0 && !existing.EndsWith('\n'))
        {
            throw new InvalidDataException(
                $"Audit log {path} ends with an incomplete record; check it with Verify before appending.");
        }

        var line = Serialize(record, previousHash: LastLineHash(existing));
        stream.Seek(0, SeekOrigin.End);
        stream.Write(Utf8.GetBytes(line + "\n"));
    }

    public static AuditVerification Verify(string path)
    {
        if (!File.Exists(path))
        {
            return new AuditVerification(0, BrokenLine: null, Problem: null);
        }

        var content = File.ReadAllText(path, Utf8);
        var lines = Lines(content);
        if (content.Length > 0 && !content.EndsWith('\n'))
        {
            return new AuditVerification(lines.Count - 1, lines.Count, "The last record is incomplete.");
        }

        string? expectedHash = null;
        for (var index = 0; index < lines.Count; index++)
        {
            var problem = CheckLine(lines[index], expectedHash);
            if (problem is not null)
            {
                return new AuditVerification(index, index + 1, problem);
            }

            expectedHash = Hash(lines[index]);
        }

        return new AuditVerification(lines.Count, BrokenLine: null, Problem: null);
    }

    public static IReadOnlyList<AuditRecord> Read(string path) =>
        File.Exists(path)
            ? Lines(File.ReadAllText(path, Utf8)).Select(line => JsonSerializer.Deserialize<AuditRecord>(line, JsonOptions)!).ToList()
            : [];

    private static string Serialize(AuditRecord record, string? previousHash)
    {
        var json = JsonSerializer.SerializeToNode(record, JsonOptions)!.AsObject();
        json[PreviousHashProperty] = previousHash;
        return json.ToJsonString(JsonOptions);
    }

    private static string? CheckLine(string line, string? expectedHash)
    {
        string? storedHash;
        try
        {
            storedHash = JsonNode.Parse(line)?[PreviousHashProperty]?.GetValue<string>();
        }
        catch (JsonException)
        {
            return "The record is not valid JSON.";
        }

        return storedHash == expectedHash
            ? null
            : "The record does not follow the one before it: a record was changed, inserted or removed.";
    }

    private static string? LastLineHash(string content) =>
        Lines(content) is { Count: > 0 } lines ? Hash(lines[^1]) : null;

    private static string Hash(string line) => Convert.ToHexStringLower(SHA256.HashData(Utf8.GetBytes(line)));

    private static List<string> Lines(string content) =>
        content.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string ReadAll(FileStream stream)
    {
        using var reader = new StreamReader(stream, Utf8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        return reader.ReadToEnd();
    }
}
