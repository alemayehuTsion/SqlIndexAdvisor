using System.Security.Cryptography;
using System.Text;

namespace SqlIndexAdvisor.Core;

// Hashes text exactly as it is written to disk (UTF-8 without a byte order mark), so a hash taken here matches a
// hash taken later from the file with any standard tool, such as Get-FileHash or sha256sum.
public static class Sha256Text
{
    public static UTF8Encoding Encoding { get; } = new(encoderShouldEmitUTF8Identifier: false);

    public static string Of(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.GetBytes(text)));
}
