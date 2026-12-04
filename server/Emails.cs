namespace CabeNoBolso;

public static class Emails
{
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var email = raw.Trim().ToLowerInvariant();
        if (email.Length > 254)
            return null;

        var at = email.IndexOf('@');
        if (at <= 0 || at != email.LastIndexOf('@') || at == email.Length - 1)
            return null;

        if (email.Any(char.IsWhiteSpace))
            return null;

        return email;
    }

    public static HashSet<string> ParseList(string? raw)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(raw))
            return set;

        char[] separators = [',', ';', ' ', '\n', '\t', '\r'];
        foreach (var part in raw.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var email = Normalize(part);
            if (email is not null)
                set.Add(email);
        }

        return set;
    }
}
