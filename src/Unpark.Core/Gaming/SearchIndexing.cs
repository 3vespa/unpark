using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Unpark.Core.Backup;
using Unpark.Core.Settings;

namespace Unpark.Core.Gaming;

/// <summary>Indexation de la Recherche Windows. Remplacée par une fausse version dans les tests.</summary>
public interface ISearchIndexApi
{
    /// <summary>Le dossier est-il indexé ? null si la Recherche Windows ne répond pas (service arrêté…).</summary>
    bool? IsIndexed(string folder);
    /// <summary>Ajoute une règle d'exclusion pour ce dossier (règle « utilisateur », comme dans Options d'indexation).</summary>
    void Exclude(string folder);
    /// <summary>Retire la règle ajoutée par Unpark ; si le dossier n'est alors plus indexé, il est réinclus (état d'avant).</summary>
    void RemoveExclusion(string folder);
}

/// <summary>
/// Exclut les dossiers de jeux de l'indexation de la Recherche Windows (comme « Options d'indexation → Modifier »), pour que l'indexeur
/// ne lise pas des dizaines de milliers de fichiers de jeux. Effet faible : l'indexeur se met déjà en retrait quand le PC est utilisé ;
/// utile surtout avec l'indexation « Améliorée » (tout le PC). Proposé seulement si un dossier de jeux est réellement indexé.
/// </summary>
public sealed class GameFoldersIndexingSetting(SettingContext ctx, ISearchIndexApi index, Func<IReadOnlyList<string>> gameFolders) : ISetting, IConditionalSetting
{
    public const string SettingId = "gaming.searchindex";
    private const string KeyPrefix = "text:index:";

    public string Id => SettingId;
    public string Name => "Dossiers de jeux exclus de l'indexation";
    public string Description =>
        "La Recherche Windows n'analyse plus les dossiers de tes jeux (des dizaines de milliers de fichiers). Effet faible, surtout utile si l'indexation " +
        "« Améliorée » couvre tout le PC. Les fichiers des jeux n'apparaissent simplement plus dans la recherche de Windows.";
    public bool RequiresRestart => false;

    private IReadOnlyList<string> Indexed() => gameFolders().Where(f => index.IsIndexed(f) == true).ToList();

    public string? UnavailableReason() =>
        ctx.Backup.Get(Id) is not null || Indexed().Count > 0 ? null : "Aucun dossier de jeux n'est indexé par la Recherche Windows : rien à faire.";

    public bool IsApplied() => Indexed().Count == 0;

    public void Apply()
    {
        var folders = Indexed();
        // 1. Sauvegarde de chaque dossier (écrite sur disque) AVANT toute modification.
        foreach (var f in folders) ctx.Backup.RecordOriginal(Id, Name, KeyPrefix + f, BackupValue.OfText("indexé"));
        // 2. Exclusion.
        foreach (var f in folders)
        {
            index.Exclude(f);
            ctx.Log.Info($"[{Name}] {f} : indexé → exclu de l'indexation");
        }
    }

    public void Revert()
    {
        var entry = ctx.Backup.Get(Id);
        if (entry is null)
        {
            ctx.Log.Info($"[{Name}] rien à annuler (aucune sauvegarde)");
            return;
        }
        foreach (var key in entry.Originals.Keys.Where(k => k.StartsWith(KeyPrefix, StringComparison.Ordinal)))
        {
            var folder = key[KeyPrefix.Length..];
            index.RemoveExclusion(folder);
            ctx.Log.Info($"[{Name}] {folder} : de nouveau indexé (comme avant)");
        }
        ctx.Backup.RemoveEntry(Id);
    }
}

/// <summary>
/// Recherche Windows par son API COM documentée (CSearchManager → catalogue « SystemIndex » → ISearchCrawlScopeManager),
/// la même que les Options d'indexation. Chaque modification est validée par SaveAll.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsSearchIndexApi : ISearchIndexApi
{
    private const int FfIndexComplexUrls = 1;

    /// <summary>Adresse d'un dossier pour l'indexeur : « file:///D:\SteamLibrary\ ».</summary>
    public static string Url(string folder) => "file:///" + folder.Replace('/', '\\').TrimEnd('\\') + "\\";

    public bool? IsIndexed(string folder)
    {
        try { return Use(scope => scope.IncludedInCrawlScope(Url(folder), out var included) == 0 ? included : (bool?)null); }
        catch { return null; }
    }

    public void Exclude(string folder) => Use(scope =>
    {
        // overrideChildren = false : les règles déjà posées sur des sous-dossiers ne sont jamais effacées (annulation exacte).
        Check(scope.AddUserScopeRule(Url(folder), false, false, FfIndexComplexUrls), "exclusion");
        Check(scope.SaveAll(), "enregistrement");
        return true;
    });

    public void RemoveExclusion(string folder) => Use(scope =>
    {
        var url = Url(folder);
        scope.RemoveScopeRule(url); // absente : rien à retirer
        // Le dossier était indexé avant : s'il ne l'est plus (il l'était par sa propre règle), on la remet.
        if (scope.IncludedInCrawlScope(url, out var included) == 0 && !included)
            Check(scope.AddUserScopeRule(url, true, false, FfIndexComplexUrls), "réinclusion");
        Check(scope.SaveAll(), "enregistrement");
        return true;
    });

    private static void Check(int hr, string what)
    {
        if (hr < 0) throw new InvalidOperationException($"La Recherche Windows a refusé l'{what} (code 0x{hr:X8}).");
    }

    private static T Use<T>(Func<ISearchCrawlScopeManager, T> work)
    {
        object? manager = null, catalog = null, scope = null;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("7D096C5F-AC08-4F1F-BEB7-5C22C517CE39"), throwOnError: true)!; // CSearchManager
            manager = Activator.CreateInstance(type)!;
            Check(((ISearchManager)manager).GetCatalog("SystemIndex", out catalog), "ouverture du catalogue");
            Check(((ISearchCatalogManager)catalog!).GetCrawlScopeManager(out scope), "ouverture des règles");
            return work((ISearchCrawlScopeManager)scope!);
        }
        finally
        {
            foreach (var o in new[] { scope, catalog, manager })
                if (o is not null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
        }
    }

    // Interfaces de searchapi.h, dans l'ordre exact de leur table de méthodes (métadonnées Windows). Les méthodes non utilisées
    // gardent seulement leur place.

    [ComImport, Guid("AB310581-AC80-11D1-8DF3-00C04FB6EF69"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISearchManager
    {
        [PreserveSig] int GetIndexerVersionStr(out IntPtr version);
        [PreserveSig] int GetIndexerVersion(out uint major, out uint minor);
        [PreserveSig] int GetParameter([MarshalAs(UnmanagedType.LPWStr)] string name, out IntPtr value);
        [PreserveSig] int SetParameter([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr value);
        [PreserveSig] int get_ProxyName(out IntPtr name);
        [PreserveSig] int get_BypassList(out IntPtr list);
        [PreserveSig] int SetProxy(int access, int localByPassProxy, uint portNumber, IntPtr proxyName, IntPtr byPassList);
        [PreserveSig] int GetCatalog([MarshalAs(UnmanagedType.LPWStr)] string catalog, [MarshalAs(UnmanagedType.IUnknown)] out object catalogManager);
    }

    [ComImport, Guid("AB310581-AC80-11D1-8DF3-00C04FB6EF50"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISearchCatalogManager
    {
        [PreserveSig] int get_Name(out IntPtr name);
        [PreserveSig] int GetParameter(IntPtr name, out IntPtr value);
        [PreserveSig] int SetParameter(IntPtr name, IntPtr value);
        [PreserveSig] int GetCatalogStatus(out int status, out int pausedReason);
        [PreserveSig] int Reset();
        [PreserveSig] int Reindex();
        [PreserveSig] int ReindexMatchingURLs(IntPtr pattern);
        [PreserveSig] int ReindexSearchRoot(IntPtr rootUrl);
        [PreserveSig] int put_ConnectTimeout(uint seconds);
        [PreserveSig] int get_ConnectTimeout(out uint seconds);
        [PreserveSig] int put_DataTimeout(uint seconds);
        [PreserveSig] int get_DataTimeout(out uint seconds);
        [PreserveSig] int NumberOfItems(out int count);
        [PreserveSig] int NumberOfItemsToIndex(out int incremental, out int notification, out int high);
        [PreserveSig] int URLBeingIndexed(out IntPtr url);
        [PreserveSig] int GetURLIndexingState(IntPtr url, out uint state);
        [PreserveSig] int GetPersistentItemsChangedSink(out IntPtr sink);
        [PreserveSig] int RegisterViewForNotification(IntPtr view, IntPtr changedSink, out uint cookie);
        [PreserveSig] int GetItemsChangedSink(IntPtr notify, IntPtr riid, out IntPtr ppv, out IntPtr guidCatalogResetSignature, out IntPtr guidCheckPointSignature, out uint lastCheckPointNumber);
        [PreserveSig] int UnregisterViewForNotification(uint cookie);
        [PreserveSig] int SetExtensionClusion(IntPtr extension, int exclude);
        [PreserveSig] int EnumerateExcludedExtensions(out IntPtr extensions);
        [PreserveSig] int GetQueryHelper(out IntPtr queryHelper);
        [PreserveSig] int put_DiacriticSensitivity(int sensitive);
        [PreserveSig] int get_DiacriticSensitivity(out int sensitive);
        [PreserveSig] int GetCrawlScopeManager([MarshalAs(UnmanagedType.IUnknown)] out object crawlScopeManager);
    }

    [ComImport, Guid("AB310581-AC80-11D1-8DF3-00C04FB6EF55"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISearchCrawlScopeManager
    {
        [PreserveSig] int AddDefaultScopeRule(IntPtr url, int include, uint followFlags);
        [PreserveSig] int AddRoot(IntPtr searchRoot);
        [PreserveSig] int RemoveRoot(IntPtr url);
        [PreserveSig] int EnumerateRoots(out IntPtr roots);
        [PreserveSig] int AddHierarchicalScope(IntPtr url, int include, int isDefault, int overrideChildren);
        [PreserveSig] int AddUserScopeRule([MarshalAs(UnmanagedType.LPWStr)] string url, [MarshalAs(UnmanagedType.Bool)] bool include,
            [MarshalAs(UnmanagedType.Bool)] bool overrideChildren, int followFlags);
        [PreserveSig] int RemoveScopeRule([MarshalAs(UnmanagedType.LPWStr)] string rule);
        [PreserveSig] int EnumerateScopeRules(out IntPtr rules);
        [PreserveSig] int HasParentScopeRule(IntPtr url, out int has);
        [PreserveSig] int HasChildScopeRule(IntPtr url, out int has);
        [PreserveSig] int IncludedInCrawlScope([MarshalAs(UnmanagedType.LPWStr)] string url, [MarshalAs(UnmanagedType.Bool)] out bool included);
        [PreserveSig] int IncludedInCrawlScopeEx(IntPtr url, out int included, out int reason);
        [PreserveSig] int RevertToDefaultScopes();
        [PreserveSig] int SaveAll();
    }
}
