// <copyright file="InspectedEquipmentSlot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EquipmentInspect;

/// <summary>Read-only snapshot of a single equipped item slot (<c>0..11</c>).</summary>
public sealed record InspectedEquipmentSlot
{
    /// <summary>Gets the equipped slot index (<c>0..11</c>).</summary>
    public required byte Slot { get; init; }

    /// <summary>Gets the item definition group.</summary>
    public required byte ItemGroup { get; init; }

    /// <summary>Gets the item definition number.</summary>
    public required short ItemNumber { get; init; }

    /// <summary>Gets the resolved item name for the item's level.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the upgrade level of the item.</summary>
    public required byte Level { get; init; }

    /// <summary>Gets the current durability of the item.</summary>
    public required double Durability { get; init; }

    /// <summary>Gets a value indicating whether the item has a skill.</summary>
    public required bool HasSkill { get; init; }

    /// <summary>Gets a value indicating whether the item has the luck option.</summary>
    public required bool HasLuck { get; init; }

    /// <summary>Gets the additional normal option level (0 if absent).</summary>
    public required int OptionLevel { get; init; }

    /// <summary>Gets the ancient set name, or <c>null</c> if absent or stripped by Classic rules.</summary>
    public string? AncientSetName { get; init; }

    /// <summary>Gets the ancient set discriminator (0 if absent or stripped by Classic rules).</summary>
    public int AncientSetDiscriminator { get; init; }

    /// <summary>Gets the number of sockets on the item (0 if absent or stripped by Classic rules).</summary>
    public int SocketCount { get; init; }

    /// <summary>Gets a value indicating whether the item has at least one excellent option.</summary>
    public bool IsExcellent { get; init; }

    /// <summary>Gets a value indicating whether the item carries ancient set data (always <c>false</c> when stripped by Classic rules).</summary>
    public bool IsAncient { get; init; }

    /// <summary>Gets a value indicating whether the item has a harmony option (always <c>false</c> when stripped by Classic rules).</summary>
    public bool HasHarmonyOption { get; init; }

    /// <summary>Gets a value indicating whether the item has a level 380 guardian option (always <c>false</c> when stripped by Classic rules).</summary>
    public bool HasGuardianOption { get; init; }

    /// <summary>Gets the excellent options.</summary>
    public IReadOnlyList<InspectedItemOption> ExcellentOptions { get; init; } = [];

    /// <summary>Gets the ancient and ancient bonus options (empty when stripped by Classic rules).</summary>
    public IReadOnlyList<InspectedItemOption> AncientOptions { get; init; } = [];

    /// <summary>Gets the Jewel of Harmony options (empty when stripped by Classic rules).</summary>
    public IReadOnlyList<InspectedItemOption> HarmonyOptions { get; init; } = [];

    /// <summary>Gets the level 380 guardian options (empty when stripped by Classic rules).</summary>
    public IReadOnlyList<InspectedItemOption> GuardianOptions { get; init; } = [];

    /// <summary>Gets the socket and socket bonus options (empty when stripped by Classic rules).</summary>
    public IReadOnlyList<InspectedItemOption> SocketOptions { get; init; } = [];

    /// <summary>Gets any other options such as wing or mount options.</summary>
    public IReadOnlyList<InspectedItemOption> OtherOptions { get; init; } = [];
}
