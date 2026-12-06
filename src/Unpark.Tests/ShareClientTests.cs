using System.Net;
using System.Text;
using Unpark.Core.Sharing;

namespace Unpark.Tests;

/// <summary>Envoi / suppression (faux site) et liste locale « Mes rapports en ligne ».</summary>
public class ShareClientTests
{
    private sealed class FakeSite(Func<HttpRequestMessage, string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Calls { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add((request, body));
            return answer(request, body);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static ShareReport Report() => new(1, "1.4.0", new DateTime(2026, 12, 6, 15, 0, 0, DateTimeKind.Utc),
        new ShareConfig("AMD Ryzen 5 5500", 6, 12, [], null, [], [], null, null, null), [], null);

    [Fact]
    public async Task Envoi_rend_le_lien_et_le_code_et_ignore_les_liens_hors_du_site()
    {
        var site = new FakeSite((_, _) => Json(HttpStatusCode.Created,
            """{"id":"AAAAAAAAAAAAAAAAAAAAAA","deleteCode":"BBBBBBBBBBBBBBBBBBBBBB","url":"https://unpark.fr/r/AAAAAAAAAAAAAAAAAAAAAA","publicUrl":"https://evil.example/p/x"}"""));
        using var client = new ShareClient("1.4.0", site);
        var r = await client.SendAsync(new(new(true, false, true), Report()));
        Assert.Equal("https://unpark.fr/r/AAAAAAAAAAAAAAAAAAAAAA", r.Url);
        Assert.Null(r.PublicUrl);
        Assert.Equal("BBBBBBBBBBBBBBBBBBBBBB", r.DeleteCode);
        var (request, body) = Assert.Single(site.Calls);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://unpark.fr/api/reports", request.RequestUri!.ToString());
        Assert.Contains("\"flags\":{\"store\":true,\"stats\":false,\"public\":true}", body);
    }

    [Fact]
    public async Task Rien_n_est_envoye_sans_case_cochee()
    {
        var site = new FakeSite((_, _) => throw new InvalidOperationException("ne doit pas être appelé"));
        using var client = new ShareClient("1.4.0", site);
        await Assert.ThrowsAsync<ShareException>(() => client.SendAsync(new(new(false, false, false), Report())));
        await Assert.ThrowsAsync<ShareException>(() => client.SendAsync(new(new(false, true, true), Report())));
        Assert.Empty(site.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, "Trop d'envois")]
    [InlineData(HttpStatusCode.BadRequest, "champ inconnu")]
    public async Task Refus_du_site_explique(HttpStatusCode status, string expected)
    {
        using var client = new ShareClient("1.4.0", new FakeSite((_, _) => Json(status, """{"error":"config : champ inconnu « x »"}""")));
        var e = await Assert.ThrowsAsync<ShareException>(() => client.SendAsync(new(new(true, false, false), Report())));
        Assert.Contains(expected, e.Message);
    }

    [Fact]
    public async Task Suppression_avec_le_code_et_deja_supprime_accepte()
    {
        var site = new FakeSite((req, _) => new HttpResponseMessage(req.Headers.GetValues("X-Delete-Code").Single() == "BON" ? HttpStatusCode.NoContent : HttpStatusCode.Forbidden));
        using var client = new ShareClient("1.4.0", site);
        Assert.True(await client.DeleteAsync("AAAAAAAAAAAAAAAAAAAAAA", "BON"));
        Assert.Equal(HttpMethod.Delete, site.Calls[0].Request.Method);
        await Assert.ThrowsAsync<ShareException>(() => client.DeleteAsync("AAAAAAAAAAAAAAAAAAAAAA", "FAUX"));
        using var gone = new ShareClient("1.4.0", new FakeSite((_, _) => new HttpResponseMessage(HttpStatusCode.NotFound)));
        Assert.True(await gone.DeleteAsync("AAAAAAAAAAAAAAAAAAAAAA", "BON"));
    }

    [Fact]
    public void Https_obligatoire() => Assert.Throws<ArgumentException>(() => new ShareClient("1.4.0", baseUri: new Uri("http://unpark.fr/")));

    private sealed class Reverse : ISecretProtector
    {
        public string Protect(string s) => "chiffré:" + new string(s.Reverse().ToArray());
        public string Unprotect(string s) => new(s["chiffré:".Length..].Reverse().ToArray());
    }

    [Fact]
    public void Liste_locale_code_chiffre_du_plus_recent_au_plus_ancien()
    {
        var dir = Path.Combine(Path.GetTempPath(), "unpark-share-" + Guid.NewGuid().ToString("N"));
        try
        {
            var file = Path.Combine(dir, "rapports-en-ligne.json");
            var store = new SharedReportsStore(file, new Reverse(), new MemoryLog());
            store.Add(new("ID1", "CODE-SECRET-1", "https://unpark.fr/r/ID1", null), new(true, false, false), "Ryzen 5 5500", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
            store.Add(new("ID2", "CODE-SECRET-2", null, null), new(false, true, false), "Ryzen 5 5500", new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
            Assert.DoesNotContain("CODE-SECRET", File.ReadAllText(file));
            var list = new SharedReportsStore(file, new Reverse(), new MemoryLog()).Load();
            Assert.Equal(["ID2", "ID1"], list.Select(r => r.Id));
            Assert.Equal("CODE-SECRET-1", store.DeleteCode(list[1]));
            store.Remove("ID1");
            Assert.Equal("ID2", Assert.Single(store.Load()).Id);
            File.WriteAllText(file, "{pas du json");
            Assert.Empty(store.Load());
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
