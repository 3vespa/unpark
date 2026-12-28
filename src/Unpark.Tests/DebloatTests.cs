using Unpark.Core.Debloat;

namespace Unpark.Tests;

/// <summary>Fausse liste d'applis (lecture seule depuis la v1.7.0 : Unpark ne désinstalle plus rien).</summary>
public sealed class FakeAppx : IAppxApi
{
    public List<AppxPackageInfo> Packages { get; } = [];

    public IReadOnlyList<AppxPackageInfo> ListForCurrentUser() => Packages.ToList();

    public FakeAppx Add(string name, string display = "", bool framework = false, bool system = false)
    {
        Packages.Add(new AppxPackageInfo(name, name + "_8wekyb3d8bbwe", name + "_1.0.0.0_x64__8wekyb3d8bbwe", display, framework, false, system));
        return this;
    }
}

/// <summary>v1.7.0 : applis retirées par une ancienne version (historique en lecture seule, lien vers le Store, aucune réinstallation automatique).</summary>
public class RemovedAppsTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly MemoryLog _log = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Historique_relu_avec_le_lien_du_Store_et_fichier_absent_ou_illisible_sans_planter()
    {
        var file = Path.Combine(_dir.Path, "debloat.json");
        Assert.Empty(new RemovedAppsHistory(_log, file).History());
        File.WriteAllText(file, """[{"Name":"Microsoft.BingWeather","FamilyName":"Microsoft.BingWeather_8wekyb3d8bbwe","DisplayName":"Météo","RemovedUtc":"2026-12-10T18:00:00Z"}]""");
        var app = Assert.Single(new RemovedAppsHistory(_log, file).History());
        Assert.Equal("Météo", app.DisplayName);
        Assert.Equal("ms-windows-store://pdp/?PFN=Microsoft.BingWeather_8wekyb3d8bbwe", app.StoreUrl);
        File.WriteAllText(file, "{pas du json");
        Assert.Empty(new RemovedAppsHistory(_log, file).History());
    }

    [Fact]
    public void Le_lien_du_Store_ouvre_seulement_une_page()
    {
        var app = new RemovedApp("A", "Nom avec espace&x=1", "A", DateTime.UtcNow);
        Assert.Equal("ms-windows-store://pdp/?PFN=Nom%20avec%20espace%26x%3D1", app.StoreUrl);
        Assert.Contains("ne les réinstalle pas à ta place", Unpark.Core.Modes.RetiredSettings.RemovedAppsExplanation);
    }
}
