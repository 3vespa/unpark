using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Unpark.Core.Bilan;
using Unpark.Core.Diagnostics.Latency;
using Unpark.Core.Tray;

namespace Unpark.Services;

/// <summary>
/// v1.8.0 : icône près de l'horloge (zone de notification), OPTIONNELLE. Fonction de Windows (Shell_NotifyIcon), sans bibliothèque d'un tiers.
/// Clic : « Avant de jouer ». Clic droit : Avant de jouer, Ouvrir Mon PC, Quitter. Une fois par jour (au plus), Mon PC est relu en
/// LECTURE SEULE ; si un vrai problème vient d'apparaître, une notification de Windows le dit (désactivable). La vérification est remise à
/// plus tard si un jeu est ouvert (seulement d'après le NOM des processus : aucun processus n'est ouvert). Aucune session de traces en fond.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    public static TrayIcon? Current { get; private set; }

    private static AppServices S => AppServices.Current;
    private const int CallbackMessage = 0x8000 + 1; // WM_APP + 1
    private const int IconId = 1;
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(30);

    private readonly HwndSource _window;
    private readonly int _taskbarCreated;
    private readonly IntPtr _icon;
    private readonly DispatcherTimer _timer;
    private IReadOnlyCollection<string>? _libraryExes;
    private bool _checking;
    private bool _hiddenTipShown;

    private TrayIcon()
    {
        _window = new HwndSource(new HwndSourceParameters("Unpark.Tray") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000) }); // WS_POPUP, invisible
        _window.AddHook(WndProc);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        // Unpark tourne en administrateur : sans ces deux autorisations, Windows bloque les messages de l'Explorateur (clics sur l'icône,
        // redémarrage de la barre des tâches), qui tourne avec moins de droits (UIPI). ChangeWindowMessageFilterEx, documentée.
        ChangeWindowMessageFilterEx(_window.Handle, CallbackMessage, MsgfltAllow, IntPtr.Zero);
        ChangeWindowMessageFilterEx(_window.Handle, _taskbarCreated, MsgfltAllow, IntPtr.Zero);
        var exe = Environment.ProcessPath ?? "";
        var small = new IntPtr[1];
        _icon = ExtractIconEx(exe, 0, null, small, 1) > 0 ? small[0] : IntPtr.Zero;
        Add();
        _timer = new DispatcherTimer { Interval = FirstCheck };
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = CheckEvery;
            await DailyCheckAsync();
        };
        _timer.Start();
    }

    /// <summary>Affiche l'icône (une seule fois par processus).</summary>
    public static void Start()
    {
        if (Current is not null) return;
        try
        {
            Current = new TrayIcon();
            S.Log.Info("Icône près de l'horloge : affichée");
        }
        catch (Exception e)
        {
            S.Log.Error("Icône près de l'horloge : impossible de l'afficher", e);
        }
    }

    // ---------- Mémoire (v1.8.0) ----------

    /// <summary>
    /// La fenêtre vient d'être détruite. Quand Unpark est inactif, un seul passage complet du ramasse-miettes de .NET libère la
    /// fenêtre et ses pages (objets devenus inutiles), puis la mémoire est notée dans le journal une minute plus tard.
    /// Ce n'est pas un « vidage » de la mémoire (EmptyWorkingSet) : rien de ce qui sert encore n'est poussé vers le disque.
    /// </summary>
    public void AfterUiReleased()
    {
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            LogMemoryLater("1 min après la fermeture de la fenêtre");
        });
    }

    /// <summary>Note la mémoire d'Unpark dans le journal après une minute (le temps que Windows et .NET rendent la mémoire libérée).</summary>
    public static void LogMemoryLater(string when)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        timer.Tick += (_, _) => { timer.Stop(); LogMemory(when); };
        timer.Start();
    }

    /// <summary>Mémoire de son propre processus uniquement (jamais celle d'un autre programme).</summary>
    public static void LogMemory(string when)
    {
        try
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            S.Log.Info(MemoryText.Line(when, me.PrivateMemorySize64, me.WorkingSet64, GC.GetTotalMemory(false)));
        }
        catch (Exception e)
        {
            S.Log.Error("Mesure de la mémoire", e);
        }
    }

    /// <summary>Retire l'icône (préférence décochée, ou fermeture d'Unpark).</summary>
    public static void Stop()
    {
        Current?.Dispose();
        Current = null;
    }

    /// <summary>La fenêtre vient d'être cachée par la croix : la première fois, une bulle explique qu'Unpark reste près de l'horloge.</summary>
    public void NoteHidden()
    {
        if (_hiddenTipShown || S.Preferences.TrayHintShown) return;
        _hiddenTipShown = true;
        S.Preferences.TrayHintShown = true;
        Balloon("Unpark reste près de l'horloge", "Clic : Avant de jouer. Clic droit → Quitter pour fermer Unpark.", quiet: true);
    }

    // ---------- Vérification du jour ----------

    private async Task DailyCheckAsync()
    {
        if (_checking || !S.Preferences.Notifications) return;
        var state = S.Preferences.NotifyState;
        if (!MyPcNotify.CheckDue(state, DateTime.UtcNow)) return;
        _checking = true;
        try
        {
            // Jeu ouvert : on remet à plus tard (noms des processus seulement, comme le Test de latence).
            var game = await Task.Run(() =>
            {
                _libraryExes ??= RunningGames.ScanLibraries(S.Registry, TimeSpan.FromSeconds(3));
                var processes = Process.GetProcesses();
                try { return RunningGames.Match(processes.Select(p => p.ProcessName), _libraryExes); }
                finally { foreach (var p in processes) p.Dispose(); }
            });
            if (game.Count > 0)
            {
                S.Log.Info($"Vérification du jour remise à plus tard : jeu ouvert ({string.Join(", ", game)})");
                return;
            }
            var checks = await MyPcScan.RunAsync(S);
            var decision = MyPcNotify.Decide(checks, state, DateTime.UtcNow);
            S.Preferences.NotifyState = decision.State;
            S.Log.Info("Vérification du jour (lecture seule) : " + (decision.Message is { } m ? $"notification « {m} »" : "rien de nouveau"));
            if (decision.Message is { } message) Balloon("Unpark : Mon PC", message, quiet: false, openMyPc: true);
        }
        catch (Exception e)
        {
            S.Log.Error("Vérification du jour impossible", e);
        }
        finally { _checking = false; }
    }

    // ---------- Icône et menu ----------

    private bool _balloonOpensMyPc;

    private void Balloon(string title, string text, bool quiet, bool openMyPc = false)
    {
        _balloonOpensMyPc = openMyPc;
        var data = Data(NifInfo);
        data.szInfoTitle = title;
        data.szInfo = text;
        data.dwInfoFlags = NiifInfo | (quiet ? NiifNoSound : 0) | NiifRespectQuietTime;
        Shell_NotifyIcon(NimModify, ref data);
    }

    private void Add()
    {
        var data = Data(NifMessage | NifIcon | NifTip | NifShowTip); // version 4 : l'info-bulle demande NIF_SHOWTIP
        Shell_NotifyIcon(NimAdd, ref data);
        data.uVersionOrTimeout = NotifyIconVersion4;
        Shell_NotifyIcon(NimSetVersion, ref data);
    }

    private NotifyIconData Data(int flags) => new()
    {
        cbSize = Marshal.SizeOf<NotifyIconData>(),
        hWnd = _window.Handle,
        uID = IconId,
        uFlags = flags,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = "Unpark — Avant de jouer en un clic",
        szInfo = "",
        szInfoTitle = "",
    };

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == _taskbarCreated)
        {
            Add(); // l'Explorateur a redémarré : l'icône doit être remise
            return IntPtr.Zero;
        }
        if (msg != CallbackMessage) return IntPtr.Zero;
        switch (lParam.ToInt32() & 0xFFFF) // version 4 : l'événement est dans le mot de poids faible
        {
            // Version 4 : un clic envoie aussi WM_LBUTTONUP, et un clic droit WM_RBUTTONUP ; on ne réagit qu'une fois, à NIN_SELECT et WM_CONTEXTMENU.
            case 0x0400: // NIN_SELECT (clic)
            case 0x0401: // NIN_KEYSELECT (clavier)
                App.ShowPage(typeof(ViewModels.BeforeGamingViewModel));
                break;
            case 0x007B: // WM_CONTEXTMENU (clic droit ou touche Menu)
                ShowMenu();
                break;
            case 0x0405: // NIN_BALLOONUSERCLICK
                if (_balloonOpensMyPc) App.ShowPage(typeof(ViewModels.MyPcViewModel));
                break;
        }
        handled = true;
        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        SetForegroundWindow(_window.Handle); // sinon le menu ne se ferme pas en cliquant ailleurs
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        MenuItem Item(string text, Action action)
        {
            var item = new MenuItem { Header = text };
            item.Click += (_, _) => action();
            return item;
        }
        menu.Items.Add(Item("Avant de jouer", () => App.ShowPage(typeof(ViewModels.BeforeGamingViewModel))));
        menu.Items.Add(Item("Ouvrir Mon PC", () => App.ShowPage(typeof(ViewModels.MyPcViewModel))));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Quitter Unpark", App.Quit));
        menu.IsOpen = true;
    }

    public void Dispose()
    {
        _timer.Stop();
        var data = Data(0);
        Shell_NotifyIcon(NimDelete, ref data);
        if (_icon != IntPtr.Zero) DestroyIcon(_icon);
        _window.Dispose();
    }

    // ---------- Windows (Shell_NotifyIconW, documentée) ----------

    private const int NimAdd = 0, NimModify = 1, NimDelete = 2, NimSetVersion = 4;
    private const int NifMessage = 0x1, NifIcon = 0x2, NifTip = 0x4, NifInfo = 0x10, NifShowTip = 0x80;
    private const uint MsgfltAllow = 1;
    private const int NiifInfo = 0x1, NiifNoSound = 0x10, NiifRespectQuietTime = 0x80;
    private const int NotifyIconVersion4 = 4;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersionOrTimeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, uint count);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, int message, uint action, IntPtr changeFilterStruct);
}
