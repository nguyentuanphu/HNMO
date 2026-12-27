// <copyright file="AntiCheatSignal.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

/// <summary>The bot-like play signals, as saved, and their names for the host.</summary>
public static class AntiCheatSignal
{
    /// <summary>Attacks at a machine's rhythm.</summary>
    public const string RoboticCadence = "RoboticCadence";

    /// <summary>Far more packets than play needs, for several windows in a row.</summary>
    public const string PacketFlood = "PacketFlood";

    /// <summary>The same attack rhythm for hours without auto play.</summary>
    public const string UnattendedLoop = "UnattendedLoop";

    /// <summary>More game windows on one computer than allowed.</summary>
    public const string MultiWindow = "MultiWindowCorrelation";

    /// <summary>Gets a signal's name.</summary>
    /// <param name="signal">The signal.</param>
    /// <param name="vietnamese">Whether the name is Vietnamese (else English).</param>
    /// <returns>The name; an unknown signal as it is.</returns>
    public static string NameOf(string signal, bool vietnamese) => signal switch
    {
        RoboticCadence => vietnamese ? "Nhịp đánh như máy" : "Robotic attack rhythm",
        PacketFlood => vietnamese ? "Gói tin dồn dập" : "Packet flood",
        UnattendedLoop => vietnamese ? "Treo máy lặp lại" : "Unattended loop",
        MultiWindow => vietnamese ? "Quá nhiều cửa sổ trên một máy" : "Too many windows on one computer",
        _ => signal,
    };
}
