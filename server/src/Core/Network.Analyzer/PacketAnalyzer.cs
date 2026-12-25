// <copyright file="PacketAnalyzer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>Finds out which packet some bytes are, and what they say.</summary>
public sealed partial class PacketAnalyzer : IDisposable
{
    /// <summary>The version of the clients with extended packets.</summary>
    public const int ExtendedVersion = 10603;

    private const int UsualVersion = 100;

    private readonly ILookup<(byte Type, byte Code), PacketDefinition> _definitions;

    /// <summary>Initializes a new instance of the <see cref="PacketAnalyzer"/> class.</summary>
    /// <param name="set">The kind of server.</param>
    public PacketAnalyzer(PacketDefinitionSet set = PacketDefinitionSet.GameServer)
        : this(PacketDefinitionReader.Read(set))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PacketAnalyzer"/> class.</summary>
    /// <param name="definitions">The packets which it knows.</param>
    public PacketAnalyzer(IEnumerable<PacketDefinition> definitions)
        => this._definitions = definitions.OrderBy(x => x.Version).ToLookup(x => (x.Type, x.Code));

    /// <summary>Gets the version of a client as one number.</summary>
    /// <param name="season">The season.</param>
    /// <param name="episode">The episode.</param>
    /// <returns>The number.</returns>
    public static int GetVersionValue(byte season, byte episode) => (season * 100) + episode;

    /// <summary>Gets the version for which a packet is made. Its name ends with it.</summary>
    /// <param name="name">The name of the packet.</param>
    /// <returns>The version as one number.</returns>
    public static int GetVersionOfName(string name)
        => name.EndsWith("Extended", StringComparison.Ordinal) ? ExtendedVersion
            : NameWithVersion().Match(name) is { Success: true } match ? int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture)
            : UsualVersion;

    /// <summary>Finds the definition of a packet.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="clientVersion">The version of the client as one number, if it's known.</param>
    /// <returns>The definition; <c>null</c> if the packet isn't known.</returns>
    public PacketDefinition? ExtractPacketDefinition(Packet packet, int? clientVersion = null)
    {
        var candidates = this._definitions[(packet.Type, packet.Code)]
            .Where(x => (x.ToServer is null || x.ToServer == packet.ToServer) && (x.SubCode is null || x.SubCode == packet.SubCode))
            .ToList();
        if (candidates.Count < 2)
        {
            return candidates.FirstOrDefault();
        }

        if (clientVersion is { } version && candidates.Find(x => x.Version == version) is { } exact)
        {
            return exact;
        }

        var sameLength = candidates.FindAll(x => x.Length == packet.Size);
        if (sameLength.Count == 1)
        {
            return sameLength[0];
        }

        return GetNewest(sameLength.FindAll(x => HasDefaultValues(x, packet)), clientVersion) ?? GetNewest(candidates, clientVersion) ?? candidates[0];
    }

    /// <summary>Describes a packet with its values.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="clientVersion">The version of the client as one number, if it's known.</param>
    /// <returns>The description, with a line for each value.</returns>
    /// <remarks>Unconfirmed: the layout of the text.</remarks>
    public string ExtractInformation(Packet packet, int? clientVersion = null)
        => this.ExtractPacketDefinition(packet, clientVersion) is { } definition
            ? PacketDescription.Create(packet, definition, (clientVersion ?? definition.Version) == ExtendedVersion)
            : packet.Data;

    /// <inheritdoc />
    public void Dispose()
    {
        // The definitions are part of the program, so that no files are watched.
    }

    private static PacketDefinition? GetNewest(List<PacketDefinition> definitions, int? clientVersion) => definitions.FindLast(x => !(x.Version > clientVersion));

    private static bool HasDefaultValues(PacketDefinition definition, Packet packet)
        => definition.Fields.TakeWhile(x => x.DefaultValue is not null).All(x => PacketDescription.ReadNumber(packet.Bytes.Span, x) == x.DefaultValue);

    [GeneratedRegex("^[A-Za-z]+?([0-9]{3})$")]
    private static partial Regex NameWithVersion();
}
