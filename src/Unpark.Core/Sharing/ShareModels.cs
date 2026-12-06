using System.Text.Json.Serialization;

namespace Unpark.Core.Sharing;

// Rapport partagé (schéma 1) : SEULEMENT ces champs, tous du texte ou des nombres, jamais du HTML.
// Le Worker du site applique la même liste (worker/reports.js) et refuse tout champ inconnu.

public sealed record ShareReport(
    int Schema,
    string App,
    DateTime DiagnosedAt,
    ShareConfig Config,
    IReadOnlyList<ShareSection> Quick,
    ShareAdvanced? Advanced);

public sealed record ShareConfig(
    string? Cpu,
    int? CpuCores,
    int? CpuThreads,
    IReadOnlyList<ShareGpu> Gpus,
    ShareRam? Ram,
    IReadOnlyList<ShareDisk> Disks,
    IReadOnlyList<ShareDisplay> Displays,
    string? Windows,
    string? Board,
    ShareNetwork? Network);

public sealed record ShareGpu(string Name, string? Driver);

/// <param name="Type">« DDR4 », « DDR5 » ou null.</param>
/// <param name="DualChannel">Double canal vu par le diagnostic (null : inconnu).</param>
/// <param name="Xmp">« Active », « Inactive » ou null.</param>
public sealed record ShareRam(double TotalGb, int Modules, string? Type, int? RatedMts, int? ConfiguredMts, bool? DualChannel, string? Xmp);

public sealed record ShareDisk(string Model, string Type, double? SizeGb, string Health);

public sealed record ShareDisplay(string Name, int Width, int Height, int Hz, int MaxHz);

/// <param name="Adapter">Modèle de la carte réseau (« Realtek PCIe GbE Family Controller »), jamais le nom de la connexion.</param>
/// <param name="Kind">« Ethernet », « Wi-Fi » ou « Autre ».</param>
public sealed record ShareNetwork(string? Adapter, string Kind, int? LinkMbps, string? WifiBand);

public sealed record ShareSection(string Title, IReadOnlyList<ShareCheck> Checks);

/// <param name="Status">« green », « orange », « red » ou « info ».</param>
public sealed record ShareCheck(string Title, string Status, string Value, string? Explanation);

public sealed record ShareAdvanced(DateTime StartedAt, int DurationSeconds, bool Completed, string? StopReason, IReadOnlyList<ShareResult> Results);

/// <param name="Component">« processor », « memory », « graphics », « storage », « hardwareErrors ».</param>
/// <param name="Disturbed">Score faussé (programme en arrière-plan, SSD chaud…) : jamais compté dans les statistiques.</param>
public sealed record ShareResult(string Component, string Title, string Status, string Value, string? Explanation, double? Score, int? Method,
    bool? Disturbed = null);

/// <summary>Ce que l'utilisateur a coché. Rien n'est envoyé si aucune case n'est cochée ; « public » exige « store ».</summary>
public sealed record ShareFlags(bool Store, bool Stats, bool Public)
{
    [JsonIgnore] public bool Valid => (Store || Stats) && (!Public || Store);
}

/// <summary>Corps de l'envoi (POST https://unpark.fr/api/reports).</summary>
public sealed record ShareRequest(ShareFlags Flags, ShareReport Report);
