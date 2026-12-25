// <copyright file="IGameContent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using HNMO.DataModel.Configuration;

/// <summary>Has what the default data consists of besides the rules in this project: the kinds of items, monsters, maps and so on.</summary>
public interface IGameContent
{
    /// <summary>Gets a value indicating whether the content is finished, so that nothing has to be switched off for the version anymore.</summary>
    bool IsFinished => false;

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

    /// <summary>Gives the plug-ins the settings of the content. Before that, they have the usual ones.</summary>
    /// <param name="context">The context which makes the objects.</param>
    /// <param name="configuration">The configuration.</param>
    void SetPlugIns(IContext context, GameConfiguration configuration)
    {
    }

    /// <summary>Connects each map with the one to which players go when they die. This is called when the maps are saved.</summary>
    /// <param name="configuration">The configuration.</param>
    void ConnectSafezones(GameConfiguration configuration);

    /// <summary>Adds accounts for tests.</summary>
    /// <param name="context">The context which makes the objects.</param>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The task.</returns>
    ValueTask AddTestAccountsAsync(IContext context, GameConfiguration configuration);

    /// <summary>Adds the two accounts for tests of guilds and friends.</summary>
    /// <param name="context">The context which makes the objects.</param>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The task.</returns>
    ValueTask AddSocialTestAccountsAsync(IContext context, GameConfiguration configuration) => default;
}
