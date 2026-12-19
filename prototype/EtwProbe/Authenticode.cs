using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;

namespace EtwProbe;

internal enum SignatureState
{
    /// <summary>Firma Authenticode incrustada en el fichero y valida.</summary>
    Embedded,

    /// <summary>Valido a traves del catalogo de Windows (habitual en binarios del sistema).</summary>
    Catalog,

    /// <summary>Sin firma incrustada ni entrada en catalogo.</summary>
    Unsigned,

    /// <summary>Firma presente pero la cadena de confianza no valida.</summary>
    Invalid
}

internal readonly record struct SignatureInfo(SignatureState State, string? Signer)
{
    public string Label => State switch
    {
        SignatureState.Embedded => "firma Authenticode",
        SignatureState.Catalog => "firma de catalogo",
        SignatureState.Unsigned => "sin firma",
        _ => "FIRMA NO VALIDA"
    };
}

/// <summary>
/// Identidad criptografica del ejecutable: quien lo firma y si la firma es valida.
/// Se comprueba primero la firma incrustada y, si no hay, el catalogo de Windows.
/// Es lo que separa el chrome.exe real de Google de un chrome.exe falso en %TEMP%.
/// </summary>
internal static class Authenticode
{
    private static readonly Guid ActionGenericVerifyV2 = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");

    private const uint GenericRead = 0x80000000;
    private const uint FileShareAll = 0x7;
    private const uint OpenExisting = 3;

    private static readonly IntPtr InvalidHandleValue = new(-1);

    private const uint WtdChoiceFile = 1;
    private const uint WtdChoiceCatalog = 2;

    private const uint ErrorNoSignature = 0x800B0100; // TRUST_E_NOSIGNATURE

    public static SignatureInfo Inspect(string path)
    {
        uint embedded = VerifyEmbedded(path);
        if (embedded == 0)
            return new SignatureInfo(SignatureState.Embedded, ReadSigner(path));

        if (embedded != ErrorNoSignature)
            return new SignatureInfo(SignatureState.Invalid, ReadSigner(path));

        // Sin firma incrustada: puede estar firmado a traves del catalogo del sistema.
        bool? catalogValid = TryVerifyCatalog(path);
        return catalogValid switch
        {
            true => new SignatureInfo(SignatureState.Catalog, null),
            false => new SignatureInfo(SignatureState.Invalid, null),
            null => new SignatureInfo(SignatureState.Unsigned, null)
        };
    }

    // ---------------------------------------------------------------- incrustada

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern uint WinVerifyTrust(
        IntPtr hwnd,
        [MarshalAs(UnmanagedType.LPStruct)] Guid actionId,
        IntPtr data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WintrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WintrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSipClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pUnion;           // pFile o pCatalog segun dwUnionChoice
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    private static WintrustData NewWintrustData(uint unionChoice, IntPtr unionPtr) => new()
    {
        cbStruct = (uint)Marshal.SizeOf<WintrustData>(),
        dwUIChoice = 2,           // WTD_UI_NONE
        fdwRevocationChecks = 0,  // WTD_REVOKE_NONE
        dwUnionChoice = unionChoice,
        pUnion = unionPtr,
        dwStateAction = 0,
        dwProvFlags = 0x10        // WTD_REVOCATION_CHECK_NONE
    };

    private static uint VerifyEmbedded(string path)
    {
        IntPtr pathPtr = IntPtr.Zero;
        IntPtr fileInfoPtr = IntPtr.Zero;
        IntPtr dataPtr = IntPtr.Zero;

        try
        {
            pathPtr = Marshal.StringToHGlobalUni(path);

            var fileInfo = new WintrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WintrustFileInfo>(),
                pcwszFilePath = pathPtr
            };
            fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            WintrustData data = NewWintrustData(WtdChoiceFile, fileInfoPtr);
            dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustData>());
            Marshal.StructureToPtr(data, dataPtr, false);

            return WinVerifyTrust(IntPtr.Zero, ActionGenericVerifyV2, dataPtr);
        }
        catch
        {
            return ErrorNoSignature;
        }
        finally
        {
            if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
            if (fileInfoPtr != IntPtr.Zero) Marshal.FreeHGlobal(fileInfoPtr);
            if (pathPtr != IntPtr.Zero) Marshal.FreeHGlobal(pathPtr);
        }
    }

    // ------------------------------------------------------------------ catalogo

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string fileName, uint desiredAccess, uint shareMode, IntPtr security,
        uint creationDisposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptCATAdminAcquireContext2(
        ref IntPtr catalogAdmin, IntPtr subsystem, string? hashAlgorithm,
        IntPtr strongHashPolicy, uint flags);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern bool CryptCATAdminCalcHashFromFileHandle2(
        IntPtr catalogAdmin, IntPtr file, ref uint hashSize, byte[]? hash, uint flags);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern IntPtr CryptCATAdminEnumCatalogFromHash(
        IntPtr catalogAdmin, byte[] hash, uint hashSize, uint flags, ref IntPtr previousCatalog);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptCATCatalogInfoFromContext(
        IntPtr catalogInfo, ref CatalogInfo info, uint flags);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern bool CryptCATAdminReleaseCatalogContext(
        IntPtr catalogAdmin, IntPtr catalogInfo, uint flags);

    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern bool CryptCATAdminReleaseContext(IntPtr catalogAdmin, uint flags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CatalogInfo
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string CatalogFile;
    }

    /// <summary>Estructura de verificacion contra catalogo (WINTRUST_CATALOG_INFO).</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WintrustCatalogInfo
    {
        public uint cbStruct;
        public uint dwCatalogVersion;
        public IntPtr pcwszCatalogFilePath;
        public IntPtr pcwszMemberTag;
        public IntPtr pcwszMemberFilePath;
        public IntPtr hMemberFile;
        public IntPtr pbCalculatedFileHash;
        public uint cbCalculatedFileHash;
        public IntPtr pcCatalogContext;
        public IntPtr hCatAdmin;
    }

    /// <summary>
    /// Busca el fichero en los catalogos de Windows y valida la firma.
    /// Devuelve true (valido), false (catalogo encontrado pero firma no valida)
    /// o null (sin catalogo para ese fichero).
    /// </summary>
    private static bool? TryVerifyCatalog(string path)
    {
        IntPtr file = InvalidHandleValue;
        IntPtr catalogAdmin = IntPtr.Zero;

        try
        {
            file = CreateFileW(path, GenericRead, FileShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (file == InvalidHandleValue)
                return null;

            if (!CryptCATAdminAcquireContext2(ref catalogAdmin, IntPtr.Zero, "SHA256", IntPtr.Zero, 0))
                return null;

            uint hashSize = 0;
            CryptCATAdminCalcHashFromFileHandle2(catalogAdmin, file, ref hashSize, null, 0);
            if (hashSize == 0)
                return null;

            var hash = new byte[hashSize];
            if (!CryptCATAdminCalcHashFromFileHandle2(catalogAdmin, file, ref hashSize, hash, 0))
                return null;

            IntPtr previous = IntPtr.Zero;
            IntPtr catalogInfo = CryptCATAdminEnumCatalogFromHash(catalogAdmin, hash, hashSize, 0, ref previous);
            if (catalogInfo == IntPtr.Zero)
                return null;

            try
            {
                var info = new CatalogInfo { cbStruct = (uint)Marshal.SizeOf<CatalogInfo>() };
                if (!CryptCATCatalogInfoFromContext(catalogInfo, ref info, 0))
                    return null;

                return VerifyCatalogEntry(path, info.CatalogFile, hash, hashSize, file, catalogAdmin);
            }
            finally
            {
                CryptCATAdminReleaseCatalogContext(catalogAdmin, catalogInfo, 0);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (catalogAdmin != IntPtr.Zero) CryptCATAdminReleaseContext(catalogAdmin, 0);
            if (file != InvalidHandleValue) CloseHandle(file);
        }
    }

    private static bool VerifyCatalogEntry(
        string path, string catalogFile, byte[] hash, uint hashSize, IntPtr file, IntPtr catalogAdmin)
    {
        IntPtr catalogPtr = IntPtr.Zero;
        IntPtr tagPtr = IntPtr.Zero;
        IntPtr memberPtr = IntPtr.Zero;
        IntPtr hashPtr = IntPtr.Zero;
        IntPtr catalogInfoPtr = IntPtr.Zero;
        IntPtr dataPtr = IntPtr.Zero;

        try
        {
            catalogPtr = Marshal.StringToHGlobalUni(catalogFile);
            tagPtr = Marshal.StringToHGlobalUni(Path.GetFileName(path));
            memberPtr = Marshal.StringToHGlobalUni(path);

            hashPtr = Marshal.AllocHGlobal(hash.Length);
            Marshal.Copy(hash, 0, hashPtr, hash.Length);

            var catalogInfo = new WintrustCatalogInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WintrustCatalogInfo>(),
                dwCatalogVersion = 0,
                pcwszCatalogFilePath = catalogPtr,
                pcwszMemberTag = tagPtr,
                pcwszMemberFilePath = memberPtr,
                hMemberFile = file,
                pbCalculatedFileHash = hashPtr,
                cbCalculatedFileHash = hashSize,
                pcCatalogContext = IntPtr.Zero,
                hCatAdmin = catalogAdmin
            };
            catalogInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustCatalogInfo>());
            Marshal.StructureToPtr(catalogInfo, catalogInfoPtr, false);

            WintrustData data = NewWintrustData(WtdChoiceCatalog, catalogInfoPtr);
            dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustData>());
            Marshal.StructureToPtr(data, dataPtr, false);

            return WinVerifyTrust(IntPtr.Zero, ActionGenericVerifyV2, dataPtr) == 0;
        }
        finally
        {
            if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
            if (catalogInfoPtr != IntPtr.Zero) Marshal.FreeHGlobal(catalogInfoPtr);
            if (hashPtr != IntPtr.Zero) Marshal.FreeHGlobal(hashPtr);
            if (memberPtr != IntPtr.Zero) Marshal.FreeHGlobal(memberPtr);
            if (tagPtr != IntPtr.Zero) Marshal.FreeHGlobal(tagPtr);
            if (catalogPtr != IntPtr.Zero) Marshal.FreeHGlobal(catalogPtr);
        }
    }

    // ------------------------------------------------------------------ firmante

    private static string? ReadSigner(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // Solo se usa para leer el sujeto del certificado incrustado.
            using X509Certificate certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return ExtractName(certificate.Subject, "O")
                   ?? ExtractName(certificate.Subject, "CN")
                   ?? ExtractName(certificate.Issuer, "O");
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Extrae un atributo (O, CN, ...) del nombre distintivo X.500.</summary>
    private static string? ExtractName(string? distinguishedName, string key)
    {
        if (string.IsNullOrEmpty(distinguishedName))
            return null;

        Match match = Regex.Match(
            distinguishedName,
            $@"(?:^|,)\s*{key}\s*=\s*(?:""([^""]*)""|([^,]*))");

        if (!match.Success)
            return null;

        string value = (match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value).Trim();
        return value.Length == 0 ? null : value;
    }
}
