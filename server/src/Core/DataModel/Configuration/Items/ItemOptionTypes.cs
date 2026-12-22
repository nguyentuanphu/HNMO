// <copyright file="ItemOptionTypes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// The well-known types of item options. Their ids are stored in the databases and must never change.
/// </summary>
public static class ItemOptionTypes
{
    /// <summary>Gets the type of excellent options.</summary>
    public static ItemOptionType Excellent { get; } = new() { Id = new Guid("6487c498-58e0-48e5-b409-35d7598313fc"), Name = "Excellent Option", IsVisible = true };

    /// <summary>Gets the type of options of wings.</summary>
    public static ItemOptionType Wing { get; } = new() { Id = new Guid("55cb57a7-4fc6-47bb-9fee-84e6c4ebce95"), Name = "Wing Option" };

    /// <summary>Gets the type of the luck option.</summary>
    public static ItemOptionType Luck { get; } = new() { Id = new Guid("3e3e9be8-4e16-4f27-a7cf-986d48454d76"), Name = "Luck (Critical Damage Chance 5%)" };

    /// <summary>Gets the type of the normal option.</summary>
    public static ItemOptionType Option { get; } = new() { Id = new Guid("f193f91e-86d7-4456-add8-a3667e731303"), Name = "Option" };

    /// <summary>Gets the type of options of the jewel of harmony.</summary>
    public static ItemOptionType HarmonyOption { get; } = new() { Id = new Guid("0ca234f0-4a0f-4fa1-8e07-cfb89c1ec94f"), Name = "Jewel of Harmony Option" };

    /// <summary>Gets the type of ancient options.</summary>
    public static ItemOptionType AncientOption { get; } = new() { Id = new Guid("436d820f-6d50-429d-af63-bb0f59567dd1"), Name = "Ancient Option", IsVisible = true };

    /// <summary>Gets the type of the ancient bonus option.</summary>
    public static ItemOptionType AncientBonus { get; } = new() { Id = new Guid("5e2c10ef-e580-48d5-a48b-0ffcd0678966"), Name = "Ancient Bonus Option" };

    /// <summary>Gets the type of the options which a jewel of guardian adds.</summary>
    public static ItemOptionType GuardianOption { get; } = new() { Id = new Guid("4aa95715-1ed3-453d-8d1d-093b281416ca"), Name = "Guardian Option", Description = "This option is added by the chaos machine with a jewel of guardian on level 380 items." };

    /// <summary>Gets the type of socket options.</summary>
    public static ItemOptionType SocketOption { get; } = new() { Id = new Guid("aab309d3-cd97-4f77-ae1b-e9f904102502"), Name = "Socket Option" };

    /// <summary>Gets the type of the socket bonus option.</summary>
    public static ItemOptionType SocketBonusOption { get; } = new() { Id = new Guid("43da2c68-d6e1-4b94-adb1-8864d92f8fb9"), Name = "Socket Bonus Option" };

    /// <summary>Gets the type of the option of the blue Fenrir.</summary>
    public static ItemOptionType BlueFenrir { get; } = new() { Id = new Guid("c3ed45bc-5713-494d-a8c8-dc4afae56223"), Name = "Blue Fenrir Option", IsVisible = true };

    /// <summary>Gets the type of the option of the black Fenrir.</summary>
    public static ItemOptionType BlackFenrir { get; } = new() { Id = new Guid("ed978695-bd3e-46ea-86d8-f8c30ea99b50"), Name = "Black Fenrir Option", IsVisible = true };

    /// <summary>Gets the type of the option of the gold Fenrir.</summary>
    public static ItemOptionType GoldFenrir { get; } = new() { Id = new Guid("78e6db0b-ac53-454c-956f-cd2b5467856e"), Name = "Gold Fenrir Option", IsVisible = true };

    /// <summary>Gets the type of the option of the dark horse.</summary>
    public static ItemOptionType DarkHorse { get; } = new() { Id = new Guid("d2295c44-e458-40f8-8555-87cfd9626616"), Name = "Dark Horse Option", IsVisible = true };
}
