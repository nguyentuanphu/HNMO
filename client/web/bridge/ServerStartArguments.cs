// The start line and environment of the game server programs (Season 6.3, Season 9, Arena), from the host settings'
// GameAddress (owner decision 5 Dec 2026, VPS / public IP hosting):
//  - empty (the default): "-resolveIP:loopback", as before. Every player is told the address they reached this computer
//    on, which is right when the public IP is on this computer's network card (a VPS with its IP on the card) and on a LAN.
//  - "public" or a DNS name / IPv4 address: gateway mode, for a server behind a router or a cloud NAT whose public IP is
//    not on any network card here. The servers advertise that address (looked up again every GameAddressRefreshSeconds)
//    to players from the internet; this computer and the LAN are still told the address they used (the web bridge too).
using System.Globalization;
using HNMO.Interfaces;
using HNMO.Network;

internal static class ServerStartArguments
{
    public const string LoopbackArgument = "-resolveIP:loopback";

    /// <summary>Gets the arguments of a game server program for a GameAddress setting.</summary>
    public static string[] For(string? gameAddress) => ["-autostart", ResolveIpArgument(gameAddress), "-deamon"];

    /// <summary>Gets the -resolveIP argument: loopback when no (valid) address is set.</summary>
    public static string ResolveIpArgument(string? gameAddress)
    {
        if (!IsGatewayMode(gameAddress))
        {
            return LoopbackArgument;
        }

        var trimmed = gameAddress!.Trim();
        return trimmed.Equals("public", StringComparison.OrdinalIgnoreCase) ? "-resolveIP:public" : "-resolveIP:" + trimmed;
    }

    /// <summary>Gets a value indicating whether a GameAddress setting turns the gateway mode on.</summary>
    public static bool IsGatewayMode(string? gameAddress)
        => !string.IsNullOrWhiteSpace(gameAddress) && HostSettingsValidator.IsValidGameAddress(gameAddress);

    /// <summary>
    /// Sets the gateway mode and the refresh interval for a game server program. In the local default both are taken
    /// out, so that a value from this program's own environment can't turn the gateway mode on by accident.
    /// </summary>
    public static void ApplyEnvironment(IDictionary<string, string?> environment, string? gameAddress, int refreshSeconds)
    {
        if (!IsGatewayMode(gameAddress))
        {
            environment.Remove(AdvertisedAddressPolicy.GatewayModeVariable);
            environment.Remove(AdvertisedAddressRefresher.IntervalVariable);
            return;
        }

        environment[AdvertisedAddressPolicy.GatewayModeVariable] = "1";
        environment[AdvertisedAddressRefresher.IntervalVariable] = Math.Max(0, refreshSeconds).ToString(CultureInfo.InvariantCulture);
    }
}
