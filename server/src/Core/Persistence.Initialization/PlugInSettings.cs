// <copyright file="PlugInSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.MessageHandler;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>Adds the settings of all plug-ins to a new configuration.</summary>
/// <param name="context">The context which makes the objects.</param>
/// <param name="configuration">The configuration.</param>
/// <param name="loggerFactory">The logger factory.</param>
/// <param name="plugInManager">Has the plug-ins of the server. Without it, all plug-ins in the loaded assemblies are taken.</param>
public class PlugInSettings(IContext context, GameConfiguration configuration, ILoggerFactory loggerFactory, PlugInManager? plugInManager = null)
{
    /// <summary>Adds the settings.</summary>
    /// <param name="change">Changes the settings of a plug-in for a version of the game.</param>
    /// <returns>The updates of the data which were found.</returns>
    public IReadOnlyCollection<IConfigurationUpdatePlugIn> Create(Action<Entry> change)
    {
        JsonConverterRegistry.RegisterConverterIfMissing(() => new LocalizedStringJsonConverter());
        using var services = new ServiceCollection().AddSingleton(loggerFactory).AddSingleton(typeof(ILogger<>), typeof(Logger<>)).BuildServiceProvider();
        var manager = plugInManager ?? DiscoverPlugIns(services, loggerFactory);

        foreach (var type in manager.KnownPlugInTypes.OrderBy(x => x.GUID))
        {
            var entry = new Entry(type)
            {
                IsActive = !type.IsAssignableTo(typeof(IDisabledByDefault)) && !type.IsAssignableTo(typeof(CharacterMoveBaseHandlerPlugIn)),
                CustomConfiguration = this.CreateCustomConfiguration(type, services),
            };
            change(entry);

            var settings = (PlugInConfiguration)context.CreateNewWithId(typeof(PlugInConfiguration), type.GUID);
            settings.TypeId = type.GUID;
            settings.IsActive = entry.IsActive;
            settings.SetConfiguration(entry.CustomConfiguration, new StoredReferenceHandler());
            configuration.PlugInConfigurations.Add(settings);
        }

        return [.. manager.GetStrategyProvider<Guid, IConfigurationUpdatePlugIn>()?.AvailableStrategies ?? []];
    }

    private static PlugInManager DiscoverPlugIns(IServiceProvider services, ILoggerFactory loggerFactory)
    {
        var result = new PlugInManager(null, loggerFactory, services, null);

        // Names a class of the project, so that its plug-ins are there, too.
        result.DiscoverAndRegisterPlugIns(typeof(CharacterMoveBaseHandlerPlugIn).Assembly);
        result.DiscoverAndRegisterPlugIns();
        return result;
    }

    private object? CreateCustomConfiguration(Type type, IServiceProvider services)
    {
        if (!type.IsAssignableTo(typeof(ISupportDefaultCustomConfiguration)))
        {
            return null;
        }

        if (type == typeof(DoppelgangerFeaturePlugIn))
        {
            return configuration.Monsters.Count == 0 ? null : DoppelgangerDefaults.Create(configuration.Monsters);
        }

        var instance = (ISupportDefaultCustomConfiguration)ActivatorUtilities.CreateInstance(services, type);
        if (instance is NpcTalkPlugInBase talkPlugIn && talkPlugIn.GetDefaultNpcNumber() is { } defaultNpcNumber)
        {
            if (configuration.Monsters.Count == 0)
            {
                return null;
            }

            return new NpcTalkPlugInConfiguration
            {
                Npc = configuration.Monsters.FirstOrDefault(x => x.Number == defaultNpcNumber),
            };
        }

        var result = instance.CreateDefaultConfig();
        switch (result)
        {
            case BlessJewelConsumeHandlerPlugInConfiguration bless:
                if (configuration.Items.Count == 0)
                {
                    return null;
                }

                bless.RepairTargetItems = this.FindItems((ItemGroups.Misc1, 37));
                break;
            case PlayerShopCurrenciesConfiguration currencies:
                if (configuration.Items.Count == 0)
                {
                    return null;
                }

                currencies.PriceItems = this.FindItems((ItemGroups.Misc2, 13), (ItemGroups.Misc2, 14), (ItemGroups.Orbs, 15), (ItemGroups.Misc2, 22), (ItemGroups.Misc2, 16));
                break;
            default:
                // The usual settings of the plug-in are right.
                break;
        }

        return result;
    }

    /// <summary>Finds kinds of items. One which isn't there is left out.</summary>
    private List<ItemDefinition> FindItems(params (ItemGroups Group, short Number)[] kinds)
        => [.. kinds.Select(x => configuration.Items.FirstOrDefault(y => y.Group == (byte)x.Group && y.Number == x.Number)).OfType<ItemDefinition>()];

    /// <summary>The settings of one plug-in, before they are stored.</summary>
    /// <param name="type">The class of the plug-in.</param>
    public sealed class Entry(Type type)
    {
        /// <summary>Gets the class of the plug-in.</summary>
        public Type Type => type;

        /// <summary>Gets or sets a value indicating whether the plug-in is switched on.</summary>
        public bool IsActive { get; set; }

        /// <summary>Gets or sets its own settings.</summary>
        public object? CustomConfiguration { get; set; }
    }
}
