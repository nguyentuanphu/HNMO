// <copyright file="EnumExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Converts values of the game which have other numbers in the packets.</summary>
public static class EnumExtensions
{
    /// <summary>Gets the storage of the client.</summary>
    /// <param name="storage">The storage of the server.</param>
    /// <returns>The storage. Unconfirmed: every craft is one of the chaos machine, because the game doesn't tell which one it is.</returns>
    /// <exception cref="ArgumentOutOfRangeException">There is no such storage.</exception>
    public static ItemStorageKind Convert(this Storages storage) => storage switch
    {
        Storages.Inventory => ItemStorageKind.Inventory,
        Storages.PersonalStore => ItemStorageKind.PlayerShop,
        Storages.Vault => ItemStorageKind.Vault,
        Storages.Trade => ItemStorageKind.Trade,
        Storages.ChaosMachine => ItemStorageKind.ChaosMachine,
        _ => throw new ArgumentOutOfRangeException(nameof(storage), storage, null),
    };

    /// <summary>Gets the storage of the server.</summary>
    /// <param name="storage">The storage of the client.</param>
    /// <returns>The storage; <c>null</c> if there is no such one. All windows in which items are combined are the same one.</returns>
    public static Storages? Convert(this ItemStorageKind storage) => storage switch
    {
        ItemStorageKind.Inventory => Storages.Inventory,
        ItemStorageKind.PlayerShop => Storages.PersonalStore,
        ItemStorageKind.Vault => Storages.Vault,
        ItemStorageKind.Trade => Storages.Trade,
        ItemStorageKind.ChaosMachine or (>= ItemStorageKind.PetTrainer and <= ItemStorageKind.LuckyItemRefinery) => Storages.ChaosMachine,
        _ => null,
    };

    /// <summary>Checks whether the player can use a storage of the client now. The windows for combining share their items, but only one is open.</summary>
    /// <param name="storage">The storage of the client.</param>
    /// <param name="player">The player.</param>
    /// <returns><c>false</c> if it belongs to the window of another NPC.</returns>
    public static bool IsOpenFor(this ItemStorageKind storage, Player player)
    {
        NpcWindow? window = storage switch
        {
            ItemStorageKind.PetTrainer => NpcWindow.PetTrainer,
            ItemStorageKind.Refinery => NpcWindow.ElphisRefinery,
            ItemStorageKind.Smelting => NpcWindow.RefineStoneMaking,
            ItemStorageKind.ItemRestore => NpcWindow.RemoveJohOption,
            ItemStorageKind.ChaosCardMaster => NpcWindow.ChaosCardCombination,
            ItemStorageKind.CherryBlossomSpirit => NpcWindow.CherryBlossomBranchesAssembly,
            ItemStorageKind.SeedCrafting or ItemStorageKind.SeedSphereCrafting => NpcWindow.SeedMaster,
            ItemStorageKind.SeedMountCrafting or ItemStorageKind.SeedUnmountCrafting => NpcWindow.SeedResearcher,
            ItemStorageKind.LuckyItemTrade or ItemStorageKind.LuckyItemRefinery => NpcWindow.CombineLuckyItem,
            _ => null,
        };
        return window is null || player.OpenedNpc?.Definition.NpcWindow == window;
    }

    /// <summary>Gets the reason of the client why an item stays on the ground.</summary>
    /// <param name="reason">The reason of the server.</param>
    /// <returns>The reason.</returns>
    public static ItemPickUpRequestFailed.ItemPickUpFailReason Convert(this ItemPickFailReason reason) => reason switch
    {
        ItemPickFailReason.ItemStacked => ItemPickUpRequestFailed.ItemPickUpFailReason.ItemStacked,
        ItemPickFailReason.MaximumInventoryMoneyReached => ItemPickUpRequestFailed.ItemPickUpFailReason.__MaximumInventoryMoneyReached,
        _ => ItemPickUpRequestFailed.ItemPickUpFailReason.General,
    };
}
