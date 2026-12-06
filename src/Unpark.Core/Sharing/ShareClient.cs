using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Unpark.Core.Sharing;

/// <summary>Réponse du site après un envoi.</summary>
public sealed record ShareResponse(string Id, string DeleteCode, string? Url, string? PublicUrl);

public sealed class ShareException(string message) : Exception(message);

/// <summary>
/// Envoi et suppression des rapports en ligne (https://unpark.fr/api/reports). Appelé seulement après un clic sur « Envoyer »
/// ou « Supprimer ». HTTPS uniquement, aucune redirection suivie, réponse bornée.
/// </summary>
public sealed class ShareClient : IDisposable
{
    public static readonly Uri DefaultBase = new("https://unpark.fr/");
    private const int MaxResponse = 16 * 1024;
    private readonly HttpClient _http;
    private readonly Uri _base;

    public ShareClient(string appVersion, HttpMessageHandler? handler = null, Uri? baseUri = null)
    {
        _base = baseUri ?? DefaultBase;
        if (_base.Scheme != Uri.UriSchemeHttps) throw new ArgumentException("HTTPS obligatoire", nameof(baseUri));
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Unpark", appVersion));
    }

    public async Task<ShareResponse> SendAsync(ShareRequest request, CancellationToken cancel = default)
    {
        if (!request.Flags.Valid) throw new ShareException("Coche au moins une case.");
        var body = ShareReportBuilder.ToJson(request);
        if (Encoding.UTF8.GetByteCount(body) > 256 * 1024) throw new ShareException("Rapport trop gros pour être envoyé.");
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await Send(() => _http.PostAsync(new Uri(_base, "api/reports"), content, cancel));
        var text = await ReadLimited(response, cancel);
        if (response.StatusCode != HttpStatusCode.Created) throw new ShareException(ErrorText(response.StatusCode, text));
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            string? Str(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var id = Str("id");
            var code = Str("deleteCode");
            if (id is null || code is null) throw new ShareException("Réponse du site incomplète.");
            return new(id, code, SameSite(Str("url")), SameSite(Str("publicUrl")));
        }
        catch (JsonException)
        {
            throw new ShareException("Réponse du site illisible.");
        }
    }

    /// <summary>Supprime un envoi. true : supprimé (ou déjà supprimé, par exemple après un an sans consultation).</summary>
    public async Task<bool> DeleteAsync(string id, string deleteCode, CancellationToken cancel = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri(_base, $"api/reports/{Uri.EscapeDataString(id)}"));
        request.Headers.Add("X-Delete-Code", deleteCode);
        using var response = await Send(() => _http.SendAsync(request, cancel));
        if (response.StatusCode is HttpStatusCode.NoContent or HttpStatusCode.NotFound) return true;
        var text = await ReadLimited(response, cancel);
        throw new ShareException(ErrorText(response.StatusCode, text));
    }

    /// <summary>Seuls les liens vers le site lui-même sont gardés (jamais une adresse ailleurs, même si la réponse en contenait une).</summary>
    private string? SameSite(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host == _base.Host ? u.ToString() : null;

    private static async Task<HttpResponseMessage> Send(Func<Task<HttpResponseMessage>> send)
    {
        try { return await send(); }
        catch (HttpRequestException e) { throw new ShareException($"Site injoignable ({e.Message}). Vérifie ta connexion et réessaie."); }
        catch (TaskCanceledException) { throw new ShareException("Le site ne répond pas. Réessaie dans un moment."); }
    }

    private static async Task<string> ReadLimited(HttpResponseMessage response, CancellationToken cancel)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancel);
        var buffer = new byte[MaxResponse];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(total), cancel)) > 0) total += read;
        return Encoding.UTF8.GetString(buffer, 0, total);
    }

    private static string ErrorText(HttpStatusCode status, string body)
    {
        string? message = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String)
                message = e.GetString();
        }
        catch (JsonException) { }
        return status switch
        {
            HttpStatusCode.TooManyRequests => "Trop d'envois d'affilée : réessaie dans une minute.",
            HttpStatusCode.Forbidden => "Code de suppression refusé par le site.",
            _ => $"Le site a refusé ({(int)status}{(message is null ? "" : $" : {message}")}).",
        };
    }

    public void Dispose() => _http.Dispose();
}
