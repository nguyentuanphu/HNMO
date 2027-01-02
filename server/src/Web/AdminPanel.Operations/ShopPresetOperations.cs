// <copyright file="ShopPresetOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using Microsoft.Extensions.Logging;

/// <summary>Applies a <see cref="ShopPreset"/> to all NPC shops at once, and puts the levels from before the presets back.</summary>
/// <param name="source">The cached configuration data source of the panel.</param>
/// <param name="executor">The audited executor.</param>
/// <param name="confirmation">Holds the gate which lets one configuration write run at a time.</param>
/// <param name="undo">The levels from before the presets.</param>
/// <param name="logger">The logger.</param>
public sealed class ShopPresetOperations(IDataSource<GameConfiguration> source, AdminOperationExecutor executor, AdminChangeConfirmation confirmation, ShopPresetUndoFile undo, ILogger<ShopPresetOperations> logger)
{
    /// <summary>Shows what a preset would change in all shops.</summary>
    /// <param name="preset">The preset; <c>null</c> to put the levels from before the presets back.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The changes.</returns>
    [AdminOperation(AdminRole.Administrator)]
    [NotExposedToAgents("The preview belongs to the native confirmation of the shop page.")]
    public ValueTask<ShopPresetPreview> PreviewAsync(ShopPreset? preset, CancellationToken cancellationToken = default) =>
        executor.ExecuteAsync(
            AdminRoles.Administrator,
            "merchant_shop_preset_preview",
            new { preset },
            async actor =>
            {
                RequirePanel(actor);
                using var gate = await confirmation.Gate.LockAsync(cancellationToken).ConfigureAwait(false);
                var configuration = await source.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                return this.Preview(configuration, preset);
            },
            cancellationToken);

    /// <summary>Saves what the preview showed, in one transaction. It's refused when the shops changed since.</summary>
    /// <param name="preview">The preview which the administrator confirmed.</param>
    /// <param name="cancellationToken">Cancels before persistence.</param>
    /// <returns>The number of changed items.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    [NotExposedToAgents("A preset for all shops needs the preview and native confirmation of the shop page.")]
    public ValueTask<int> ApplyAsync(ShopPresetPreview preview, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);

        // The name of the shop save on purpose: the same right of the same people, whether one shop is saved or all.
        return executor.ExecuteAsync(
            AdminRoles.Administrator,
            "merchant_shop_save",
            new { preset = preview.Preset?.ToString() ?? "undo", items = preview.Levels.Count },
            async actor =>
            {
                RequirePanel(actor);
                await executor.Gifts.RequireHostOrDelegateAsync(
                    actor,
                    AdminOperationException.L("change NPC shop items or prices", "thay đổi vật phẩm hoặc giá cửa hàng NPC")).ConfigureAwait(false);
                using var gate = await confirmation.Gate.LockAsync(cancellationToken).ConfigureAwait(false);
                var configuration = await source.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                var context = await source.GetContextAsync(cancellationToken).ConfigureAwait(false);
                if (context.HasChanges || !this.Preview(configuration, preview.Preset).Levels.SequenceEqual(preview.Levels))
                {
                    throw new AdminOperationException(
                        AdminOperationException.L(
                            "The shops changed. Look at the preview again.",
                            "Các cửa hàng đã thay đổi. Vui lòng xem trước lại."),
                        AdminOperationErrorKind.Conflict);
                }

                if (preview.Levels.Count == 0)
                {
                    return 0;
                }

                var items = this.Items().ToDictionary(i => i.Item.GetId(), i => i.Item);
                using var levelsBefore = undo.Prepare(preview.Preset is null ? [] : this.LevelsBefore(preview.Levels, items));
                try
                {
                    foreach (var level in preview.Levels)
                    {
                        items[level.ItemId].Level = level.After;
                    }

                    if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
                    {
                        throw new AdminOperationException(
                            AdminOperationException.L("The configuration save did not complete.", "Chưa hoàn tất lưu cấu hình."),
                            AdminOperationErrorKind.Unavailable);
                    }
                }
                catch
                {
                    await source.ForceDiscardChangesAsync().ConfigureAwait(false);
                    throw;
                }

                levelsBefore.Commit();
                logger.LogInformation("Shop preset {Preset} applied by {Actor} ({ActorId}): {Items} items in {Shops} shops.", preview.Preset?.ToString() ?? "undo", actor.Name, actor.Id, preview.Levels.Count, preview.Shops.Count);
                return preview.Levels.Count;
            },
            cancellationToken);
    }

    private static void RequirePanel(AdminActor actor)
    {
        if (actor.Frontend != "panel")
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    "This graphical operation is available only to the panel.",
                    "Thao tác đồ họa này chỉ khả dụng trên bảng điều khiển."),
                AdminOperationErrorKind.Forbidden);
        }
    }

    private static bool CostsTooMuch(ItemPriceCalculator prices, Item item, byte level, long maximumMoney)
    {
        var copy = ShopItemDraft.Copy(item);
        copy.Level = level;
        try
        {
            return prices.CalculateFinalBuyingPrice(copy) > maximumMoney;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OverflowException)
        {
            return false; // The price can't be told, the shop editor says so at the item.
        }
    }

    private IEnumerable<(MonsterDefinition Merchant, Item Item)> Items() =>
        source.GetAll<MonsterDefinition>()
            .Where(m => m is { ObjectKind: NpcObjectKind.PassiveNpc, MerchantStore: not null })
            .SelectMany(m => m.MerchantStore!.Items.Select(i => (m, i)))
            .DistinctBy(p => p.i.GetId());

    private ShopPresetPreview Preview(GameConfiguration configuration, ShopPreset? preset)
    {
        var before = preset is null ? undo.Read().ToDictionary(l => l.ItemId) : [];
        var prices = new ItemPriceCalculator();
        var levels = new List<(MonsterDefinition Merchant, ShopPresetLevel Level)>();
        var unchanged = 0;
        var tooExpensive = 0;
        foreach (var (merchant, item) in this.Items())
        {
            // An item which somebody changed by hand after the preset keeps that level.
            var level = preset is { } chosen
                ? ShopPresets.LevelOf(item, chosen)
                : before.TryGetValue(item.GetId(), out var saved) ? (saved.After == item.Level ? saved.Before : item.Level) : null;
            if (level is not { } after)
            {
                continue;
            }

            if (after == item.Level)
            {
                unchanged++;
                continue;
            }

            levels.Add((merchant, new(item.GetId(), item.Level, after)));
            if (CostsTooMuch(prices, item, after, configuration.MaximumInventoryMoney))
            {
                tooExpensive++;
            }
        }

        return new(
            preset,
            levels.GroupBy(l => l.Merchant).Select(g => (g.Key.Designation.ToString() ?? string.Empty, g.Count())).OrderBy(s => s.Item1, StringComparer.CurrentCulture).ToList(),
            levels.Select(l => l.Level).OrderBy(l => l.ItemId).ToList(),
            unchanged,
            tooExpensive);
    }

    /// <summary>
    /// Gets the levels to keep: after a second preset still the ones from before the first, except of items which were
    /// changed by hand in between.
    /// </summary>
    private List<ShopPresetLevel> LevelsBefore(IReadOnlyList<ShopPresetLevel> changes, IReadOnlyDictionary<Guid, Item> items)
    {
        var kept = undo.Read()
            .Where(l => items.TryGetValue(l.ItemId, out var item) && item.Level == l.After)
            .ToDictionary(l => l.ItemId);
        foreach (var change in changes)
        {
            kept[change.ItemId] = change with { Before = kept.GetValueOrDefault(change.ItemId)?.Before ?? change.Before };
        }

        return kept.Values.ToList();
    }
}
