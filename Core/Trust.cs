using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace iMorphUpdater;

/// <summary>Authenticode-Prüfung (WinVerifyTrust) für die neue iMorph.dll, ohne sie auszuführen.</summary>
public static class Trust
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, IntPtr data);

    private static Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    /// <summary>0 = Signatur gültig und vertrauenswürdig; sonst der HRESULT von WinVerifyTrust.</summary>
    public static int Verify(string path)
    {
        IntPtr pFile = IntPtr.Zero, pData = IntPtr.Zero;
        try
        {
            var fi = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                pcwszFilePath = path,
            };
            pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(fi, pFile, false);

            var wd = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2,            // WTD_UI_NONE
                fdwRevocationChecks = 0,   // WTD_REVOKE_NONE (funktioniert auch offline)
                dwUnionChoice = 1,         // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 0,         // WTD_STATEACTION_IGNORE
                dwProvFlags = 0x10,        // WTD_REVOCATION_CHECK_NONE
            };
            pData = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_DATA>());
            Marshal.StructureToPtr(wd, pData, false);

            int rc = WinVerifyTrust(IntPtr.Zero, ref GenericVerifyV2, pData);
            return rc;
        }
        catch (Exception ex)
        {
            Log.Error("Signaturprüfung nicht möglich", ex);
            return unchecked((int)0x80004005);
        }
        finally
        {
            if (pFile != IntPtr.Zero) { Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile); Marshal.FreeHGlobal(pFile); }
            if (pData != IntPtr.Zero) Marshal.FreeHGlobal(pData);
        }
    }

    /// <summary>Subject des Signaturzertifikats oder null, wenn die Datei nicht signiert ist.</summary>
    public static string? Signer(string path)
    {
#pragma warning disable SYSLIB0057 // kein Ersatz für signierte Dateien vorhanden; Zertifikat wird nur gelesen
        try { return X509Certificate.CreateFromSignedFile(path).Subject; }
#pragma warning restore SYSLIB0057
        catch { return null; }
    }
}
