using System.Runtime.CompilerServices;
using Unpark.Core.Updates;

namespace Unpark.Tests;

/// <summary>
/// Vraies signatures produites par scripts/sign-update.sh avec la clé privée d'Unpark : celle de la v0.13.0 (publiée)
/// et celle de la v0.14.0. Elles doivent être acceptées par le code actuel (.NET 10, BouncyCastle 2.7.0), et toute
/// modification doit être refusée. Le code de mise à jour est inchangé depuis la v0.13.0 : une v0.13.0 installée
/// vérifie la v0.14.0 exactement de la même façon.
/// </summary>
public class RealSignatureTests
{
    private static string Sig(string name, [CallerFilePath] string file = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(file)!, "Fixtures", "signatures", name));

    [Theory]
    [InlineData("Unpark-v0.13.0.exe.sig", "0.13.0", "a922312690de302e5a68e9bb56bcbf225130a70ea623af0f6defb4379c4ebabf")]
    [InlineData("Unpark-v0.14.0.exe.sig", "0.14.0", null)]
    public void Signature_reelle_acceptee(string name, string version, string? sha)
    {
        var manifest = UpdateManifest.ParseAndVerify(Sig(name), UpdateKeys.PublicKey);
        Assert.Equal(version, manifest.Version);
        Assert.Equal($"Unpark-v{version}.exe", manifest.FileName);
        if (sha is not null) Assert.Equal(sha, manifest.Sha256);
    }

    [Fact]
    public void Signature_reelle_modifiee_refusee()
    {
        var text = Sig("Unpark-v0.14.0.exe.sig");
        var tampered = text.Replace("version: 0.14.0", "version: 0.15.0").Replace("file: Unpark-v0.14.0.exe", "file: Unpark-v0.15.0.exe");
        Assert.Throws<UpdateRejectedException>(() => UpdateManifest.ParseAndVerify(tampered, UpdateKeys.PublicKey));
        var size = System.Text.RegularExpressions.Regex.Replace(text, @"size: (\d+)", m => $"size: {long.Parse(m.Groups[1].Value) + 1}");
        Assert.Throws<UpdateRejectedException>(() => UpdateManifest.ParseAndVerify(size, UpdateKeys.PublicKey));
    }
}
