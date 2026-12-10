using System.Security.Cryptography;
using System.Text;

namespace EfCoreQueryTagLedger;

/// <summary>
/// Computes stable fingerprints for normalized SQL.
/// </summary>
public static class QueryFingerprint
{
    /// <summary>
    /// Returns the first 16 hex characters of the SHA-256 of the normalized SQL.
    /// </summary>
    public static string Compute(string normalizedSql)
    {
        ArgumentNullException.ThrowIfNull(normalizedSql);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedSql));
        return Convert.ToHexStringLower(hash, 0, 8);
    }

    /// <summary>
    /// Normalizes and fingerprints raw SQL in one step.
    /// </summary>
    public static string FromSql(string sql) => Compute(SqlNormalizer.Normalize(sql));
}
