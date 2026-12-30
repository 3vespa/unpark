using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Unpark.Core;
using Unpark.Services;

namespace Unpark.ViewModels;

/// <summary>Accueil : état administrateur, sécurité (point de restauration, tout annuler, journaux).</summary>
public sealed partial class HomeViewModel : PageViewModel
{
    private static AppServices S => AppServices.Current;

    public HomeViewModel() : base("Paramètres", "\uE713")
    {
        IsAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
        _ = LoadWindowsVersionAsync();
        BackupWarning = S.Backup.LoadWarning;
        S.StateChanged += Refresh;
        Refresh();
        _ = LoadRestorePointAsync();
    }

    public string Welcome => $"Bienvenue dans {AppInfo.Name} {AppInfo.DisplayVersion}";
    public bool IsAdmin { get; }
    public string AdminText => IsAdmin ? "Oui, l'appli tourne en administrateur." : "Non : relance l'appli (clic droit → Exécuter en tant qu'administrateur).";
    [ObservableProperty] private string _windowsVersion = "Lecture…";

    private async Task LoadWindowsVersionAsync() => WindowsVersion = await Task.Run(ReadWindowsVersion);
    public string? BackupWarning { get; }
    public bool HasBackupWarning => BackupWarning is not null;

    [ObservableProperty] private string _restorePointText = "Recherche…";

    public string VersionText => $"Version installée : {AppInfo.DisplayVersion}";

    /// <summary>v1.7.0 : « Ce qu'Unpark ne fait pas » (liste repliée par défaut).</summary>
    public string NotDoneIntro => Unpark.Core.Modes.NotDone.Intro;
    public IReadOnlyList<Unpark.Core.Modes.NotDoneItem> NotDoneItems => Unpark.Core.Modes.NotDone.Items;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NotDoneButtonText))]
    private bool _showNotDone;
    public string NotDoneButtonText => ShowNotDone ? "Masquer la liste" : $"Voir la liste ({NotDoneItems.Count})";

    [RelayCommand]
    private void ToggleNotDone() => ShowNotDone = !ShowNotDone;

    /// <summary>Mises à jour automatiques (Accueil). Décoché : aucune connexion à GitHub, rien n'est téléchargé.</summary>
    public bool AutoUpdate
    {
        get => S.Preferences.AutoUpdate;
        set
        {
            if (S.Preferences.AutoUpdate == value) return;
            S.Preferences.AutoUpdate = value;
            if (!value) UpdateBannerViewModel.Instance?.OnAutoUpdateDisabled();
            OnPropertyChanged();
        }
    }
    /// <summary>Icône près de l'horloge (v1.8.0) : désactivée par défaut. Cochée : tâche planifiée à l'ouverture de session + icône.</summary>
    public bool TrayIcon
    {
        get => S.Preferences.TrayIcon == true;
        set
        {
            if (TrayIcon == value) return;
            TrayControl.SetEnabled(value);
            OnPropertyChanged();
        }
    }

    /// <summary>Alertes de Mon PC (une par jour au plus, seulement les vrais problèmes nouveaux). Utile seulement avec l'icône.</summary>
    public bool Notifications
    {
        get => S.Preferences.Notifications;
        set
        {
            if (S.Preferences.Notifications == value) return;
            S.Preferences.Notifications = value;
            OnPropertyChanged();
        }
    }

    [ObservableProperty] private string _activeChangesText = "";

    private void Refresh()
    {
        var count = S.Backup.Entries.Count;
        ActiveChangesText = count == 0
            ? "Aucun réglage modifié par Unpark : ton PC est dans son état d'origine."
            : $"{count} réglage(s) modifié(s) par Unpark. « Tout annuler » remet l'état d'origine exact.";
        _ = LoadRestorePointAsync();
    }

    private async Task LoadRestorePointAsync()
    {
        var latest = await Task.Run(S.RestorePoints.GetLatestUtc);
        RestorePointText = latest is { } d
            ? $"Dernier point de restauration : {d.ToLocalTime():dd/MM/yyyy à HH:mm}"
            : "Aucun point de restauration trouvé (ou protection du système désactivée).";
    }

    [RelayCommand]
    private Task CreateRestorePointAsync() => SafetyFlow.CreateRestorePointAsync();

    [RelayCommand]
    private Task RevertAllAsync() => SafetyFlow.RevertAllAsync();

    [RelayCommand]
    private void OpenLogs() => OpenFolder(S.Paths.LogsDir);

    /// <summary>
    /// Ouvre une page d'Unpark (aide, Discord, site) dans le navigateur habituel, seulement sur clic. Par l'Explorateur : le navigateur
    /// ne démarre pas avec les droits administrateur d'Unpark. Seules les adresses d'Unpark sont acceptées.
    /// </summary>
    [RelayCommand]
    private static void OpenWeb(string? url)
    {
        if (url is not ("https://unpark.fr/aide" or "https://discord.unpark.fr" or "https://unpark.fr")) return;
        try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{url}\"") { UseShellExecute = false }); }
        catch (Exception e) { Dialogs.Warn($"Impossible d'ouvrir le navigateur : {e.Message}"); }
    }

    [RelayCommand]
    private void OpenBackupFolder() => OpenFolder(S.Paths.Root);

    private static void OpenFolder(string dir)
    {
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    }

    /// <summary>
    /// Nom lisible de Windows. Attention : la clé ProductName indique « Windows 10 » même sur Windows 11,
    /// on se fie donc au numéro de build (22000 et plus = Windows 11).
    /// </summary>
    private static string ReadWindowsVersion()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var build = int.TryParse(key?.GetValue("CurrentBuild") as string, out var b) ? b : Environment.OSVersion.Version.Build;
            var ubr = key?.GetValue("UBR") is int u ? $".{u}" : "";
            var display = key?.GetValue("DisplayVersion") as string ?? "";
            var name = build >= 22000 ? "Windows 11" : "Windows 10";
            return $"{name} {display} (build {build}{ubr})".Replace("  ", " ");
        }
        catch
        {
            return Environment.OSVersion.VersionString;
        }
    }
}
