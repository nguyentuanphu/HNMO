// <copyright file="TableGameContent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

using HNMO.DataModel.Configuration;

/// <summary>Takes the content of the game from tables.</summary>
/// <param name="read">Reads a file of the version by its name; <c>null</c> if there is none.</param>
/// <param name="getClientSerial">Gets the serial of a client by its SHA-256. The serials aren't in the tables.</param>
/// <param name="terrains">Has the terrains of maps whose rows have none.</param>
/// <remarks>
/// The tables have the finished content of a version, so that versions and profiles of items are in them already.
/// Missing: accounts for tests, and the list of the updates which a new database has already.
/// </remarks>
public class TableGameContent(Func<string, byte[]?> read, Func<string, byte[]> getClientSerial, TerrainFiles? terrains = null) : IGameContent
{
    private Action? _connectRest;

    /// <inheritdoc />
    public byte[] GetClientSerial(string hash) => getClientSerial(hash);

    /// <inheritdoc />
    /// <exception cref="GameTableException">The tables have mistakes.</exception>
    public ValueTask AddToAsync(IContext context, GameConfiguration configuration, bool useClassicPvp)
    {
        this._connectRest = GameTableReader.Read(read).AddTo(context, configuration);
        foreach (var map in configuration.Maps)
        {
            map.TerrainData ??= terrains?.Find(map.Number, map.Name.ValueInNeutralLanguage, discriminator: map.Discriminator);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void SetVersions(GameConfiguration configuration)
    {
        // The rows have them.
    }

    /// <inheritdoc />
    public void AddItemProfiles(IContext context, GameConfiguration configuration)
    {
        // The rows have them.
    }

    /// <inheritdoc />
    /// <remarks>Other references which form a circle come here, too.</remarks>
    public void ConnectSafezones(GameConfiguration configuration) => this._connectRest?.Invoke();

    /// <inheritdoc />
    public ValueTask AddTestAccountsAsync(IContext context, GameConfiguration configuration) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask InstallUpdatesAsync(IContext context, GameConfiguration configuration, string key) => ValueTask.CompletedTask;
}
