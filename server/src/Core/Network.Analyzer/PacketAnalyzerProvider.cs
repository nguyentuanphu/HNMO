// <copyright file="PacketAnalyzerProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

using HNMO.Interfaces;

/// <summary>Has one <see cref="PacketAnalyzer"/> for each kind of server. Each is made when it's first needed.</summary>
public sealed class PacketAnalyzerProvider : IDisposable
{
    private readonly Dictionary<PacketDefinitionSet, Lazy<PacketAnalyzer>> _analyzers = Enum.GetValues<PacketDefinitionSet>().ToDictionary(x => x, x => new Lazy<PacketAnalyzer>(() => new PacketAnalyzer(x)));

    /// <summary>Gets the analyzer for the packets of a server.</summary>
    /// <param name="serverId">The identifier of the server.</param>
    /// <returns>The analyzer.</returns>
    public PacketAnalyzer GetAnalyzer(int serverId) => this._analyzers[serverId switch
    {
        SpecialServerIds.ConnectServer => PacketDefinitionSet.ConnectServer,
        SpecialServerIds.ChatServer => PacketDefinitionSet.ChatServer,
        _ => PacketDefinitionSet.GameServer,
    }].Value;

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var analyzer in this._analyzers.Values.Where(x => x.IsValueCreated))
        {
            analyzer.Value.Dispose();
        }
    }
}
