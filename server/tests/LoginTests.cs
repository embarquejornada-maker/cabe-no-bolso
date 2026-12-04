using System.Net;
using System.Net.Http.Json;
using CabeNoBolso;

namespace CabeNoBolso.Tests;

[CollectionDefinition("NoParallel", DisableParallelization = true)]
public sealed class NoParallel { }

[Collection("NoParallel")]
public sealed class LoginTests(DevelopmentApp app) : IClassFixture<DevelopmentApp>
{
    private const string Senha = "senha-super-secreta-9";

    [Fact]
    public async Task Visitante_nao_recebe_o_app()
    {
        using var client = app.CreatePlainClient();
        var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/login.html", response.Headers.Location?.OriginalString);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Quanto você quer gastar?", body);
    }

    [Fact]
    public async Task Tela_de_entrar_tem_o_caminho_de_primeiro_acesso()
    {
        using var client = app.CreatePlainClient();
        var html = await client.GetStringAsync("/login.html");
        Assert.Contains("Entrar", html);
        Assert.Contains("Primeiro acesso? Crie sua senha", html);
        Assert.Contains("Esqueceu a senha? Fale com o suporte.", html);
        Assert.Contains("TODO: recuperar senha por email", html);
    }

    [Fact]
    public async Task Email_sem_compra_recebe_mensagem_calma_e_link()
    {
        using var client = app.CreatePlainClient();
        var response = await client.PostAsJsonAsync("/api/criar-senha", new
        {
            email = "naocomprou@exemplo.com",
            senha = Senha,
            senhaDeNovo = Senha
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Resposta>();
        Assert.Equal(Mensagens.CompraNaoEncontrada, body!.mensagem);
        Assert.True(body.mostrarCompra);

        var config = await client.GetFromJsonAsync<Config>("/api/config");
        Assert.Equal("https://exemplo.test/comprar", config!.comprarUrl);
        var page = await client.GetStringAsync("/criar-senha.html");
        Assert.Contains("Comprar acesso", page);
    }

    [Fact]
    public async Task Primeiro_acesso_entra_no_app_e_grava_hash()
    {
        using var client = app.CreatePlainClient();
        var response = await client.PostAsJsonAsync("/api/criar-senha", new
        {
            email = "Teste@Exemplo.com",
            senha = Senha,
            senhaDeNovo = Senha
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var hash = app.Database.GetPasswordHash("teste@exemplo.com");
        Assert.False(string.IsNullOrEmpty(hash));
        Assert.DoesNotContain(Senha, hash);

        var appPage = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, appPage.StatusCode);
        var html = await appPage.Content.ReadAsStringAsync();
        Assert.Contains("Quanto você quer gastar?", html);
        Assert.Contains("id=\"sair\"", html);
        Assert.Contains("</header>", html);
        Assert.True(html.IndexOf("id=\"sair\"", StringComparison.Ordinal) < html.IndexOf("</header>", StringComparison.Ordinal));

        var original = File.ReadAllText(Path.GetFullPath(Path.Combine(AppFactory.FindServerRoot(), "..", "index.html")));
        Assert.DoesNotContain("id=\"sair\"", original);
    }

    [Fact]
    public async Task Login_com_email_e_senha_define_cookie_e_sair_encerra()
    {
        await CriarSePrecisar("teste@exemplo.com");
        using var client = app.CreatePlainClient();
        var response = await client.PostAsJsonAsync("/api/login", new { email = "TESTE@exemplo.com", senha = Senha });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cookie = string.Join(" ", response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("cnb_session", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);

        var home = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);

        var sair = await client.PostAsync("/api/sair", null);
        Assert.Equal(HttpStatusCode.NoContent, sair.StatusCode);
        var depois = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, depois.StatusCode);
    }

    [Fact]
    public async Task Senha_errada_nao_entra()
    {
        await CriarSePrecisar("teste@exemplo.com");
        using var client = app.CreatePlainClient();
        var response = await client.PostAsJsonAsync("/api/login", new { email = "teste@exemplo.com", senha = "outra-senha-123" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Resposta>();
        Assert.Equal(Mensagens.Credenciais, body!.mensagem);
    }

    [Fact]
    public async Task Limite_de_tentativas_no_login()
    {
        using var client = app.CreatePlainClient();
        for (var i = 0; i < LoginThrottle.MaxFailuresPerEmail; i++)
        {
            var attempt = await client.PostAsJsonAsync("/api/login", new { email = "forca-bruta@exemplo.com", senha = "errada-123" });
            Assert.Equal(HttpStatusCode.Unauthorized, attempt.StatusCode);
        }

        var blocked = await client.PostAsJsonAsync("/api/login", new { email = "forca-bruta@exemplo.com", senha = "errada-123" });
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        var body = await blocked.Content.ReadFromJsonAsync<Resposta>();
        Assert.Equal(Mensagens.MuitasTentativas, body!.mensagem);
    }

    [Fact]
    public async Task Senhas_diferentes_nao_criam_conta()
    {
        using var client = app.CreatePlainClient();
        var response = await client.PostAsJsonAsync("/api/criar-senha", new
        {
            email = "teste@exemplo.com",
            senha = Senha,
            senhaDeNovo = "outra-senha-123"
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<Resposta>();
        Assert.Equal(Mensagens.SenhasDiferentes, body!.mensagem);
    }

    [Fact]
    public async Task Senha_nao_aparece_nos_logs()
    {
        using var client = app.CreatePlainClient();
        await client.PostAsJsonAsync("/api/login", new { email = "teste@exemplo.com", senha = Senha });
        await client.PostAsJsonAsync("/api/criar-senha", new { email = "naocomprou@exemplo.com", senha = Senha, senhaDeNovo = Senha });
        var logs = string.Join("\n", app.Logs);
        Assert.DoesNotContain(Senha, logs);
        Assert.DoesNotContain("TEST-token-nao-logar", logs);
        Assert.DoesNotContain("segredo-de-teste", logs);
    }

    private async Task CriarSePrecisar(string email)
    {
        using var client = app.CreatePlainClient();
        var response = await client.PostAsJsonAsync("/api/criar-senha", new { email, senha = Senha, senhaDeNovo = Senha });
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            var body = await response.Content.ReadFromJsonAsync<Resposta>();
            Assert.Equal(Mensagens.JaTemSenha, body!.mensagem);
            return;
        }

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private sealed record Resposta(bool ok, string mensagem, bool mostrarCompra);
    private sealed record Config(string comprarUrl);
}

[Collection("NoParallel")]
public sealed class ProductionLoginTests(ProductionApp app) : IClassFixture<ProductionApp>
{
    [Fact]
    public async Task Fora_de_development_compra_falsa_nao_libera_e_cookie_e_secure()
    {
        using var client = app.CreatePlainClient(https: true);
        var blocked = await client.PostAsJsonAsync("/api/criar-senha", new
        {
            email = "teste@exemplo.com",
            senha = "senha-super-secreta-9",
            senhaDeNovo = "senha-super-secreta-9"
        });
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);

        app.MercadoPago.Payments["900"] = new PaymentSnapshot("900", "approved", "pessoa@exemplo.com");
        var webhook = await client.SendAsync(WebhookTests.Signed("900"));
        Assert.Equal(HttpStatusCode.OK, webhook.StatusCode);

        var created = await client.PostAsJsonAsync("/api/criar-senha", new
        {
            email = "pessoa@exemplo.com",
            senha = "senha-super-secreta-9",
            senhaDeNovo = "senha-super-secreta-9"
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var cookie = string.Join(" ", created.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);

        var home = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
    }
}
