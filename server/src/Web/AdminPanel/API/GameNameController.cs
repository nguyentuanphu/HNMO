// <copyright file="GameNameController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// The game's name which players see, for the web game (no login needed: it's shown on the login screen).
/// It's set in the admin panel in the configuration of the "Game name" plug-in, and read from the saved
/// configuration, so a change counts at once.
/// </summary>
[Route("api/")]
[AllowAnonymous]
public class GameNameController : Controller
{
    private static readonly TimeSpan CacheTime = TimeSpan.FromSeconds(10);
    private static readonly Guid PlugInTypeId = typeof(GameNamePlugIn).GUID;
    private static Tuple<GameInfo, DateTime> _cached = Tuple.Create(GameInfo.Default, DateTime.MinValue);

    private readonly IPersistenceContextProvider _contextProvider;

    static GameNameController()
    {
        PluginWriteOperations.PlugInConfigurationChanged += static pluginId =>
        {
            if (pluginId == PlugInTypeId)
            {
                Volatile.Write(ref _cached, Tuple.Create(GameInfo.Default, DateTime.MinValue));
            }
        };
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="GameNameController"/> class.
    /// </summary>
    /// <param name="contextProvider">The persistence context provider.</param>
    public GameNameController(IPersistenceContextProvider contextProvider)
    {
        this._contextProvider = contextProvider;
    }

    /// <summary>
    /// Gets the game's name.
    /// </summary>
    /// <returns>The name, as <c>{ "name": "..." }</c>.</returns>
    [HttpGet]
    [Route("game-name")]
    public async Task<IActionResult> GetGameNameAsync()
    {
        if (this.Response is not null)
        {
            this.Response.Headers.CacheControl = "no-cache";
        }

        if (!HubFeatureGate.Default.IsFeatureAllowed("whitelabel-classic:whitelabel-client"))
        {
            var fallback = GameInfo.Default;
            return this.Json(new { name = fallback.Name, links = new { zalo = fallback.Zalo, discord = fallback.Discord, facebook = fallback.Facebook } });
        }

        var cached = Volatile.Read(ref _cached);
        if (DateTime.UtcNow >= cached.Item2)
        {
            cached = Tuple.Create(await this.ReadAsync().ConfigureAwait(false), DateTime.UtcNow + CacheTime);
            Volatile.Write(ref _cached, cached);
        }

        var info = cached.Item1;
        return this.Json(new { name = info.Name, links = new { zalo = info.Zalo, discord = info.Discord, facebook = info.Facebook } });
    }

    /// <summary>
    /// Reads the configured name and links; the defaults when the plug-in is deactivated or empty.
    /// </summary>
    private async Task<GameInfo> ReadAsync()
    {
        var config = await PlugInSettings.ReadActiveAsync<GameNameConfiguration>(
            this._contextProvider,
            typeof(GameNamePlugIn),
            this.HttpContext?.RequestAborted ?? CancellationToken.None).ConfigureAwait(false);
        if (config is null)
        {
            return GameInfo.Default;
        }

        var name = (config.Name ?? string.Empty).Trim();
        return new GameInfo(
            string.IsNullOrWhiteSpace(name) ? GameNameConfiguration.DefaultName : name,
            SafeLink((config.ZaloLink ?? string.Empty).Trim()),
            SafeLink((config.DiscordLink ?? string.Empty).Trim()),
            SafeLink((config.FacebookLink ?? string.Empty).Trim()));
    }

    /// <summary>
    /// Only https links go to the players' pages; anything else is left out.
    /// </summary>
    private static string SafeLink(string link)
    {
        return Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri.AbsoluteUri : string.Empty;
    }

    private sealed record GameInfo(string Name, string Zalo, string Discord, string Facebook)
    {
        public static GameInfo Default { get; } = new(GameNameConfiguration.DefaultName, string.Empty, string.Empty, string.Empty);
    }
}
