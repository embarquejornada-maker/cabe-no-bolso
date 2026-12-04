namespace CabeNoBolso;

public sealed record AppSecrets(
    string DatabasePath,
    string MercadoPagoAccessToken,
    string WebhookSecret,
    string ComprarUrl,
    IReadOnlySet<string> DevFakePurchases,
    bool IsDevelopment)
{
    public bool AllowsFakePurchase(string email)
        => IsDevelopment && DevFakePurchases.Contains(email);

    public static AppSecrets Load(IConfiguration config, IHostEnvironment env)
    {
        var isDevelopment = env.IsDevelopment();
        var fakes = isDevelopment
            ? Emails.ParseList(config["DevFakePurchases"])
            : new HashSet<string>(StringComparer.Ordinal);

        var configuredPath = config["Database:Path"];
        var databasePath = string.IsNullOrWhiteSpace(configuredPath)
            ? DefaultDatabasePath(env.ContentRootPath)
            : Path.GetFullPath(configuredPath);

        return new AppSecrets(
            databasePath,
            config["MercadoPago:AccessToken"] ?? "",
            config["MercadoPago:WebhookSecret"] ?? "",
            config["ComprarUrl"] ?? "",
            fakes,
            isDevelopment);
    }

    public static string DefaultDatabasePath(string contentRoot)
    {
        var sourceTree = Path.GetFullPath(Path.Combine(contentRoot, "..", "data", "app.db"));
        var published = Path.GetFullPath(Path.Combine(contentRoot, "data", "app.db"));
        var indexBesideParent = Path.Combine(contentRoot, "..", "index.html");
        return File.Exists(indexBesideParent) ? sourceTree : published;
    }
}
