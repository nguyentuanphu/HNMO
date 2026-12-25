// <copyright file="TestContent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Security.Cryptography;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;

/// <summary>A small game.</summary>
internal sealed class TestContent : IGameContent
{
    /// <summary>Gets the serial of the clients in the tests.</summary>
    public static byte[] Serial { get; } = "SerialOfTheTests"u8.ToArray();

    /// <summary>Gets the SHA-256 of <see cref="Serial"/>.</summary>
    public static string SerialHash { get; } = Convert.ToHexStringLower(SHA256.HashData(Serial));

    /// <inheritdoc />
    public bool IsFinished { get; init; }

    /// <summary>Gets what was called, one after the other.</summary>
    public List<string> Calls { get; } = [];

    /// <inheritdoc />
    public byte[] GetClientSerial(string hash) => Serial;

    /// <inheritdoc />
    public ValueTask AddToAsync(IContext context, GameConfiguration configuration, bool useClassicPvp)
    {
        this.Calls.Add($"add classic={useClassicPvp} level={configuration.MaximumLevel}");
        foreach (short number in new short[] { 0, 2, 30 })
        {
            var map = (GameMapDefinition)context.CreateNewWithId(typeof(GameMapDefinition), SeedIds.Create<GameMapDefinition>(number));
            map.Number = number;
            map.Name = $"Map {number}";
            configuration.Maps.Add(map);
        }

        foreach (var (group, number) in new (byte, short)[] { (14, 16), (12, 15), (13, 37), (14, 22), (14, 13), (14, 14), (0, 13) })
        {
            var item = (ItemDefinition)context.CreateNewWithId(typeof(ItemDefinition), SeedIds.Create<ItemDefinition>(group, number));
            item.Group = group;
            item.Number = number;
            item.Name = $"Item {group} {number}";
            configuration.Items.Add(item);
        }

        var monster = (MonsterDefinition)context.CreateNewWithId(typeof(MonsterDefinition), SeedIds.Create<MonsterDefinition>(531));
        monster.Number = 531;
        monster.Designation = "Ice Walker";
        configuration.Monsters.Add(monster);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void SetVersions(GameConfiguration configuration)
    {
        this.Calls.Add($"versions level={configuration.MaximumLevel} maps={configuration.Maps.Count(x => x.IsActive)}");
        foreach (var item in configuration.Items)
        {
            item.IntroducedIn = item.Number == 37 ? GameVersion.Season1 : GameVersion.Version075;
        }
    }

    /// <inheritdoc />
    public void AddItemProfiles(IContext context, GameConfiguration configuration) => this.Calls.Add($"profiles items={configuration.Items.Count(x => x.IsActive)}");

    /// <inheritdoc />
    public void SetPlugIns(IContext context, GameConfiguration configuration) => this.Calls.Add($"plugins {configuration.PlugInConfigurations.Count > 0}");

    /// <inheritdoc />
    public void ConnectSafezones(GameConfiguration configuration)
    {
        this.Calls.Add($"safezones changes={configuration.Maps.Count}");
        foreach (var map in configuration.Maps)
        {
            map.SafezoneMap = configuration.Maps.First();
        }
    }

    /// <inheritdoc />
    public ValueTask AddTestAccountsAsync(IContext context, GameConfiguration configuration)
    {
        this.Calls.Add($"accounts plugins={configuration.PlugInConfigurations.Count}");
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask AddSocialTestAccountsAsync(IContext context, GameConfiguration configuration)
    {
        this.Calls.Add("social accounts");
        return ValueTask.CompletedTask;
    }
}
