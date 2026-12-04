using System.Security.Claims;
using System.Text.Json;
using CabeNoBolso;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;

var builder = WebApplication.CreateBuilder(args);

var overlays = new Dictionary<string, string?>();
MapEnv("MP_ACCESS_TOKEN", "MercadoPago:AccessToken");
MapEnv("MP_WEBHOOK_SECRET", "MercadoPago:WebhookSecret");
MapEnv("COMPRAR_URL", "ComprarUrl");
MapEnv("DEV_FAKE_PURCHASES", "DevFakePurchases");
MapEnv("DATABASE_PATH", "Database:Path");
if (overlays.Count > 0)
    builder.Configuration.AddInMemoryCollection(overlays);

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
    options.KnownProxies.Add(System.Net.IPAddress.Loopback);
    options.KnownProxies.Add(System.Net.IPAddress.IPv6Loopback);
});

var databasePath = builder.Configuration["Database:Path"];
databasePath = string.IsNullOrWhiteSpace(databasePath)
    ? AppSecrets.DefaultDatabasePath(builder.Environment.ContentRootPath)
    : Path.GetFullPath(databasePath);
var keyDirectory = new DirectoryInfo(Path.Combine(Path.GetDirectoryName(databasePath)!, "keys"));
keyDirectory.Create();
builder.Services.AddDataProtection()
    .SetApplicationName("CabeNoBolso")
    .PersistKeysToFileSystem(keyDirectory);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<LoginThrottle>();
builder.Services.AddSingleton<PasswordService>();
builder.Services.AddSingleton<PageRenderer>();
builder.Services.AddSingleton(sp => AppSecrets.Load(
    sp.GetRequiredService<IConfiguration>(),
    sp.GetRequiredService<IHostEnvironment>()));
builder.Services.AddSingleton(sp => new AppDatabase(sp.GetRequiredService<AppSecrets>().DatabasePath));
builder.Services.AddHttpClient<IMercadoPagoClient, MercadoPagoClient>();

// Production marca o cookie como Secure (o Caddy entrega HTTPS).
// Development segue o esquema da requisição para o `dotnet run` em http://127.0.0.1 funcionar.
var secureCookies = builder.Environment.IsDevelopment()
    ? CookieSecurePolicy.SameAsRequest
    : CookieSecurePolicy.Always;

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "cnb_session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = secureCookies;
        options.Cookie.Path = "/";
        options.ExpireTimeSpan = TimeSpan.FromDays(30);
        options.SlidingExpiration = true;
        options.LoginPath = "/login.html";
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.Redirect("/login.html");
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();

var app = builder.Build();

var startupSecrets = app.Services.GetRequiredService<AppSecrets>();
_ = app.Services.GetRequiredService<AppDatabase>();
app.Logger.LogInformation(
    "Cabe no Bolso pronto. Desenvolvimento={Dev}. Compras de teste={Quantidade}.",
    startupSecrets.IsDevelopment,
    startupSecrets.DevFakePurchases.Count);
if (!startupSecrets.IsDevelopment && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DEV_FAKE_PURCHASES")))
    app.Logger.LogWarning("DEV_FAKE_PURCHASES está definido e foi ignorado fora de Development.");

app.UseForwardedHeaders();
app.UseExceptionHandler(handler => handler.Run(async context =>
{
    var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Erro");
    logger.LogError("Falha ao processar {Method} {Path}", context.Request.Method, context.Request.Path);
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "application/json; charset=utf-8";
    await context.Response.WriteAsJsonAsync(new { ok = false, mensagem = "Algo deu errado. Tente de novo." });
}));
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/auth.css", (PageRenderer pages) => Results.Text(pages.Stylesheet(), "text/css; charset=utf-8"));
app.MapGet("/login.html", (PageRenderer pages) => Html(pages.LoginPage()));
app.MapGet("/criar-senha.html", (PageRenderer pages) => Html(pages.CreatePasswordPage()));
app.MapGet("/api/config", (AppSecrets secrets) => Results.Json(new { comprarUrl = secrets.ComprarUrl }));

app.MapGet("/", ServeApp);
app.MapGet("/index.html", ServeApp);

// TODO: recuperar senha por email. Fora deste protótipo; a tela só orienta a falar com o suporte.
app.MapPost("/api/login", Login);
app.MapPost("/api/criar-senha", CriarSenha);
app.MapPost("/api/sair", async (HttpContext ctx) =>
{
    await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.NoContent();
});
app.MapPost("/api/mercadopago/webhook", Webhook);

app.Run();

static IResult Html(string html)
{
    return Results.Text(html, "text/html; charset=utf-8");
}

static async Task ServeApp(
    HttpContext ctx,
    AppSecrets secrets,
    AppDatabase db,
    PageRenderer pages)
{
    if (ctx.User.Identity?.IsAuthenticated != true)
    {
        ctx.Response.Redirect("/login.html");
        return;
    }

    var email = ctx.User.FindFirstValue(ClaimTypes.Email);
    if (string.IsNullOrEmpty(email) || !HasAccess(secrets, db, email))
    {
        await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        ctx.Response.Redirect("/login.html?aviso=inativo");
        return;
    }

    ctx.Response.Headers.CacheControl = "no-store";
    ctx.Response.ContentType = "text/html; charset=utf-8";
    await ctx.Response.WriteAsync(pages.AuthenticatedApp());
}

static async Task<IResult> Login(
    HttpContext ctx,
    Credenciais body,
    AppSecrets secrets,
    AppDatabase db,
    PasswordService passwords,
    LoginThrottle throttle,
    ILoggerFactory loggerFactory)
{
    var logger = loggerFactory.CreateLogger("Login");
    var ipKey = "ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "?");
    if (throttle.IsLocked(ipKey, LoginThrottle.MaxFailuresPerIp))
        return Erro(StatusCodes.Status429TooManyRequests, Mensagens.MuitasTentativas);

    var email = Emails.Normalize(body.Email);
    if (email is null || string.IsNullOrEmpty(body.Senha))
        return Erro(StatusCodes.Status400BadRequest, string.IsNullOrEmpty(body.Senha) && email is not null
            ? Mensagens.InformeEmailSenha
            : email is null ? Mensagens.EmailInvalido : Mensagens.InformeEmailSenha);

    var emailKey = "login:" + email;
    if (throttle.IsLocked(emailKey, LoginThrottle.MaxFailuresPerEmail))
        return Erro(StatusCodes.Status429TooManyRequests, Mensagens.MuitasTentativas);

    var hash = db.GetPasswordHash(email);
    if (!passwords.Verify(email, hash, body.Senha))
    {
        throttle.RegisterFailure(emailKey);
        throttle.RegisterFailure(ipKey);
        logger.LogInformation("Login recusado para {Email}", email);
        return Erro(StatusCodes.Status401Unauthorized, Mensagens.Credenciais);
    }

    if (!HasAccess(secrets, db, email))
    {
        logger.LogInformation("Acesso bloqueado para {Email}", email);
        return Erro(StatusCodes.Status403Forbidden, Mensagens.CompraInativa);
    }

    throttle.Reset(emailKey);
    await SignIn(ctx, email);
    logger.LogInformation("Login aceito para {Email}", email);
    return Results.Json(new { ok = true });
}

static async Task<IResult> CriarSenha(
    HttpContext ctx,
    NovaSenha body,
    AppSecrets secrets,
    AppDatabase db,
    PasswordService passwords,
    LoginThrottle throttle,
    ILoggerFactory loggerFactory)
{
    var logger = loggerFactory.CreateLogger("CriarSenha");
    var ipKey = "criar-ip:" + (ctx.Connection.RemoteIpAddress?.ToString() ?? "?");
    if (throttle.IsLocked(ipKey, LoginThrottle.MaxFailuresPerIp))
        return Erro(StatusCodes.Status429TooManyRequests, Mensagens.MuitasTentativas);

    var email = Emails.Normalize(body.Email);
    if (email is null)
        return Erro(StatusCodes.Status400BadRequest, Mensagens.EmailInvalido);

    var passwordError = PasswordService.Validate(body.Senha, body.SenhaDeNovo);
    if (passwordError is not null)
        return Erro(StatusCodes.Status400BadRequest, passwordError);

    if (!HasAccess(secrets, db, email))
    {
        throttle.RegisterFailure(ipKey);
        logger.LogInformation("Primeiro acesso sem compra para {Email}", email);
        return Erro(StatusCodes.Status403Forbidden, Mensagens.CompraNaoEncontrada, mostrarCompra: true);
    }

    if (db.GetPasswordHash(email) is not null)
        return Erro(StatusCodes.Status400BadRequest, Mensagens.JaTemSenha);

    var created = db.TryCreateUser(email, passwords.Hash(email, body.Senha!), DateTimeOffset.UtcNow.ToString("o"));
    if (!created)
        return Erro(StatusCodes.Status400BadRequest, Mensagens.JaTemSenha);

    await SignIn(ctx, email);
    logger.LogInformation("Senha criada para {Email}", email);
    return Results.Json(new { ok = true });
}

static async Task<IResult> Webhook(
    HttpRequest request,
    AppSecrets secrets,
    AppDatabase db,
    IMercadoPagoClient mercadoPago,
    ILoggerFactory loggerFactory,
    CancellationToken cancellationToken)
{
    var logger = loggerFactory.CreateLogger("Webhook");
    var queryId = request.Query["data.id"].ToString();
    if (string.IsNullOrEmpty(queryId))
        queryId = request.Query["id"].ToString();

    using var reader = new StreamReader(request.Body);
    var body = await reader.ReadToEndAsync(cancellationToken);

    var dataId = string.IsNullOrEmpty(queryId) ? ReadBodyId(body) : queryId;
    var signature = request.Headers["x-signature"].ToString();
    var requestId = request.Headers["x-request-id"].ToString();

    if (!MercadoPagoSignature.IsValid(signature, requestId, dataId, secrets.WebhookSecret))
    {
        logger.LogWarning("Webhook recusado: assinatura inválida.");
        return Results.Unauthorized();
    }

    var type = request.Query["type"].ToString();
    if (string.IsNullOrEmpty(type))
        type = ReadBodyType(body) ?? "";
    if (!string.IsNullOrEmpty(type) && !type.Equals("payment", StringComparison.OrdinalIgnoreCase))
        return Results.Ok();

    if (!MercadoPagoClient.IsSafeId(dataId))
        return Results.BadRequest();

    PaymentSnapshot? payment;
    try
    {
        payment = await mercadoPago.GetPaymentAsync(dataId!, cancellationToken);
    }
    catch (Exception ex)
    {
        logger.LogWarning("Falha ao consultar o pagamento {PaymentId}: {Tipo}", dataId, ex.GetType().Name);
        return Results.StatusCode(StatusCodes.Status500InternalServerError);
    }

    if (payment is null)
    {
        logger.LogWarning("Pagamento {PaymentId} não encontrado na API.", dataId);
        return Results.StatusCode(StatusCodes.Status500InternalServerError);
    }

    var payerEmail = Emails.Normalize(payment.PayerEmail);
    if (payment.Status == "approved" && payerEmail is null)
    {
        logger.LogWarning("Pagamento {PaymentId} aprovado sem email do pagador.", payment.Id);
        return Results.Ok();
    }

    db.UpsertPurchase(payerEmail, payment.Id, payment.Status, DateTimeOffset.UtcNow.ToString("o"));
    logger.LogInformation("Pagamento {PaymentId} gravado com status {Status}", payment.Id, payment.Status);
    return Results.Ok();
}

static bool HasAccess(AppSecrets secrets, AppDatabase db, string email)
    => secrets.AllowsFakePurchase(email) || db.HasApprovedPurchase(email);

static async Task SignIn(HttpContext ctx, string email)
{
    var claims = new List<Claim>
    {
        new(ClaimTypes.NameIdentifier, email),
        new(ClaimTypes.Email, email),
        new(ClaimTypes.Name, email)
    };
    var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
    await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
}

static IResult Erro(int status, string mensagem, bool mostrarCompra = false)
    => Results.Json(new { ok = false, mensagem, mostrarCompra }, statusCode: status);

static string? ReadBodyId(string body)
{
    if (string.IsNullOrWhiteSpace(body))
        return null;
    try
    {
        using var document = JsonDocument.Parse(body);
        if (document.RootElement.TryGetProperty("data", out var data)
            && data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("id", out var id))
        {
            return id.ValueKind switch
            {
                JsonValueKind.String => id.GetString(),
                JsonValueKind.Number => id.GetRawText(),
                _ => null
            };
        }
    }
    catch (JsonException)
    {
        return null;
    }

    return null;
}

static string? ReadBodyType(string body)
{
    if (string.IsNullOrWhiteSpace(body))
        return null;
    try
    {
        using var document = JsonDocument.Parse(body);
        if (document.RootElement.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String)
            return type.GetString();
    }
    catch (JsonException)
    {
        return null;
    }

    return null;
}

void MapEnv(string envName, string configKey)
{
    var value = Environment.GetEnvironmentVariable(envName);
    if (!string.IsNullOrEmpty(value))
        overlays[configKey] = value;
}

public sealed record Credenciais(string? Email, string? Senha);
public sealed record NovaSenha(string? Email, string? Senha, string? SenhaDeNovo);

public partial class Program;
