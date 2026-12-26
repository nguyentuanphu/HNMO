// <copyright file="PairedDeviceStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;

namespace HNMO.Web;

/// <summary>
/// Role granted to a paired management device, ordered least to most privileged (matching <c>ApiKeyRole</c>).
/// </summary>
internal enum ControlDeviceRole
{
    Viewer = 1,
    Operator = 2,
    Administrator = 3,
}

/// <summary>One line of the paired device file. Read and written with <see cref="BridgeJsonContext"/>, so release builds keep its names.</summary>
internal sealed class PairedDeviceRecord
{
    public string DeviceId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Role { get; set; } = nameof(ControlDeviceRole.Viewer);

    public string TokenHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; set; }

    public DateTimeOffset? LastUsedUtc { get; set; }

    public DateTimeOffset? RevokedUtc { get; set; }

    /// <summary>Gets or sets the name of the device that made the pairing code; empty for this computer or an older entry.</summary>
    public string PairedBy { get; set; } = string.Empty;
}

/// <summary>Safe metadata returned when listing paired devices (never contains token hashes).</summary>
internal sealed record PairedDeviceView(
    string DeviceId,
    string Name,
    string Role,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? LastUsedUtc,
    DateTimeOffset? RevokedUtc,
    string PairedBy = "");

/// <summary>One-time payload returned when redeeming a pairing code.</summary>
internal sealed record PairedDeviceIssued(
    string DeviceId,
    string Name,
    string Role,
    string Token,
    DateTimeOffset CreatedUtc);

/// <summary>Result of starting a short-lived device pairing code.</summary>
internal sealed record PairingStartResult(
    string Code,
    string Role,
    DateTimeOffset ExpiresUtc);

/// <summary>Result of authenticating a bearer device token.</summary>
internal sealed record AuthenticatedControlDevice(
    string DeviceId,
    string Name,
    string Role,
    ControlDeviceRole ParsedRole);

/// <summary>Outcome status of a pairing code redemption attempt.</summary>
internal enum PairingRedeemStatus
{
    Ok,
    InvalidCode,
    Expired,
    RateLimited,
    InvalidName,
}

/// <summary>Result of redeeming a pairing code.</summary>
internal sealed record PairingRedeemResult(
    PairingRedeemStatus Status,
    PairedDeviceIssued? Device = null);

/// <summary>
/// Persists per-device paired management keys (<c>save/paired-devices.json</c>, excluded from backups and protected
/// with owner + SYSTEM / <c>0600</c> permissions) and manages short-lived, single-use in-memory pairing codes.
/// </summary>
internal sealed class PairedDeviceStore
{
    public const int MaxDeviceNameLength = 64;
    public const int MaxPendingPairings = 8;
    public const int MaxRedeemAttemptsPerWindow = 10;
    public static readonly TimeSpan DefaultPairingTtl = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan RedeemRateLimitWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LastUsedWriteInterval = TimeSpan.FromSeconds(60);
    private static readonly char[] PairingAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789".ToCharArray();

    private readonly string _filePath;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private readonly List<PendingPairing> _pending = [];
    private readonly Dictionary<string, Queue<DateTimeOffset>> _redeemAttempts = new(StringComparer.OrdinalIgnoreCase);

    private readonly Func<bool>? _isRemoteControlAllowed;

    /// <summary>Initializes a new instance of the <see cref="PairedDeviceStore"/> class.</summary>
    /// <param name="filePath">The file with the paired devices.</param>
    /// <param name="timeProvider">The clock (tests).</param>
    /// <param name="isRemoteControlAllowed">Whether this host may be managed from other devices; without it, always.</param>
    public PairedDeviceStore(string filePath, TimeProvider? timeProvider = null, Func<bool>? isRemoteControlAllowed = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        this._filePath = Path.GetFullPath(filePath);
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._isRemoteControlAllowed = isRemoteControlAllowed;
    }

    /// <summary>
    /// Gets a value indicating whether this host may be managed from other devices. While it may not, the paired devices
    /// stay in the list and work again as soon as it may.
    /// </summary>
    public bool IsRemoteControlAllowed => this._isRemoteControlAllowed?.Invoke() ?? true;

    /// <summary>Gets the name of a role. Not <c>ToString()</c>: release builds rename the members of the enum.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The name, or an empty text without a role.</returns>
    public static string RoleName(ControlDeviceRole? role) => role switch
    {
        ControlDeviceRole.Viewer => nameof(ControlDeviceRole.Viewer),
        ControlDeviceRole.Operator => nameof(ControlDeviceRole.Operator),
        ControlDeviceRole.Administrator => nameof(ControlDeviceRole.Administrator),
        _ => string.Empty,
    };

    public static bool TryParseRole(string? raw, out ControlDeviceRole role, out string canonicalName)
    {
        var normalized = (raw ?? string.Empty).Trim();
        if (string.Equals(normalized, nameof(ControlDeviceRole.Viewer), StringComparison.OrdinalIgnoreCase))
        {
            role = ControlDeviceRole.Viewer;
            canonicalName = nameof(ControlDeviceRole.Viewer);
            return true;
        }

        if (string.Equals(normalized, nameof(ControlDeviceRole.Operator), StringComparison.OrdinalIgnoreCase))
        {
            role = ControlDeviceRole.Operator;
            canonicalName = nameof(ControlDeviceRole.Operator);
            return true;
        }

        if (string.Equals(normalized, nameof(ControlDeviceRole.Administrator), StringComparison.OrdinalIgnoreCase))
        {
            role = ControlDeviceRole.Administrator;
            canonicalName = nameof(ControlDeviceRole.Administrator);
            return true;
        }

        role = default;
        canonicalName = string.Empty;
        return false;
    }

    public PairingStartResult StartPairing(string roleName, TimeSpan? ttl = null) => this.TryStartPairing(roleName, ttl, issuer: null)!;

    /// <summary>Makes a one-time pairing code.</summary>
    /// <param name="roleName">The role of the new device.</param>
    /// <param name="ttl">How long the code works.</param>
    /// <param name="issuer">The paired device that asks for it; <c>null</c> for this computer. Revoking it drops the code.</param>
    /// <returns>The code; <c>null</c> when the issuer has been revoked meanwhile.</returns>
    public PairingStartResult? TryStartPairing(string roleName, TimeSpan? ttl, AuthenticatedControlDevice? issuer)
    {
        if (!TryParseRole(roleName, out var role, out var canonical))
        {
            throw new ArgumentException("Role must be Viewer, Operator, or Administrator.", nameof(roleName));
        }

        var effectiveTtl = ttl is { } candidate && candidate > TimeSpan.Zero && candidate <= TimeSpan.FromMinutes(15)
            ? candidate
            : DefaultPairingTtl;

        var now = this._timeProvider.GetUtcNow();
        var expires = now + effectiveTtl;
        var rawCode = GeneratePairingCode();
        var normalizedHash = HashUtf8Hex(rawCode.Replace("-", string.Empty, StringComparison.Ordinal));

        lock (this._gate)
        {
            // The issuer was checked before the lock; it may have been revoked meanwhile.
            if (issuer is not null && !this.ReadRecordsLocked().Any(r => r.RevokedUtc is null && r.DeviceId == issuer.DeviceId))
            {
                return null;
            }

            this._pending.RemoveAll(p => p.ExpiresUtc <= now);
            while (this._pending.Count >= MaxPendingPairings)
            {
                this._pending.RemoveAt(0);
            }

            this._pending.Add(new PendingPairing(normalizedHash, role, canonical, expires, issuer));
        }

        return new PairingStartResult(rawCode, canonical, expires);
    }

    /// <summary>
    /// Attempts to consume one per-peer pairing redeem rate-limit token before consuming the global cap.
    /// </summary>
    /// <param name="rateLimitKey">The peer rate-limit key (typically the direct socket IP).</param>
    /// <returns><see langword="true"/> if allowed; <see langword="false"/> if rate-limited.</returns>
    public bool TryConsumeRedeemAttemptForPeer(string? rateLimitKey)
    {
        var now = this._timeProvider.GetUtcNow();
        var key = string.IsNullOrWhiteSpace(rateLimitKey) ? "global" : rateLimitKey.Trim();
        lock (this._gate)
        {
            return this.TryConsumeRedeemAttempt(key, now);
        }
    }

    public PairingRedeemResult RedeemPairing(string? code, string? deviceName, string? rateLimitKey = null, bool rateLimitAlreadyChecked = false)
    {
        var now = this._timeProvider.GetUtcNow();
        var key = string.IsNullOrWhiteSpace(rateLimitKey) ? "global" : rateLimitKey.Trim();

        lock (this._gate)
        {
            if (!rateLimitAlreadyChecked && !this.TryConsumeRedeemAttempt(key, now))
            {
                return new PairingRedeemResult(PairingRedeemStatus.RateLimited);
            }

            var cleanName = SanitizeDeviceName(deviceName);
            if (cleanName is null)
            {
                return new PairingRedeemResult(PairingRedeemStatus.InvalidName);
            }

            var normalizedCode = NormalizePairingCode(code);
            if (normalizedCode is null)
            {
                return new PairingRedeemResult(PairingRedeemStatus.InvalidCode);
            }

            var presentedHash = HashUtf8Hex(normalizedCode);
            PendingPairing? matched = null;
            var matchedExpired = false;

            for (var i = 0; i < this._pending.Count; i++)
            {
                var entry = this._pending[i];
                if (ConstantTimeEqualsHex(entry.CodeHash, presentedHash))
                {
                    if (entry.ExpiresUtc <= now)
                    {
                        matchedExpired = true;
                        this._pending.RemoveAt(i);
                        i--;
                    }
                    else if (matched is null)
                    {
                        matched = entry;
                    }
                }
            }

            this._pending.RemoveAll(p => p.ExpiresUtc <= now);

            if (matched is null)
            {
                return new PairingRedeemResult(matchedExpired ? PairingRedeemStatus.Expired : PairingRedeemStatus.InvalidCode);
            }

            var token = "hnmop_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            var device = new PairedDeviceRecord
            {
                DeviceId = "dev-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant(),
                Name = cleanName,
                Role = matched.RoleName,
                TokenHash = HashUtf8Hex(token),
                CreatedUtc = now,
                PairedBy = matched.Issuer?.Name ?? string.Empty,
            };

            // Read existing records before consuming the pairing code or writing, so IO/JSON errors never wipe devices.
            var records = this.ReadRecordsLocked();
            this._pending.RemoveAll(p => ConstantTimeEqualsHex(p.CodeHash, presentedHash));
            records.Add(device);
            this.WriteRecordsLocked(records);

            return new PairingRedeemResult(
                PairingRedeemStatus.Ok,
                new PairedDeviceIssued(device.DeviceId, device.Name, device.Role, token, device.CreatedUtc));
        }
    }

    public IReadOnlyList<PairedDeviceView> ListDevices()
    {
        lock (this._gate)
        {
            return this.ReadRecordsLocked()
                .Select(d => new PairedDeviceView(d.DeviceId, d.Name, d.Role, d.CreatedUtc, d.LastUsedUtc, d.RevokedUtc, d.PairedBy))
                .ToList();
        }
    }

    public bool RevokeDevice(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return false;
        }

        var target = deviceId.Trim();
        lock (this._gate)
        {
            var records = this.ReadRecordsLocked();
            var found = records.FirstOrDefault(r => string.Equals(r.DeviceId, target, StringComparison.OrdinalIgnoreCase));
            if (found is null)
            {
                return false;
            }

            this._pending.RemoveAll(p => string.Equals(p.Issuer?.DeviceId, found.DeviceId, StringComparison.Ordinal));
            if (found.RevokedUtc is null)
            {
                found.RevokedUtc = this._timeProvider.GetUtcNow();
                this.WriteRecordsLocked(records);
            }

            return true;
        }
    }

    public AuthenticatedControlDevice? Authenticate(string? bearerToken)
    {
        if (string.IsNullOrWhiteSpace(bearerToken))
        {
            return null;
        }

        var token = bearerToken.Trim();
        if (token.Length is < 16 or > 256 || token.Any(char.IsWhiteSpace))
        {
            return null;
        }

        var presentedHash = HashUtf8Hex(token);
        var now = this._timeProvider.GetUtcNow();

        lock (this._gate)
        {
            List<PairedDeviceRecord> records;
            try
            {
                records = this.ReadRecordsLocked();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Fail closed on read/corruption errors without overwriting existing paired device records.
                return null;
            }

            PairedDeviceRecord? matched = null;
            foreach (var record in records)
            {
                if (record.RevokedUtc is not null)
                {
                    continue;
                }

                if (ConstantTimeEqualsHex(record.TokenHash, presentedHash) && matched is null)
                {
                    matched = record;
                }
            }

            if (matched is null || !TryParseRole(matched.Role, out var parsedRole, out var canonicalRole))
            {
                return null;
            }

            if (matched.LastUsedUtc is null || now - matched.LastUsedUtc.Value >= LastUsedWriteInterval)
            {
                matched.LastUsedUtc = now;
                try
                {
                    this.WriteRecordsLocked(records);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The time of last use is only shown in the list; a full or read-only disk must not lock the device out.
                }
            }

            return new AuthenticatedControlDevice(matched.DeviceId, matched.Name, canonicalRole, parsedRole);
        }
    }

    private static string GeneratePairingCode()
    {
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        Span<char> chars = stackalloc char[9];
        for (var i = 0; i < 4; i++)
        {
            chars[i] = PairingAlphabet[bytes[i] % PairingAlphabet.Length];
        }

        chars[4] = '-';
        for (var i = 0; i < 4; i++)
        {
            chars[5 + i] = PairingAlphabet[bytes[4 + i] % PairingAlphabet.Length];
        }

        return new string(chars);
    }

    private static string? NormalizePairingCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var compact = raw.Trim().Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        if (compact.Length != 8)
        {
            return null;
        }

        foreach (var ch in compact)
        {
            if (ch is not ((>= 'A' and <= 'Z') or (>= '0' and <= '9')))
            {
                return null;
            }
        }

        return compact;
    }

    private static string? SanitizeDeviceName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = new string(raw.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (cleaned.Length == 0)
        {
            return null;
        }

        return cleaned.Length > MaxDeviceNameLength ? cleaned[..MaxDeviceNameLength] : cleaned;
    }

    private static string HashUtf8Hex(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static bool ConstantTimeEqualsHex(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return false;
        }

        var left = Encoding.ASCII.GetBytes(a.Trim().ToLowerInvariant());
        var right = Encoding.ASCII.GetBytes(b.Trim().ToLowerInvariant());
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    private bool TryConsumeRedeemAttempt(string key, DateTimeOffset now)
    {
        var cutoff = now - RedeemRateLimitWindow;
        if (!this._redeemAttempts.TryGetValue(key, out var queue))
        {
            if (this._redeemAttempts.Count >= 128)
            {
                var stale = this._redeemAttempts
                    .Where(kv =>
                    {
                        while (kv.Value.Count > 0 && kv.Value.Peek() <= cutoff)
                        {
                            kv.Value.Dequeue();
                        }

                        return kv.Value.Count == 0;
                    })
                    .Select(kv => kv.Key)
                    .ToList();
                foreach (var k in stale)
                {
                    this._redeemAttempts.Remove(k);
                }

                if (this._redeemAttempts.Count >= 128)
                {
                    return false;
                }
            }

            queue = new Queue<DateTimeOffset>();
            this._redeemAttempts[key] = queue;
        }

        while (queue.Count > 0 && queue.Peek() <= cutoff)
        {
            queue.Dequeue();
        }

        if (queue.Count >= MaxRedeemAttemptsPerWindow)
        {
            return false;
        }

        queue.Enqueue(now);
        return true;
    }

    private List<PairedDeviceRecord> ReadRecordsLocked()
    {
        if (!File.Exists(this._filePath))
        {
            return [];
        }

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var json = File.ReadAllText(this._filePath, Encoding.UTF8);
                return JsonSerializer.Deserialize(json, BridgeJsonContext.Default.ListPairedDeviceRecord)
                    ?? throw new JsonException($"Paired device store at '{this._filePath}' deserialized to null.");
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep((attempt + 1) * 10);
            }
        }
    }

    private void WriteRecordsLocked(List<PairedDeviceRecord> records)
    {
        var json = JsonSerializer.Serialize(records, BridgeJsonContext.Default.ListPairedDeviceRecord);
        SharedStateFile.Replace(this._filePath, json, restrictOwnerOnly: true);
    }

    private sealed record PendingPairing(
        string CodeHash,
        ControlDeviceRole Role,
        string RoleName,
        DateTimeOffset ExpiresUtc,
        AuthenticatedControlDevice? Issuer);
}
