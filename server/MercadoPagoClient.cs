using System.Net.Http.Headers;
using System.Text.Json;

namespace CabeNoBolso;

public sealed record PaymentSnapshot(string Id, string Status, string? PayerEmail);

public interface IMercadoPagoClient
{
    Task<PaymentSnapshot?> GetPaymentAsync(string paymentId, CancellationToken cancellationToken);
}

public sealed class MercadoPagoClient(HttpClient http, AppSecrets secrets) : IMercadoPagoClient
{
    public async Task<PaymentSnapshot?> GetPaymentAsync(string paymentId, CancellationToken cancellationToken)
    {
        if (!IsSafeId(paymentId))
            throw new ArgumentException("Identificador de pagamento inválido.", nameof(paymentId));

        if (string.IsNullOrWhiteSpace(secrets.MercadoPagoAccessToken))
            throw new InvalidOperationException("MP_ACCESS_TOKEN não configurado.");

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"https://api.mercadopago.com/v1/payments/{Uri.EscapeDataString(paymentId)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secrets.MercadoPagoAccessToken);

        using var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;
        var status = root.TryGetProperty("status", out var statusElement) ? statusElement.GetString() : null;
        string? email = null;
        if (root.TryGetProperty("payer", out var payer) && payer.ValueKind == JsonValueKind.Object
            && payer.TryGetProperty("email", out var emailElement))
        {
            email = Emails.Normalize(emailElement.GetString());
        }

        if (string.IsNullOrWhiteSpace(status))
            return null;

        return new PaymentSnapshot(paymentId, status, email);
    }

    public static bool IsSafeId(string? paymentId)
        => !string.IsNullOrEmpty(paymentId)
            && paymentId.Length <= 64
            && paymentId.All(char.IsAsciiLetterOrDigit);
}
