using System.Security.Cryptography;
using System.Text;
using ExpensesBot.Data.Entities;

namespace ExpensesBot.Data;

/// <summary>How personal access tokens and device tokens are made and stored: random, shown once, kept as a hash.</summary>
public static class AccessTokens
{
    /// <summary>"eb_" and 32 random bytes in URL-safe base64.</summary>
    public static string New() => ApiToken.Prefix + RandomUrlSafe(32);

    /// <summary>Hex SHA-256: the database never holds a usable token.</summary>
    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static string RandomUrlSafe(int bytes) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
