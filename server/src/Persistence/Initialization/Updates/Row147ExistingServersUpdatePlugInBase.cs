// <copyright file="Row147ExistingServersUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Updates existing databases with the protected item flags for <c>13:125</c>, <c>14:91</c>, <c>14:96</c>,
/// <c>14:162</c>, <c>14:163</c>, and <c>14:169</c>, and enables <c>/auction</c> when it was still at its old
/// disabled-by-default state.
/// </summary>
public abstract class Row147ExistingServersUpdatePlugInBase : UpdatePlugInBase
{
    private static readonly Guid AuctionChatCommandPlugInId = new("42B5E810-3B7A-4F62-9A91-C1D42C7A2201");
    private static readonly Guid ItemAuctionPlugInId = new("B9E3A640-9C2F-4F4A-9B3C-8D2A7D1E4F10");

    /// <inheritdoc />
    public override string Name => PlugInResources.Row147ExistingServersUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.Row147ExistingServersUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2027, 1, 1, 19, 20, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration, int? installedVersion)
    {
        if (installedVersion is not null)
        {
            return ValueTask.CompletedTask;
        }

        return this.ApplyAsync(context, gameConfiguration);
    }

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        ApplyProtectedItemFlags(gameConfiguration);
        EnableAuctionCommandIfUntouched(context, gameConfiguration);
        return ValueTask.CompletedTask;
    }

    private static void ApplyProtectedItemFlags(GameConfiguration gameConfiguration)
    {
        foreach (var item in gameConfiguration.Items)
        {
            var isProtected = (item.Group == 13 && item.Number == 125)
                || (item.Group == 14 && item.Number is 91 or 96 or 162 or 163 or 169);
            if (!isProtected)
            {
                continue;
            }

            item.IsTradable = false;
            item.IsDroppable = false;
            item.IsSellableToNpc = false;
            item.IsPersonalStoreSellable = false;
            item.IsRepairable = false;
            if (item.Group == 14 && item.Number is 162 or 163)
            {
                item.IsStorable = false;
            }
        }
    }

    private static void EnableAuctionCommandIfUntouched(IContext context, GameConfiguration gameConfiguration)
    {
        var auctionFeature = gameConfiguration.PlugInConfigurations.FirstOrDefault(p => p.TypeId == ItemAuctionPlugInId);
        var auctionCmd = gameConfiguration.PlugInConfigurations.FirstOrDefault(p => p.TypeId == AuctionChatCommandPlugInId);
        if (auctionCmd is null)
        {
            var created = context.CreateNew<PlugInConfiguration>();
            created.TypeId = AuctionChatCommandPlugInId;
            created.IsActive = true;
            gameConfiguration.PlugInConfigurations.Add(created);
            return;
        }

        // Only flip it on when it still looks untouched (inactive with no custom configuration while ItemAuctionPlugIn is active).
        if (!auctionCmd.IsActive
            && string.IsNullOrEmpty(auctionCmd.CustomConfiguration)
            && auctionFeature is { IsActive: true })
        {
            auctionCmd.IsActive = true;
        }
    }
}
