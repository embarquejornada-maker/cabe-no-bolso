using System.Collections.Concurrent;
using CabeNoBolso;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace CabeNoBolso.Tests;

public sealed class FakeMercadoPago : IMercadoPagoClient
{
    public Dictionary<string, PaymentSnapshot> Payments { get; } = new(StringComparer.Ordinal);
    public List<string> Requested { get; } = new();
    public Exception? Error { get; set; }

    public Task<PaymentSnapshot?> GetPaymentAsync(string paymentId, CancellationToken cancellationToken)
    {
        Requested.Add(paymentId);
        if (Error is not null)
            throw Error;
        Payments.TryGetValue(paymentId, out var payment);
        return Task.FromResult(payment);
    }
}

public sealed class CollectingLoggerProvider(ConcurrentQueue<string> lines) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new CollectingLogger(lines);
    public void Dispose() { }

    private sealed class CollectingLogger(ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lines.Enqueue(formatter(state, exception));
            if (exception is not null)
                lines.Enqueue(exception.ToString());
        }
    }
}

public class AppFactory : WebApplicationFactory<Program>
{
    public string DbPath { get; }
    public FakeMercadoPago MercadoPago { get; } = new();
    public ConcurrentQueue<string> Logs { get; } = new();
    private readonly string _environment;

    public AppFactory(string environment, string? webhookSecret, string? fakePurchases)
    {
        _environment = environment;
        DbPath = Path.Combine(Path.GetTempPath(), "cnb-" + Guid.NewGuid().ToString("N"), "app.db");
        Directory.CreateDirectory(Path.GetDirectoryName(DbPath)!);
        Environment.SetEnvironmentVariable("DATABASE_PATH", DbPath);
        Environment.SetEnvironmentVariable("COMPRAR_URL", "https://exemplo.test/comprar");
        Environment.SetEnvironmentVariable("MP_ACCESS_TOKEN", "TEST-token-nao-logar");
        Environment.SetEnvironmentVariable("DEV_FAKE_PURCHASES", fakePurchases);
        Environment.SetEnvironmentVariable("MP_WEBHOOK_SECRET", webhookSecret);
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", environment);

        var secrets = Services.GetRequiredService<AppSecrets>();
        if (secrets.DatabasePath != Path.GetFullPath(DbPath))
            throw new InvalidOperationException($"Banco de teste inesperado: {secrets.DatabasePath}");
        _ = Services.GetRequiredService<AppDatabase>();
    }

    public AppDatabase Database => Services.GetRequiredService<AppDatabase>();

    public HttpClient CreatePlainClient(bool https = false)
        => CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
            BaseAddress = new Uri(https ? "https://localhost" : "http://localhost")
        });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.UseContentRoot(FindServerRoot());
        builder.ConfigureLogging(logging => logging.AddProvider(new CollectingLoggerProvider(Logs)));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IMercadoPagoClient>();
            services.AddSingleton<IMercadoPagoClient>(MercadoPago);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        var directory = Path.GetDirectoryName(DbPath);
        if (directory is not null && Directory.Exists(directory))
            Directory.Delete(directory, true);
    }

    public static string FindServerRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CabeNoBolso.Server.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("Não achei a pasta do servidor.");
    }
}

public sealed class DevelopmentApp() : AppFactory("Development", "segredo-de-teste", "teste@exemplo.com");

public sealed class ProductionApp() : AppFactory("Production", "segredo-de-teste", "teste@exemplo.com");

public sealed class SecretlessApp() : AppFactory("Development", null, "teste@exemplo.com");
