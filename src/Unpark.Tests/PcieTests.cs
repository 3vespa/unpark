using Unpark.Core.Diagnostics;

namespace Unpark.Tests;

/// <summary>Liaison PCIe comparée au maximum réel de la carte (et pas à x16, ni au maximum annoncé par nvidia-smi).</summary>
public class PcieTests
{
    /// <param name="gen">Génération actuelle.</param><param name="sysMax">Génération possible avec ce PC (nvidia-smi pcie.link.gen.max).</param>
    private static DiagCheck Check(string name, int gen, int sysMax, int width, int smiWidthMax, int? gpuMax = null) =>
        DiagnosticAnalyzer.Pcie("", name, new NvidiaData(45, gen, sysMax, width, smiWidthMax, 8192, gpuMax))!;

    [Theory]
    [InlineData("NVIDIA GeForce RTX 5060", 8, 5)]
    [InlineData("NVIDIA GeForce RTX 5060 Ti", 8, 5)]
    [InlineData("NVIDIA GeForce RTX 5050", 8, 5)]
    [InlineData("NVIDIA GeForce RTX 4060", 8, 4)]
    [InlineData("NVIDIA GeForce RTX 4060 Ti", 8, 4)]
    [InlineData("NVIDIA GeForce RTX 3050", 8, 4)]
    [InlineData("NVIDIA GeForce RTX 5070", 16, 5)]
    [InlineData("NVIDIA GeForce RTX 5070 Ti", 16, 5)]
    [InlineData("NVIDIA GeForce RTX 4070 SUPER", 16, 4)]
    [InlineData("NVIDIA GeForce RTX 3060", 16, 4)]
    [InlineData("NVIDIA GeForce RTX 2060", 16, 3)]
    [InlineData("NVIDIA GeForce GTX 1660 SUPER", 16, 3)]
    [InlineData("NVIDIA GeForce GTX 1060 6GB", 16, 3)]
    public void Fiche_technique_des_cartes_de_bureau(string name, int width, int gen) =>
        Assert.Equal(new PcieSpec(width, gen), GpuPcie.For(name));

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4060 Laptop GPU")] // portable : lignes choisies par le fabricant du PC
    [InlineData("NVIDIA GeForce RTX 3070 Max-Q")]
    [InlineData("NVIDIA GeForce GTX 1630")]
    [InlineData("NVIDIA GeForce GT 1030")]
    [InlineData("AMD Radeon RX 7600")]
    [InlineData("NVIDIA GeForce RTX 6070")] // future génération : pas d'affirmation
    public void Cartes_inconnues_aucune_affirmation(string name) => Assert.Null(GpuPcie.For(name));

    [Fact]
    public void RTX_5060_en_x8_n_est_plus_signalee_meme_si_nvidia_smi_annonce_x16()
    {
        var c = Check("NVIDIA GeForce RTX 5060", gen: 5, sysMax: 5, width: 8, smiWidthMax: 16);
        Assert.Equal(DiagStatus.Green, c.Status);
        Assert.Equal("PCIe 5.0 x8 (maximum de la carte : PCIe 5.0 x8)", c.Value);
        Assert.Contains("maximum de cette carte, tout est normal", c.Explanation);
        Assert.DoesNotContain("au lieu de", c.Value);
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4060")]
    [InlineData("NVIDIA GeForce RTX 4060 Ti")]
    [InlineData("NVIDIA GeForce RTX 5060 Ti")]
    public void Cartes_x8_en_x8_au_repos_simple_information(string name)
    {
        var c = Check(name, gen: 1, sysMax: GpuPcie.For(name)!.MaxGen, width: 8, smiWidthMax: 16);
        Assert.Equal(DiagStatus.Info, c.Status); // seulement « vitesse réduite au repos »
        Assert.Contains("au repos", c.Explanation);
        Assert.DoesNotContain("supporte x", c.Explanation);
    }

    [Fact]
    public void Carte_x8_dans_un_port_x4_signalee_meme_si_nvidia_smi_annonce_x4_maximum()
    {
        var c = Check("NVIDIA GeForce RTX 4060", gen: 4, sysMax: 4, width: 4, smiWidthMax: 4);
        Assert.Equal(DiagStatus.Orange, c.Status);
        Assert.Contains("x4 alors qu'elle supporte x8", c.Explanation);
    }

    [Fact]
    public void Carte_x16_en_x8_toujours_signalee()
    {
        var c = Check("NVIDIA GeForce RTX 3070", gen: 4, sysMax: 4, width: 8, smiWidthMax: 16);
        Assert.Equal(DiagStatus.Orange, c.Status);
        Assert.Contains("x8 alors qu'elle supporte x16", c.Explanation);
    }

    [Fact]
    public void Generation_carte_x8_limitee_par_la_carte_mere_avertissement()
    {
        // RTX 5060 Ti (PCIe 5.0 x8) sur une carte mère PCIe 4.0 : nvidia-smi pcie.link.gen.max = 4, gpumax = 5.
        var c = Check("NVIDIA GeForce RTX 5060 Ti", gen: 4, sysMax: 4, width: 8, smiWidthMax: 8, gpuMax: 5);
        Assert.Equal(DiagStatus.Orange, c.Status);
        Assert.Contains("limitée à PCIe 4.0 alors que la carte supporte PCIe 5.0", c.Explanation);
        Assert.Contains("moitié de la bande passante", c.Explanation);
        // Même chose sans gpumax (pilote ancien) : la fiche de la carte sert de secours.
        Assert.Equal(DiagStatus.Orange, Check("NVIDIA GeForce RTX 4060", gen: 3, sysMax: 3, width: 8, smiWidthMax: 8).Status);
    }

    [Fact]
    public void Generation_carte_x16_limitee_simple_information()
    {
        var c = Check("NVIDIA GeForce RTX 4070", gen: 3, sysMax: 3, width: 16, smiWidthMax: 16, gpuMax: 4);
        Assert.Equal(DiagStatus.Info, c.Status);
        Assert.Contains("impact est faible", c.Explanation);
    }

    [Fact]
    public void Pleine_capacite_vert()
    {
        var c = Check("NVIDIA GeForce RTX 4070", gen: 4, sysMax: 4, width: 16, smiWidthMax: 16, gpuMax: 4);
        Assert.Equal(DiagStatus.Green, c.Status);
        Assert.Equal("Liaison PCIe à pleine capacité.", c.Explanation);
    }

    [Fact]
    public void Carte_inconnue_x8_sur_x16_annonce_information_pas_avertissement()
    {
        var c = Check("NVIDIA GeForce RTX 4060 Laptop GPU", gen: 4, sysMax: 4, width: 8, smiWidthMax: 16);
        Assert.Equal(DiagStatus.Info, c.Status);
        Assert.Contains("Beaucoup de cartes récentes n'ont que 8 lignes", c.Explanation);
    }

    [Fact]
    public void Lecture_de_la_generation_maximale_de_la_carte()
    {
        Assert.Equal(5, DiagnosticParsers.ParseNvidiaInt("5\r\n"));
        Assert.Null(DiagnosticParsers.ParseNvidiaInt("[N/A]"));
        Assert.Null(DiagnosticParsers.ParseNvidiaInt("Field \"pcie.link.gen.gpumax\" is not a valid field to query."));
        Assert.Null(DiagnosticParsers.ParseNvidiaInt(""));
    }
}
