using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Unpark.Core.Network;

/// <summary>
/// Mesures de latence du Diagnostic, lancées seulement quand l'utilisateur le demande :
/// - ping vers des centres de données européens où tournent les serveurs de nombreux jeux (temps d'ouverture d'une connexion,
///   car beaucoup de serveurs ne répondent pas au ping classique) ;
/// - test de ping sous charge (bufferbloat) : ping au repos, puis pendant un téléchargement et un envoi qui saturent la connexion.
/// Rien n'est envoyé d'autre que ces mesures : aucune donnée sur le PC ou sur l'utilisateur.
/// </summary>
public static class NetworkLatency
{
    /// <summary>Centres de données Amazon Web Services en Europe (adresses publiques de leurs points de test).</summary>
    public static IReadOnlyList<(string Label, string Host)> GameRegions { get; } =
    [
        ("Paris", "dynamodb.eu-west-3.amazonaws.com"),
        ("Francfort", "dynamodb.eu-central-1.amazonaws.com"),
        ("Londres", "dynamodb.eu-west-2.amazonaws.com"),
        ("Madrid", "dynamodb.eu-south-2.amazonaws.com"),
        ("Stockholm", "dynamodb.eu-north-1.amazonaws.com"),
    ];

    public const string PingTarget = "1.1.1.1";
    public const string LoadServer = "https://speed.cloudflare.com";

    /// <summary>Ping de chaque région : meilleur de 3 ouvertures de connexion (nom résolu avant, pour ne pas compter le DNS).</summary>
    public static IReadOnlyList<ServerPing> PingGameRegions(CancellationToken cancel = default) =>
        GameRegions.Select(r => new ServerPing(r.Label, ConnectTime(r.Host, 443, cancel))).ToList();

    private static double? ConnectTime(string host, int port, CancellationToken cancel)
    {
        try
        {
            var address = Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            if (address is null) return null;
            double? best = null;
            for (var i = 0; i < 3 && !cancel.IsCancellationRequested; i++)
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                var watch = Stopwatch.StartNew();
                try
                {
                    socket.ConnectAsync(new IPEndPoint(address, port), timeout.Token).AsTask().Wait(timeout.Token);
                    var ms = watch.Elapsed.TotalMilliseconds;
                    best = best is null ? ms : Math.Min(best.Value, ms);
                }
                catch { /* essai suivant */ }
            }
            return best;
        }
        catch
        {
            return null;
        }
    }

    // ---------- Série pour le Test de latence ----------

    /// <summary>
    /// Une ouverture de connexion par seconde vers un serveur, pendant <paramref name="duration"/> (nom résolu une fois avant) :
    /// moyenne, gigue et pertes. Une connexion sans réponse en 1 s compte comme perdue.
    /// </summary>
    public static Unpark.Core.Diagnostics.Latency.RegionSeries Series(string label, string host, TimeSpan duration, CancellationToken cancel = default)
    {
        IPAddress? address;
        try { address = Dns.GetHostAddresses(host).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork); }
        catch { address = null; }
        if (address is null) return new(label, 0, 0, null, null);
        var samples = new List<double>();
        var sent = 0;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < duration && !cancel.IsCancellationRequested)
        {
            var started = clock.Elapsed;
            sent++;
            using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true })
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(1));
                var watch = Stopwatch.StartNew();
                try
                {
                    socket.ConnectAsync(new IPEndPoint(address, 443), timeout.Token).AsTask().Wait(timeout.Token);
                    samples.Add(watch.Elapsed.TotalMilliseconds);
                }
                catch { /* perdue */ }
            }
            var wait = TimeSpan.FromSeconds(1) - (clock.Elapsed - started);
            if (wait > TimeSpan.Zero) cancel.WaitHandle.WaitOne(wait);
        }
        var (avg, jitter) = Unpark.Core.Diagnostics.Latency.LatencyRules.Stats(samples);
        return new(label, sent, samples.Count, avg, jitter);
    }

    // ---------- Ping sous charge (bufferbloat) ----------

    private static readonly TimeSpan IdlePhase = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan LoadPhase = TimeSpan.FromSeconds(8);
    /// <summary>Les premières mesures sous charge sont ignorées : la connexion met un instant à se remplir.</summary>
    private static readonly TimeSpan RampUp = TimeSpan.FromSeconds(1.5);
    private const int Streams = 4;

    /// <summary>Avertissement affiché avant le test, à confirmer.</summary>
    public const string DataWarning =
        "Ce test télécharge puis envoie beaucoup de données pour remplir ta connexion : jusqu'à 1 à 2 Go sur une fibre rapide, " +
        "plusieurs centaines de Mo en 4G ou 5G. Ne le lance pas avec un forfait limité ni avec le partage de connexion de ton téléphone.";

    /// <summary>Raison de refuser le test (connexion marquée comme limitée par Windows), ou null s'il peut se lancer.</summary>
    public static string? MeteredBlockReason(bool? metered) => metered == true
        ? "Ta connexion est marquée comme limitée dans Windows (forfait mobile, « connexion limitée ») : le test de ping sous charge est bloqué " +
          "pour ne pas consommer ton forfait. Pour le lancer, utilise une connexion illimitée (box), ou retire l'option « Connexion limitée » " +
          "dans Paramètres → Réseau et Internet si elle est cochée par erreur."
        : null;

    /// <summary>
    /// Environ 25 secondes : ping au repos (4 s), puis pendant un téléchargement (8 s) et pendant un envoi (8 s), en 4 connexions
    /// vers le serveur de test de débit de Cloudflare. Peut transférer de 1 à 2 Go sur une fibre rapide.
    /// Refusé si Windows marque la connexion comme limitée (<paramref name="metered"/>), vérifié ici aussi.
    /// </summary>
    public static async Task<BufferbloatResult> RunBufferbloatAsync(string userAgentVersion, bool? metered, IProgress<string>? progress, CancellationToken cancel = default)
    {
        if (MeteredBlockReason(metered) is { } blocked) throw new InvalidOperationException(blocked);
        var target = IPAddress.Parse(PingTarget);
        using var http = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = Streams * 2, AutomaticDecompression = DecompressionMethods.None })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Unpark-Diagnostic", userAgentVersion));

        progress?.Report("Ping au repos (4 s)…");
        var idle = Median((await PingDuringAsync(target, IdlePhase, TimeSpan.Zero, cancel)).Pings)
                   ?? throw new InvalidOperationException($"{PingTarget} ne répond pas au ping : test impossible.");

        progress?.Report("Ping pendant un téléchargement (8 s)…");
        var (downPings, downSent, downBytes) = await UnderLoadAsync(target, ct => DownloadAsync(http, ct), cancel);
        progress?.Report("Ping pendant un envoi (8 s)…");
        var (upPings, upSent, upBytes) = await UnderLoadAsync(target, ct => UploadAsync(http, ct), cancel);
        if (downBytes == 0 && upBytes == 0)
            throw new InvalidOperationException("Le serveur de test ne répond pas : test impossible pour l'instant.");

        static double Mbps(long bytes) => bytes * 8 / LoadPhase.TotalSeconds / 1_000_000;
        var (jitter, loss) = LoadQuality([(downPings, downSent), (upPings, upSent)]);
        return new BufferbloatResult(idle, Median(downPings), Median(upPings), Mbps(downBytes), Mbps(upBytes), jitter, loss);
    }

    /// <summary>Lance la charge sur 4 connexions pendant 8 s et mesure le ping en même temps.</summary>
    private static async Task<(List<double> Pings, int Sent, long Bytes)> UnderLoadAsync(IPAddress target, Func<CancellationToken, Task<long>> worker, CancellationToken cancel)
    {
        using var phase = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        phase.CancelAfter(LoadPhase);
        var workers = Enumerable.Range(0, Streams).Select(_ => Task.Run(() => worker(phase.Token))).ToList();
        var (pings, sent) = await PingDuringAsync(target, LoadPhase, RampUp, cancel);
        phase.Cancel();
        long total = 0;
        foreach (var w in workers)
        {
            try { total += await w; }
            catch { /* connexion coupée : on garde ce qui a été compté */ }
        }
        cancel.ThrowIfCancellationRequested();
        return (pings, sent, total);
    }

    private static async Task<long> DownloadAsync(HttpClient http, CancellationToken cancel)
    {
        long total = 0;
        var buffer = new byte[64 * 1024];
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                using var response = await http.GetAsync($"{LoadServer}/__down?bytes=50000000", HttpCompletionOption.ResponseHeadersRead, cancel);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(cancel);
                int read;
                while ((read = await stream.ReadAsync(buffer, cancel)) > 0) total += read;
            }
        }
        catch (OperationCanceledException) { }
        catch (HttpRequestException) when (total > 0) { }
        catch (IOException) when (total > 0) { }
        return total;
    }

    private static async Task<long> UploadAsync(HttpClient http, CancellationToken cancel)
    {
        long total = 0;
        try
        {
            while (!cancel.IsCancellationRequested)
            {
                using var content = new CountingContent(10_000_000, n => Interlocked.Add(ref total, n));
                using var response = await http.PostAsync($"{LoadServer}/__up", content, cancel);
            }
        }
        catch (OperationCanceledException) { }
        catch (HttpRequestException) when (Interlocked.Read(ref total) > 0) { }
        catch (IOException) when (Interlocked.Read(ref total) > 0) { }
        return Interlocked.Read(ref total);
    }

    /// <summary>Corps d'envoi de taille fixe (des zéros), qui compte les octets réellement écrits.</summary>
    private sealed class CountingContent(long length, Action<int> written) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, default);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancel)
        {
            var buffer = new byte[64 * 1024];
            for (var left = length; left > 0;)
            {
                var n = (int)Math.Min(buffer.Length, left);
                await stream.WriteAsync(buffer.AsMemory(0, n), cancel);
                written(n);
                left -= n;
            }
        }

        protected override bool TryComputeLength(out long l)
        {
            l = length;
            return true;
        }
    }

    /// <summary>Ping toutes les 250 ms pendant <paramref name="duration"/>, en ignorant les mesures avant <paramref name="skip"/>.</summary>
    private static async Task<(List<double> Pings, int Sent)> PingDuringAsync(IPAddress target, TimeSpan duration, TimeSpan skip, CancellationToken cancel)
    {
        using var ping = new Ping();
        var results = new List<double>();
        var sent = 0;
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < duration)
        {
            cancel.ThrowIfCancellationRequested();
            var started = watch.Elapsed;
            try
            {
                if (started >= skip) sent++;
                var reply = await ping.SendPingAsync(target, TimeSpan.FromSeconds(1), cancellationToken: cancel);
                if (reply.Status == IPStatus.Success && started >= skip) results.Add(reply.RoundtripTime);
            }
            catch (PingException) { } // compté comme perdu
            var wait = TimeSpan.FromMilliseconds(250) - (watch.Elapsed - started);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, cancel);
        }
        return (results, sent);
    }

    /// <summary>
    /// Gigue et pertes sous charge, calculées sur les pings déjà faits pendant le téléchargement et l'envoi (aucune requête en plus) :
    /// gigue = la pire des deux phases (écart moyen entre deux pings consécutifs), pertes = pings sans réponse sur l'ensemble.
    /// </summary>
    public static (double? JitterMs, double? LossPercent) LoadQuality(IReadOnlyList<(List<double> Pings, int Sent)> phases)
    {
        var sent = phases.Sum(p => p.Sent);
        if (sent == 0) return (null, null);
        var received = phases.Sum(p => Math.Min(p.Pings.Count, p.Sent));
        var jitters = phases.Where(p => p.Pings.Count >= 2).Select(p => Unpark.Core.Diagnostics.Latency.LatencyRules.Stats(p.Pings).Jitter!.Value).ToList();
        return (jitters.Count > 0 ? jitters.Max() : null, 100.0 * (sent - received) / sent);
    }

    /// <summary>Médiane (insensible aux quelques valeurs extrêmes), ou null si aucune mesure.</summary>
    public static double? Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return null;
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }
}
