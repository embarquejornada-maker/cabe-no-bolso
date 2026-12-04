using System.Net;
using CabeNoBolso;

namespace CabeNoBolso.Tests;

public sealed class SignatureTests
{
    [Fact]
    public void Manifest_do_mercado_pago_e_hmac()
    {
        var manifest = MercadoPagoSignature.Manifest("99", "req-1", "1700000000");
        Assert.Equal("id:99;request-id:req-1;ts:1700000000;", manifest);
        var secret = "segredo-de-teste";
        var hash = MercadoPagoSignature.HmacHex(secret, manifest);
        Assert.True(MercadoPagoSignature.IsValid($"ts=1700000000,v1={hash}", "req-1", "99", secret));
        Assert.False(MercadoPagoSignature.IsValid($"ts=1700000000,v1={hash}", "req-1", "100", secret));
        Assert.False(MercadoPagoSignature.IsValid($"ts=1700000000,v1={hash}", "req-1", "99", ""));
    }

    [Fact]
    public void Id_alfanumerico_vai_minusculo_so_no_manifest()
    {
        Assert.Equal("id:pay99;request-id:abc;ts:1;", MercadoPagoSignature.Manifest("PAY99", "abc", "1"));
        Assert.Equal("id:123;request-id:abc;ts:1;", MercadoPagoSignature.Manifest("123", "abc", "1"));
    }
}

public sealed class MercadoPagoClientTests
{
    [Fact]
    public async Task Consulta_o_pagamento_com_o_token_e_normaliza_o_email()
    {
        var handler = new StubHandler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://api.mercadopago.com/v1/payments/123", request.RequestUri!.ToString());
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("TEST-token", request.Headers.Authorization.Parameter);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"id":123,"status":"approved","payer":{"email":"Teste@Exemplo.com"}}""", System.Text.Encoding.UTF8, "application/json")
            };
        });
        var client = new MercadoPagoClient(new HttpClient(handler), Secrets("TEST-token"));
        var payment = await client.GetPaymentAsync("123", CancellationToken.None);
        Assert.Equal("approved", payment!.Status);
        Assert.Equal("teste@exemplo.com", payment.PayerEmail);
    }

    [Fact]
    public async Task Rejeita_id_que_nao_e_so_letras_e_numeros()
    {
        var client = new MercadoPagoClient(new HttpClient(new StubHandler(_ => throw new InvalidOperationException("não devia chamar a rede"))), Secrets("TEST-token"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetPaymentAsync("../etc", CancellationToken.None));
    }

    private static AppSecrets Secrets(string token) => new(
        Path.GetTempFileName(),
        token,
        "segredo",
        "https://exemplo.test/comprar",
        new HashSet<string>(),
        false);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}

public sealed class EmailTests
{
    [Theory]
    [InlineData(" Teste@Exemplo.com ", "teste@exemplo.com")]
    [InlineData("naocomprou@exemplo.com", "naocomprou@exemplo.com")]
    [InlineData("sem-arroba", null)]
    public void Normaliza_para_minusculas(string raw, string? expected)
        => Assert.Equal(expected, Emails.Normalize(raw));
}
