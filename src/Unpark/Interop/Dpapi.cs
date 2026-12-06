using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Unpark.Core.Sharing;

namespace Unpark.Interop;

/// <summary>
/// Chiffrement des codes de suppression avec le compte Windows de l'utilisateur (DPAPI, CryptProtectData) : le fichier
/// rapports-en-ligne.json copié sur un autre PC ou un autre compte ne donne pas les codes.
/// </summary>
public sealed class Dpapi : ISecretProtector
{
    private static readonly byte[] Entropy = "Unpark rapports en ligne v1"u8.ToArray();
    private const int UiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob input, string? description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    public string Protect(string secret) => Convert.ToBase64String(Run(Encoding.UTF8.GetBytes(secret), protect: true));

    public string Unprotect(string protectedSecret) => Encoding.UTF8.GetString(Run(Convert.FromBase64String(protectedSecret), protect: false));

    private static byte[] Run(byte[] data, bool protect)
    {
        var input = GCHandle.Alloc(data, GCHandleType.Pinned);
        var entropy = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        try
        {
            var inBlob = new Blob { Size = data.Length, Data = input.AddrOfPinnedObject() };
            var entropyBlob = new Blob { Size = Entropy.Length, Data = entropy.AddrOfPinnedObject() };
            var ok = protect
                ? CryptProtectData(ref inBlob, "Unpark", ref entropyBlob, IntPtr.Zero, IntPtr.Zero, UiForbidden, out var output)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, UiForbidden, out output);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally
            {
                LocalFree(output.Data);
            }
        }
        finally
        {
            input.Free();
            entropy.Free();
        }
    }
}
