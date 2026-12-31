// <copyright file="DpapiCredentialStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using HNMO.ClientLauncher.Core;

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
        this._filePath = string.IsNullOrWhiteSpace(filePath)
            ? Path.Combine(ServerCatalog.GetUserDataDirectory(), "creds.json")
            : filePath;
    }

    /// <summary>
    /// Saves encrypted credentials for <paramref name="serverKey"/>.
    /// </summary>
    /// <exception cref="IOException">The saved logins can't be read or written right now. They are left as they are.</exception>
    public void Save(string serverKey, string username, string password)
    {
        if (string.IsNullOrWhiteSpace(serverKey))
        {
            return;
        }

        var payload = JsonSerializer.SerializeToUtf8Bytes(new CredentialPayload(username, password));
        var encoded = Convert.ToBase64String(Protect(payload));
        this.Change(map =>
        {
            map[serverKey] = encoded;
            return true;
        });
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

        _ = this.LoadMap(out var map);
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
    /// <exception cref="IOException">The saved logins can't be read or written right now.</exception>
    public void Clear(string serverKey)
    {
        if (string.IsNullOrWhiteSpace(serverKey))
        {
            return;
        }

        this.Change(map => map.Remove(serverKey));
    }

    /// <summary>Moves logins which an older launcher saved to the keys of today. What can't be moved now stays as it is.</summary>
    /// <param name="keys">The old and the new keys.</param>
    internal void MoveKeys(IEnumerable<(string OldKey, string NewKey)> keys)
    {
        try
        {
            this.Change(map =>
            {
                var isChanged = false;
                foreach (var (oldKey, newKey) in keys)
                {
                    if (!map.ContainsKey(newKey) && map.Remove(oldKey, out var login))
                    {
                        map[newKey] = login;
                        isChanged = true;
                    }
                }

                return isChanged;
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The next start tries again. Until then the player types the password.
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

    private UserFileState LoadMap(out Dictionary<string, string> map)
    {
        var state = UserFile.ReadJson<Dictionary<string, string>>(this._filePath, options: null, out var stored);
        map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in stored ?? [])
        {
            map[key] = value;
        }

        return state;
    }

    // The other servers' logins must survive: a file which is only busy is never replaced, and a damaged one is kept as
    // a copy (its logins are encrypted for this Windows user).
    private void Change(Func<Dictionary<string, string>, bool> change)
    {
        lock (UserFile.LockFor(this._filePath))
        {
            var state = this.LoadMap(out var map);
            if (state == UserFileState.Unavailable)
            {
                throw new IOException("The saved logins are in use by another program.");
            }

            if (change(map))
            {
                UserFile.WriteJson(this._filePath, map, options: null);
            }
        }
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
