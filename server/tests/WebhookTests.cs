using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using CabeNoBolso;

namespace CabeNoBolso.Tests;

[Collection("NoParallel")]
public sealed class WebhookTests(DevelopmentApp app) : IClassFixture<DevelopmentApp>
{
    [Fact]
    public async Task Assinatura_invalida_nao_consulta_o_pagamento()
    {
        app.MercadoPago.Payments["123"] = new PaymentSnapshot("123", "approved", "pessoa@exemplo.com");
        using var client = app.CreatePlainClient();
        var request = Signed("123");
        request.Headers.Remove("x-signature");
        request.Headers.TryAddWithoutValidation("x-signature", "ts=1700000000,v1=0000");
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("123", app.MercadoPago.Requested);
        Assert.Null(app.Database.FindPurchase("123"));
    }

    [Fact]
    public async Task Aprovado_grava_email_minusculo_e_e_idempotente()
    {
        app.MercadoPago.Payments["555"] = new PaymentSnapshot("555", "approved", "Compra@Exemplo.com");
        using var client = app.CreatePlainClient();
        var first = await client.SendAsync(Signed("555"));
        var second = await client.SendAsync(Signed("555"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var row = app.Database.FindPurchase("555");
        Assert.NotNull(row);
        Assert.Equal("compra@exemplo.com", row!.Email);
        Assert.Equal("approved", row.Status);
        Assert.Equal(1, app.Database.CountPurchases(paymentId: "555"));
    }

    [Fact]
    public async Task Id_com_letra_entra_minusculo_na_assinatura()
    {
        app.MercadoPago.Payments["AbC12"] = new PaymentSnapshot("AbC12", "approved", "pessoa@exemplo.com");
        using var client = app.CreatePlainClient();
        var response = await client.SendAsync(Signed("AbC12", manifestId: "abc12"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("approved", app.Database.FindPurchase("AbC12")!.Status);
    }

    [Fact]
    public async Task Reembolso_e_chargeback_bloqueiam_o_acesso()
    {
        app.MercadoPago.Payments["777"] = new PaymentSnapshot("777", "approved", "reembolso@exemplo.com");
        app.MercadoPago.Payments["778"] = new PaymentSnapshot("778", "approved", "charge@exemplo.com");
        using var client = app.CreatePlainClient();
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Signed("777"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Signed("778"))).StatusCode);

        const string senha = "senha-super-secreta-9";
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/criar-senha", new
        {
            email = "reembolso@exemplo.com",
            senha,
            senhaDeNovo = senha
        })).StatusCode);
        var home = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);

        app.MercadoPago.Payments["777"] = new PaymentSnapshot("777", "refunded", "reembolso@exemplo.com");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Signed("777"))).StatusCode);
        Assert.Equal("refunded", app.Database.FindPurchase("777")!.Status);
        Assert.Equal(1, app.Database.CountPurchases("777"));

        var kicked = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, kicked.StatusCode);
        Assert.Contains("aviso=inativo", kicked.Headers.Location?.OriginalString);

        using var again = app.CreatePlainClient();
        var login = await again.PostAsJsonAsync("/api/login", new { email = "reembolso@exemplo.com", senha });
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        var body = await login.Content.ReadFromJsonAsync<Resposta>();
        Assert.Equal(Mensagens.CompraInativa, body!.mensagem);

        app.MercadoPago.Payments["778"] = new PaymentSnapshot("778", "charged_back", "charge@exemplo.com");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Signed("778"))).StatusCode);
        Assert.Equal("charged_back", app.Database.FindPurchase("778")!.Status);
        using var chargeClient = app.CreatePlainClient();
        var chargeLogin = await chargeClient.PostAsJsonAsync("/api/criar-senha", new
        {
            email = "charge@exemplo.com",
            senha,
            senhaDeNovo = senha
        });
        Assert.Equal(HttpStatusCode.Forbidden, chargeLogin.StatusCode);
    }

    [Fact]
    public async Task Outro_tipo_de_aviso_nao_grava_compra()
    {
        using var client = app.CreatePlainClient();
        var request = Signed("321");
        request.RequestUri = new Uri("/api/mercadopago/webhook?data.id=321&type=merchant_order", UriKind.Relative);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("321", app.MercadoPago.Requested);
        Assert.Null(app.Database.FindPurchase("321"));
    }

    [Fact]
    public async Task Falha_na_api_devolve_500_para_o_mercado_pago_tentar_de_novo()
    {
        app.MercadoPago.Error = new HttpRequestException("falha");
        try
        {
            using var client = app.CreatePlainClient();
            var response = await client.SendAsync(Signed("404"));
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Null(app.Database.FindPurchase("404"));
        }
        finally
        {
            app.MercadoPago.Error = null;
        }
    }

    public static HttpRequestMessage Signed(string paymentId, string? manifestId = null, string secret = "segredo-de-teste")
    {
        const string requestId = "req-teste";
        const string ts = "1700000000";
        var manifest = $"id:{manifestId ?? paymentId};request-id:{requestId};ts:{ts};";
        var hash = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(manifest))).ToLowerInvariant();
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/mercadopago/webhook?data.id={Uri.EscapeDataString(paymentId)}&type=payment");
        request.Headers.TryAddWithoutValidation("x-signature", $"ts={ts},v1={hash}");
        request.Headers.TryAddWithoutValidation("x-request-id", requestId);
        request.Content = JsonContent.Create(new { type = "payment", data = new { id = paymentId } });
        return request;
    }

    private sealed record Resposta(bool ok, string mensagem, bool mostrarCompra);
}

[Collection("NoParallel")]
public sealed class SecretlessWebhookTests(SecretlessApp app) : IClassFixture<SecretlessApp>
{
    [Fact]
    public async Task Sem_segredo_o_webhook_nao_grava()
    {
        app.MercadoPago.Payments["1"] = new PaymentSnapshot("1", "approved", "pessoa@exemplo.com");
        using var client = app.CreatePlainClient();
        var response = await client.SendAsync(WebhookTests.Signed("1"));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(app.MercadoPago.Requested);
    }
}
