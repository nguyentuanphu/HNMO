// <copyright file="GameClientProfile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

using HNMO.Core.PlugIns;

/// <summary>A client of the game which can connect to a new server.</summary>
/// <param name="Number">The number for the fixed identifier.</param>
/// <param name="Season">The season.</param>
/// <param name="Episode">The episode.</param>
/// <param name="Language">The language.</param>
/// <param name="Version">The version, as the client sends it.</param>
/// <param name="SerialHash">The SHA-256 of the serial. The serial itself isn't in the code.</param>
/// <param name="Description">The description.</param>
public sealed record GameClientProfile(short Number, byte Season, byte Episode, ClientLanguage Language, string Version, string SerialHash, string Description)
{
    private const string NewSerialHash = "c3b0116e8f38df650690a486caf8f32498122bb499376fac44477061746a2e87";
    private const string ClassicSerialHash = "44f79626c5afa8b7f49511ef2ec6971d5be96291c10811aa87de7a62c7843df8";

    /// <summary>Gets the clients of Season 6. Season 9 and the Arena have the same.</summary>
    public static IReadOnlyList<GameClientProfile> SeasonSix { get; } =
    [
        new(0x104D, 6, 3, ClientLanguage.English, "10404", NewSerialHash, "HNMO (classic client)"),
        new(0x204D, 106, 3, ClientLanguage.English, "20404", NewSerialHash, "HNMO"),
    ];

    /// <summary>Gets the clients of Classic 0.97d.</summary>
    public static IReadOnlyList<GameClientProfile> Classic { get; } =
    [
        new(97, 0, 97, ClientLanguage.English, "09704", ClassicSerialHash, "Version 0.97d Client"),
        new(0x204D, 106, 3, ClientLanguage.English, "20404", NewSerialHash, "HNMO (Classic 0.97d)"),
    ];
}
