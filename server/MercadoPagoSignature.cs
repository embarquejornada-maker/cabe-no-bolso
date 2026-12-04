using System.Security.Cryptography;
using System.Text;

namespace CabeNoBolso;

public static class MercadoPagoSignature
{
    public static string Manifest(string? dataId, string? requestId, string ts)
    {
        var id = dataId ?? "";
        if (id.Any(char.IsLetter))
            id = id.ToLowerInvariant();

        return $"id:{id};request-id:{requestId};ts:{ts};";
    }

    public static bool IsValid(string? signatureHeader, string? requestId, string? dataId, string? secret)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(signatureHeader))
            return false;

        string? ts = null;
        string? v1 = null;
        foreach (var part in signatureHeader.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var split = part.Split('=', 2);
            if (split.Length != 2)
                continue;

            var key = split[0].Trim();
            var value = split[1].Trim();
            if (key == "ts")
                ts = value;
            else if (key == "v1")
                v1 = value;
        }

        if (string.IsNullOrEmpty(ts) || string.IsNullOrEmpty(v1))
            return false;

        var expected = HmacHex(secret, Manifest(dataId, requestId, ts));
        var actual = v1.ToLowerInvariant();
        var expectedBytes = Encoding.ASCII.GetBytes(expected);
        var actualBytes = Encoding.ASCII.GetBytes(actual);
        return expectedBytes.Length == actualBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    public static string HmacHex(string secret, string manifest)
    {
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(manifest));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
