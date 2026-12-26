namespace Unpark.Core.Network;

// Données réseau lues sur le PC (lecture seule). Toutes servent au Diagnostic ; les cartes et leurs propriétés servent aussi
// aux réglages réversibles (NetworkSettings).

public enum NetKind { Ethernet, Wifi, Other }

public enum WifiBand { Unknown, Ghz24, Ghz5, Ghz6 }

/// <summary>Une carte réseau (MSFT_NetAdapter).</summary>
/// <param name="Guid">Identifiant de l'interface (« {xxxxxxxx-…} »), stable d'un démarrage à l'autre.</param>
/// <param name="Up">Connectée (câble branché ou Wi-Fi associé).</param>
/// <param name="Physical">Vraie carte (ni virtuelle, ni VPN).</param>
/// <param name="LinkSpeedBps">Vitesse de liaison négociée, en bits par seconde (0 si inconnue).</param>
public sealed record NetAdapterInfo(
    string Name, string Description, string Guid, int InterfaceIndex, NetKind Kind, bool Up, bool Physical,
    long LinkSpeedBps, DateTime? DriverDate, string DriverVersion);

/// <summary>Propriété avancée d'une carte réseau (onglet « Avancé » du Gestionnaire de périphériques).</summary>
/// <param name="RegistryValue">Valeur actuelle (vide si la propriété n'a pas de valeur).</param>
/// <param name="ValidRegistryValues">Valeurs possibles, dans le même ordre que <paramref name="ValidDisplayValues"/> (vide si texte libre).</param>
public sealed record NetAdvancedProperty(
    string AdapterGuid, string AdapterName, string Keyword, string DisplayName, string DisplayValue, string RegistryValue,
    IReadOnlyList<string> ValidRegistryValues, IReadOnlyList<string> ValidDisplayValues)
{
    /// <summary>Texte affiché pour une valeur (celui du pilote), ou la valeur elle-même.</summary>
    public string DisplayFor(string registryValue)
    {
        for (var i = 0; i < ValidRegistryValues.Count && i < ValidDisplayValues.Count; i++)
            if (ValidRegistryValues[i] == registryValue) return ValidDisplayValues[i];
        return registryValue;
    }
}

/// <summary>Liaison Wi-Fi en cours (API Wi-Fi de Windows). Le nom du réseau n'est pas lu.</summary>
/// <param name="SignalPercent">Qualité du signal selon Windows (0 à 100).</param>
/// <param name="RssiDbm">Puissance reçue en dBm (ex. -55), si disponible.</param>
public sealed record WifiLink(int SignalPercent, int? RssiDbm, WifiBand Band, int Channel, int RxRateMbps);

/// <summary>Programme qui a utilisé le réseau pendant la mesure du Diagnostic.</summary>
public sealed record ProcessNetUsage(string Name, double BytesPerSecond);

/// <summary>Ping (temps d'ouverture d'une connexion) vers un centre de données ; null si injoignable.</summary>
public sealed record ServerPing(string Label, double? Ms);

/// <summary>Carte virtuelle ou VPN connectée.</summary>
/// <param name="CarriesInternet">Le trafic Internet passe par elle (VPN actif).</param>
public sealed record VirtualAdapter(string Name, string Description, bool IsVpn, bool CarriesInternet);

/// <summary>Optimisation de la distribution (mises à jour de Windows partagées entre PC).</summary>
/// <param name="PolicyMode">Valeur de la stratégie DODownloadMode, si elle existe (posée par Unpark ou par une organisation).</param>
/// <param name="SettingsMode">Valeur choisie dans Paramètres (lecture seule), si lisible.</param>
/// <param name="UploadedThisMonthBytes">Octets envoyés à d'autres PC ce mois-ci, si lisible.</param>
public sealed record DeliveryOptimizationState(int? PolicyMode, int? SettingsMode, long? UploadedThisMonthBytes);

/// <summary>Résultat du test de ping sous charge (bufferbloat).</summary>
/// <param name="IdleMs">Ping médian au repos.</param>
/// <param name="DownloadMs">Ping médian pendant un téléchargement qui sature la connexion.</param>
/// <param name="UploadMs">Ping médian pendant un envoi qui sature la connexion.</param>
/// <param name="LoadJitterMs">Gigue sous charge (pire des deux phases), calculée sur les mêmes pings ; null si trop peu de réponses.</param>
/// <param name="LoadLossPercent">Pings sans réponse sous charge, en % ; null si aucun ping envoyé.</param>
public sealed record BufferbloatResult(double IdleMs, double? DownloadMs, double? UploadMs, double DownloadMbps, double UploadMbps,
    double? LoadJitterMs = null, double? LoadLossPercent = null)
{
    /// <summary>Hausse du ping sous charge (la pire des deux), en ms.</summary>
    public double? WorstIncreaseMs
    {
        get
        {
            var worst = new[] { DownloadMs, UploadMs }.Where(v => v.HasValue).Select(v => v!.Value).DefaultIfEmpty(double.NaN).Max();
            return double.IsNaN(worst) ? null : Math.Max(0, worst - IdleMs);
        }
    }
}
