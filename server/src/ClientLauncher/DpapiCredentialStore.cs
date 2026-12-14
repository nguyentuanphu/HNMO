// <copyright file="DpapiCredentialStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

/// <summary>
/// Stores optional per-server "Remember me" credentials encrypted with Windows DPAPI (current user scope).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiCredentialStore
{
    private const uint CryptProtectUiForbidden = 0x1;
    private readonly string _filePath;

    /// <summary>
    /// Initializes a new instance of the <see cref="DpapiCredentialStore"/> class.
    /// </summary>
    /// <param name="filePath">Optional storage path override (defaults to <c>%LocalAppData%\HNMO\creds.json</c>).</param>
    public DpapiCredentialStore(string? filePath = null)
    {
        this._filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HNMO",
            "creds.json");
    }

    /// <summary>
    /// Saves encrypted credentials for <paramref name="serverKey"/>.
    /// </summary>
    public void Save(string serverKey, string username, string password)
    {
        if (string.IsNullOrWhiteSpace(serverKey))
        {
            return;
        }

        var map = this.LoadMap();
        var payload = JsonSerializer.SerializeToUtf8Bytes(new CredentialPayload(username, password));
        var protectedBytes = Protect(payload);
        map[serverKey] = Convert.ToBase64String(protectedBytes);
        this.SaveMap(map);
    }

    /// <summary>
    /// Loads and decrypts saved credentials for <paramref name="serverKey"/>.
    /// </summary>
    public bool TryLoad(string serverKey, out string username, out string password)
    {
        username = string.Empty;
        password = string.Empty;
        if (string.IsNullOrWhiteSpace(serverKey))
        {
            return false;
        }

        var map = this.LoadMap();
        if (!map.TryGetValue(serverKey, out var encoded) || string.IsNullOrWhiteSpace(encoded))
        {
            return false;
        }

        try
        {
            var raw = Convert.FromBase64String(encoded);
            var plain = Unprotect(raw);
            var payload = JsonSerializer.Deserialize<CredentialPayload>(plain);
            if (payload is null)
            {
                return false;
            }

            username = payload.Username ?? string.Empty;
            password = payload.Password ?? string.Empty;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Removes saved credentials for <paramref name="serverKey"/>.
    /// </summary>
    public void Clear(string serverKey)
    {
        if (string.IsNullOrWhiteSpace(serverKey))
        {
            return;
        }

        var map = this.LoadMap();
        if (map.Remove(serverKey))
        {
            this.SaveMap(map);
        }
    }

    private static byte[] Protect(byte[] plain)
    {
        var inBlob = default(DataBlob);
        var outBlob = default(DataBlob);
        var handle = GCHandle.Alloc(plain, GCHandleType.Pinned);
        try
        {
            inBlob.CbData = plain.Length;
            inBlob.PbData = handle.AddrOfPinnedObject();
            if (!CryptProtectData(ref inBlob, "HNMO", nint.Zero, nint.Zero, nint.Zero, CryptProtectUiForbidden, ref outBlob))
            {
                throw new InvalidOperationException($"CryptProtectData failed ({Marshal.GetLastWin32Error()}).");
            }

            var result = new byte[outBlob.CbData];
            Marshal.Copy(outBlob.PbData, result, 0, outBlob.CbData);
            return result;
        }
        finally
        {
            handle.Free();
            if (outBlob.PbData != nint.Zero)
            {
                LocalFree(outBlob.PbData);
            }
        }
    }

    private static byte[] Unprotect(byte[] cipher)
    {
        var inBlob = default(DataBlob);
        var outBlob = default(DataBlob);
        var handle = GCHandle.Alloc(cipher, GCHandleType.Pinned);
        try
        {
            inBlob.CbData = cipher.Length;
            inBlob.PbData = handle.AddrOfPinnedObject();
            if (!CryptUnprotectData(ref inBlob, nint.Zero, nint.Zero, nint.Zero, nint.Zero, CryptProtectUiForbidden, ref outBlob))
            {
                throw new InvalidOperationException($"CryptUnprotectData failed ({Marshal.GetLastWin32Error()}).");
            }

            var result = new byte[outBlob.CbData];
            Marshal.Copy(outBlob.PbData, result, 0, outBlob.CbData);
            return result;
        }
        finally
        {
            handle.Free();
            if (outBlob.PbData != nint.Zero)
            {
                LocalFree(outBlob.PbData);
            }
        }
    }

    private Dictionary<string, string> LoadMap()
    {
        try
        {
            if (!File.Exists(this._filePath))
            {
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            var json = File.ReadAllText(this._filePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                   ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveMap(Dictionary<string, string> map)
    {
        var dir = Path.GetDirectoryName(this._filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(map);
        File.WriteAllText(this._filePath, json, Encoding.UTF8);
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        ref DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        nint ppszDataDescr,
        nint pOptionalEntropy,
        nint pvReserved,
        nint pPromptStruct,
        uint dwFlags,
        ref DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint LocalFree(nint hMem);

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int CbData;
        public nint PbData;
    }

    private sealed record CredentialPayload(string? Username, string? Password);
}
