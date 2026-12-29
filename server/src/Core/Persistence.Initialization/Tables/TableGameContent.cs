// <copyright file="TableGameContent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence.Initialization.RealmData;

/// <summary>Takes the content of the game from tables.</summary>
/// <param name="read">Reads a file of the version by its name; <c>null</c> if there is none.</param>
/// <param name="getClientSerial">Gets the serial of a client by its SHA-256. The serials aren't in the tables.</param>
/// <param name="terrains">Has the terrains of maps whose rows have none.</param>
/// <remarks>
/// The tables have the finished content of a version, so that versions and profiles of items are in them already.
/// The accounts for tests are in the folder <see cref="AccountFolder"/>. They are checked together with the game, so that nothing
/// is made if there is a mistake. If there is no file with accounts, there are no accounts.
/// Without a file with the settings of the plug-ins, they have the usual ones.
/// </remarks>
public class TableGameContent(Func<string, byte[]?> read, Func<string, byte[]> getClientSerial, TerrainFiles? terrains = null) : IGameContent
{
    /// <summary>The folder with the tables of the accounts for tests, with the separator behind it.</summary>
    public const string AccountFolder = "accounts/";

    private Action? _connectRest;
    private GameTableReader? _accounts;
    private PlugInTable? _plugIns;

    /// <inheritdoc />
    /// <remarks>Classic has a few monsters whose version isn't known, but which are there.</remarks>
    public bool IsFinished => true;

    /// <summary>Creates a <see cref="TableGameContent"/> backed by an <see cref="IRealmDataSource"/> with terrain loading wired.</summary>
    /// <param name="source">The realm data source providing tables and terrain assets.</param>
    /// <param name="getClientSerial">Gets the client serial bytes by SHA-256 hex hash.</param>
    /// <param name="terrainPrefix">Optional prefix prepended to terrain file names (for example <c>"terrains/"</c>).</param>
    /// <returns>A configured <see cref="TableGameContent"/> instance.</returns>
    public static TableGameContent FromRealmDataSource(IRealmDataSource source, Func<string, byte[]> getClientSerial, string terrainPrefix = "")
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(getClientSerial);
        var terrains = new TerrainFiles(name => source.ReadAsset(string.IsNullOrEmpty(terrainPrefix) ? name : $"{terrainPrefix}{name}"));
        return new TableGameContent(source.ReadAsset, getClientSerial, terrains);
    }

    /// <inheritdoc />
    public byte[] GetClientSerial(string hash) => getClientSerial(hash);

    /// <inheritdoc />
    /// <exception cref="GameTableException">The tables have mistakes.</exception>
    public ValueTask AddToAsync(IContext context, GameConfiguration configuration, bool useClassicPvp)
    {
        var game = GameTableReader.Read(read);
        this._accounts = read($"{AccountFolder}{nameof(Account)}.json") is null ? null : game.ReadAccounts(x => read(AccountFolder + x));
        this._plugIns = read(PlugInTable.FileName) is { } plugIns ? PlugInTable.Read(plugIns, game.HasRow) : null;
        this._connectRest = game.AddTo(context, configuration);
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
    public void SetPlugIns(IContext context, GameConfiguration configuration) => this._plugIns?.ApplyTo(context, configuration);

    /// <inheritdoc />
    /// <remarks>Other references which form a circle come here, too.</remarks>
    public void ConnectSafezones(GameConfiguration configuration) => this._connectRest?.Invoke();

    /// <inheritdoc />
    /// <remarks>The tables have no passwords. As everywhere in HNMO, the one of a test account is its name.</remarks>
    public ValueTask AddTestAccountsAsync(IContext context, GameConfiguration configuration)
    {
        foreach (var account in this._accounts?.AddAccountsTo(context) ?? [])
        {
            SetPassword(account);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    /// <remarks>
    /// "socmas" is like the account with level 300, and "socmem" like the one with level 41. Their characters are so old that they get no gifts
    /// for new ones. It's up to the test to make one of them the master of a guild.
    /// </remarks>
    public ValueTask AddSocialTestAccountsAsync(IContext context, GameConfiguration configuration)
    {
        foreach (var (source, name) in new[] { ("test300", "socmas"), ("test4", "socmem") })
        {
            var account = this._accounts?.AddCopyTo(context, source, name)
                ?? throw new InvalidOperationException($"The account {source} is missing. {name} would be like it.");
            SetPassword(account);
            foreach (var character in account.Characters)
            {
                character.CreateDate = DateTime.UnixEpoch;
            }
        }

        return ValueTask.CompletedTask;
    }

    private static void SetPassword(Account account) => account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(account.LoginName);
}
