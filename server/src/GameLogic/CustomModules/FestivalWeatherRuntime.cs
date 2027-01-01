// <copyright file="FestivalWeatherRuntime.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

/// <summary>
/// Runtime resolver for signed festival weather modes (row 111), aligned with the web client
/// <c>client/web/src/ui/mapWeatherFestival.ts</c> mode names. Reads exclusively through
/// <see cref="CustomModulesPackStore"/> (shared door with AE) and fails closed to <c>clear</c>.
/// </summary>
public sealed class FestivalWeatherRuntime
{
    /// <summary>Module switch key on <see cref="SignedCustomPackPayload.Switches"/>.</summary>
    public const string ModuleSwitchKey = "weather";

    private readonly CustomModulesPackStore _packStore;
    private readonly object _sync = new();
    private readonly Dictionary<string, WeatherWindow> _windowsByRealmMap = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Initializes a new instance of the <see cref="FestivalWeatherRuntime"/> class.</summary>
    /// <param name="packStore">Shared pack store; defaults to <see cref="CustomModulesPackStore.SharedDefault"/>.</param>
    public FestivalWeatherRuntime(CustomModulesPackStore? packStore = null)
    {
        this._packStore = packStore ?? CustomModulesPackStore.SharedDefault;
    }

    /// <summary>Optional UTC active window for a festival weather entry.</summary>
    public sealed record WeatherWindow(DateTimeOffset StartsAtUtc, DateTimeOffset EndsAtUtc);

    /// <summary>Client-ready festival weather state matching <c>MapWeatherFestivalConfig</c>.</summary>
    public sealed record ActiveWeatherMessage(
        [property: JsonPropertyName("enabled")] bool Enabled,
        [property: JsonPropertyName("mapNumber")] int MapNumber,
        [property: JsonPropertyName("mode")] string Mode,
        [property: JsonPropertyName("intensity")] double Intensity,
        [property: JsonPropertyName("labelEn")] string LabelEn,
        [property: JsonPropertyName("labelVi")] string LabelVi);

    /// <summary>Configures an optional UTC active window for a specific realm and map.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="mapId">Target map ID.</param>
    /// <param name="window">UTC window, or <see langword="null"/> to clear.</param>
    public void SetActiveWindow(string realmKey, int mapId, WeatherWindow? window)
    {
        var key = $"{realmKey.Trim().ToLowerInvariant()}:{mapId}";
        lock (this._sync)
        {
            if (window is null)
            {
                this._windowsByRealmMap.Remove(key);
            }
            else
            {
                this._windowsByRealmMap[key] = window;
            }
        }
    }

    /// <summary>Maps server weather mode keys to web client <c>WeatherFestivalMode</c> keys.</summary>
    /// <param name="rawMode">Server mode string.</param>
    /// <returns>Client mode string (<c>clear</c>, <c>snow</c>, <c>rain</c>, <c>sunset</c>, <c>night</c>, <c>festival-lanterns</c>).</returns>
    public static string MapToClientMode(string? rawMode) => (rawMode ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "snow" => "snow",
        "rain" => "rain",
        "sunset" => "sunset",
        "night" => "night",
        "festival_lanterns" or "festival-lanterns" => "festival-lanterns",
        _ => "clear",
    };

    /// <summary>Gets localized EN/VI labels matching <c>WEATHER_MODE_LABELS</c> in <c>mapWeatherFestival.ts</c>.</summary>
    /// <param name="clientMode">Client weather mode.</param>
    /// <returns>English and Vietnamese label pair.</returns>
    public static (string En, string Vi) GetModeLabels(string clientMode) => clientMode switch
    {
        "snow" => ("Snow", "Tuyết rơi"),
        "rain" => ("Rain", "Mưa rơi"),
        "sunset" => ("Sunset", "Hoàng hôn"),
        "night" => ("Night", "Ban đêm"),
        "festival-lanterns" => ("Festival Lanterns", "Đèn lồng lễ hội"),
        _ => ("Clear", "Quang đãng"),
    };

    /// <summary>Resolves the active weather message to send to clients on <paramref name="mapId"/>.</summary>
    /// <param name="realmKey">Target realm key.</param>
    /// <param name="mapId">Target map ID.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>Active weather message; fails closed to disabled <c>clear</c>.</returns>
    public ActiveWeatherMessage ResolveActiveWeather(string realmKey, int mapId, DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(realmKey) || !this._packStore.IsModuleActive(realmKey, ModuleSwitchKey))
        {
            return Clear(mapId);
        }

        var entry = this._packStore.GetActivePack(realmKey)?.WeatherConfig
            .FirstOrDefault(w => w.MapId == mapId);
        if (entry is null)
        {
            return Clear(mapId);
        }

        lock (this._sync)
        {
            var key = $"{realmKey.Trim().ToLowerInvariant()}:{mapId}";
            if (this._windowsByRealmMap.TryGetValue(key, out var window)
                && (nowUtc < window.StartsAtUtc || nowUtc > window.EndsAtUtc))
            {
                return Clear(mapId);
            }
        }

        var mode = MapToClientMode(entry.WeatherMode);
        if (mode == "clear")
        {
            return Clear(mapId);
        }

        var (en, vi) = GetModeLabels(mode);
        return new ActiveWeatherMessage(
            Enabled: true,
            MapNumber: mapId,
            Mode: mode,
            Intensity: Math.Clamp(entry.Intensity, 0.1, 1.0),
            LabelEn: en,
            LabelVi: vi);
    }

    private static ActiveWeatherMessage Clear(int mapId)
        => new(false, mapId, "clear", 0.0, "Clear", "Quang đãng");
}
