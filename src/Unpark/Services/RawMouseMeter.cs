using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Unpark.Core.Diagnostics;

namespace Unpark.Services;

/// <summary>
/// Test du taux d'interrogation de la souris : Raw Input (WM_INPUT) sur la fenêtre d'Unpark pendant quelques secondes, puis désinscription.
/// Ni crochet clavier/souris, ni pilote : la même API que les jeux, seulement quand Unpark est au premier plan.
/// Les déplacements ne sont pas gardés, seulement l'heure d'arrivée des rapports.
/// </summary>
public static class RawMouseMeter
{
    private const int WmInput = 0x00FF;
    private const uint RidInput = 0x10000003;
    private const uint RimTypeMouse = 0;
    private const uint RidevRemove = 0x00000001;

    /// <summary>Peut être appelé depuis n'importe quel fil : l'inscription et la lecture se font sur celui de la fenêtre.</summary>
    public static async Task<MousePollingResult> MeasureAsync(Window window, TimeSpan duration)
    {
        var source = await window.Dispatcher.InvokeAsync(() => (HwndSource)PresentationSource.FromVisual(window)!);
        var perDevice = new Dictionary<IntPtr, List<long>>();
        var headerSize = (uint)Marshal.SizeOf<RawInputHeader>();
        var buffer = Marshal.AllocHGlobal(64);

        IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WmInput) return IntPtr.Zero;
            var now = Stopwatch.GetTimestamp();
            var size = 64u;
            if (GetRawInputData(lParam, RidInput, buffer, ref size, headerSize) == unchecked((uint)-1)) return IntPtr.Zero;
            var header = Marshal.PtrToStructure<RawInputHeader>(buffer);
            if (header.Type != RimTypeMouse) return IntPtr.Zero;
            // RAWMOUSE : usFlags (2) + 2 octets d'alignement + boutons (4) + ulRawButtons (4), puis lLastX, lLastY.
            var x = Marshal.ReadInt32(buffer, (int)headerSize + 12);
            var y = Marshal.ReadInt32(buffer, (int)headerSize + 16);
            if (x == 0 && y == 0) return IntPtr.Zero;
            if (!perDevice.TryGetValue(header.Device, out var list)) perDevice[header.Device] = list = new List<long>(8192);
            list.Add(now);
            return IntPtr.Zero;
        }

        var device = new RawInputDevice { UsagePage = 0x01, Usage = 0x02, Flags = 0, Target = source.Handle };
        List<long> best;
        try
        {
            await window.Dispatcher.InvokeAsync(() =>
            {
                source.AddHook(Hook);
                if (!RegisterRawInputDevices([device], 1, (uint)Marshal.SizeOf<RawInputDevice>()))
                    throw new InvalidOperationException($"Windows a refusé la lecture de la souris (code {Marshal.GetLastWin32Error()})");
            }).Task;
            await Task.Delay(duration);
        }
        finally
        {
            best = await window.Dispatcher.InvokeAsync(() =>
            {
                RegisterRawInputDevices([new RawInputDevice { UsagePage = 0x01, Usage = 0x02, Flags = RidevRemove, Target = IntPtr.Zero }], 1,
                    (uint)Marshal.SizeOf<RawInputDevice>());
                source.RemoveHook(Hook);
                return perDevice.Values.OrderByDescending(l => l.Count).FirstOrDefault() ?? [];
            });
            Marshal.FreeHGlobal(buffer);
        }
        return MousePolling.Estimate(best, Stopwatch.Frequency);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type, Size;
        public IntPtr Device, WParam;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);

    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);
}
