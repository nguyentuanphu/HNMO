// <copyright file="EndgameFeatureGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Endgame;

using System.Text.Json;

/// <summary>Centralizes realm gating, section keys, and safe refusal payloads for optional endgame systems.</summary>
public static class EndgameFeatureGate
{
    /// <summary>Refusal code returned when a system is disabled by configuration.</summary>
    public const string DisabledCode = "disabled";

    /// <summary>Refusal code returned when a system is blocked unconditionally on Classic realms.</summary>
    public const string ClassicUnsupportedCode = "classic_unsupported";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Gets the canonical <see cref="PlugIns.IHnmoStateStore"/> section key for <paramref name="system"/>.</summary>
    /// <param name="system">The endgame system.</param>
    /// <returns>The section key string.</returns>
    public static string GetSectionKey(EndgameSystem system) => system switch
    {
        EndgameSystem.Runes => "endgame.runes",
        EndgameSystem.Talents => "endgame.talents",
        EndgameSystem.Crowns => "endgame.crowns",
        EndgameSystem.Rebirth => "endgame.rebirth",
        _ => throw new ArgumentOutOfRangeException(nameof(system), system, "Unknown endgame system."),
    };

    /// <summary>Gets the lowercase identifier for <paramref name="system"/>.</summary>
    /// <param name="system">The endgame system.</param>
    /// <returns>The lowercase system key.</returns>
    public static string GetSystemKey(EndgameSystem system) => system switch
    {
        EndgameSystem.Runes => "runes",
        EndgameSystem.Talents => "talents",
        EndgameSystem.Crowns => "crowns",
        EndgameSystem.Rebirth => "rebirth",
        _ => throw new ArgumentOutOfRangeException(nameof(system), system, "Unknown endgame system."),
    };

    /// <summary>Determines whether <paramref name="system"/> is enabled for <paramref name="realm"/>. Always <c>false</c> on Classic and when unconfigured.</summary>
    /// <param name="system">The endgame system.</param>
    /// <param name="realm">The active realm kind.</param>
    /// <param name="configuration">The optional configuration; <c>null</c> means disabled.</param>
    /// <returns><c>true</c> only on non-Classic realms when explicitly enabled.</returns>
    public static bool IsEnabledFor(EndgameSystem system, RealmKind realm, EndgameSystemsConfiguration? configuration)
    {
        if (realm == RealmKind.Classic || configuration is null)
        {
            return false;
        }

        return configuration.Get(system).Enabled;
    }

    /// <summary>Creates a safe refusal payload for a disabled or Classic-unsupported endgame system.</summary>
    /// <param name="system">The endgame system.</param>
    /// <param name="realm">The active realm kind.</param>
    /// <param name="languageIsoCode">Optional ISO language code (<c>"vi"</c> for Vietnamese; English otherwise).</param>
    /// <returns>The structured refusal response with non-null empty arrays.</returns>
    public static EndgameRefusalResponse CreateRefusal(EndgameSystem system, RealmKind realm, string? languageIsoCode = null)
    {
        var isVietnamese = string.Equals(languageIsoCode, "vi", StringComparison.OrdinalIgnoreCase);
        var isClassic = realm == RealmKind.Classic;
        var systemKey = GetSystemKey(system);
        var code = isClassic ? ClassicUnsupportedCode : DisabledCode;
        var message = isClassic
            ? isVietnamese
                ? $"Hệ thống {GetDisplayName(system, true)} không được hỗ trợ trên máy chủ Classic."
                : $"{GetDisplayName(system, false)} is not available on Classic realms."
            : isVietnamese
                ? $"Hệ thống {GetDisplayName(system, true)} hiện đang tắt."
                : $"{GetDisplayName(system, false)} is currently disabled.";

        return new EndgameRefusalResponse(
            Enabled: false,
            Ok: false,
            System: systemKey,
            Code: code,
            Message: message,
            Items: [],
            Entries: [],
            Unlocked: [],
            Equipped: []);
    }

    /// <summary>Serializes a safe refusal payload as camelCase JSON.</summary>
    /// <param name="system">The endgame system.</param>
    /// <param name="realm">The active realm kind.</param>
    /// <param name="languageIsoCode">Optional ISO language code (<c>"vi"</c> for Vietnamese; English otherwise).</param>
    /// <returns>The JSON payload string.</returns>
    public static string CreateRefusalJson(EndgameSystem system, RealmKind realm, string? languageIsoCode = null)
        => JsonSerializer.Serialize(CreateRefusal(system, realm, languageIsoCode), JsonOptions);

    private static string GetDisplayName(EndgameSystem system, bool vietnamese) => system switch
    {
        EndgameSystem.Runes => vietnamese ? "Cổ Tự (Runes)" : "Runes",
        EndgameSystem.Talents => vietnamese ? "Thiên Phú (Talents)" : "Talents",
        EndgameSystem.Crowns => vietnamese ? "Vương Miện (Crowns)" : "Crowns",
        EndgameSystem.Rebirth => vietnamese ? "Chuyển Sinh (Rebirth)" : "Rebirth",
        _ => throw new ArgumentOutOfRangeException(nameof(system), system, "Unknown endgame system."),
    };
}
