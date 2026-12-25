// <copyright file="IGameContent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using HNMO.DataModel.Configuration;

/// <summary>Has what the default data consists of besides the rules in this project: the kinds of items, monsters, maps and so on.</summary>
/// <remarks>Missing: the content itself. Where it comes from isn't decided yet.</remarks>
public interface IGameContent
{
    /// <summary>Gets the serial of a client.</summary>
    /// <param name="hash">The SHA-256 of the serial, in small hexadecimal digits.</param>
    /// <returns>The serial.</returns>
    byte[] GetClientSerial(string hash);

    /// <summary>Adds everything to a new configuration.</summary>
    /// <param name="context">The context which makes the objects.</param>
    /// <param name="configuration">The configuration. It has its global settings.</param>
    /// <param name="useClassicPvp">If set to <c>true</c>, fights between players follow the rules of Classic 0.97d.</param>
    /// <returns>The task.</returns>
    ValueTask AddToAsync(IContext context, GameConfiguration configuration, bool useClassicPvp);

    /// <summary>Notes for everything in which version it came into the game.</summary>
    /// <param name="configuration">The configuration.</param>
    void SetVersions(GameConfiguration configuration);

    /// <summary>Gives the items their profiles, after the version took out what it doesn't have.</summary>
    /// <param name="context">The context which makes the objects.</param>
    /// <param name="configuration">The configuration.</param>
    void AddItemProfiles(IContext context, GameConfiguration configuration);

    /// <summary>Connects each map with the one to which players go when they die. This is called when the maps are saved.</summary>
    /// <param name="configuration">The configuration.</param>
    void ConnectSafezones(GameConfiguration configuration);

    /// <summary>Adds accounts for tests.</summary>
    /// <param name="context">The context which makes the objects.</param>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The task.</returns>
    ValueTask AddTestAccountsAsync(IContext context, GameConfiguration configuration);

    /// <summary>Installs the updates of the data which a new database needs, and notes all of them as installed.</summary>
    /// <param name="context">The context which makes the objects.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="key">The key of the version.</param>
    /// <returns>The task.</returns>
    ValueTask InstallUpdatesAsync(IContext context, GameConfiguration configuration, string key);
}
