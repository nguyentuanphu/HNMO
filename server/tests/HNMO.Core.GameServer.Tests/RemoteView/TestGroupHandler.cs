// <copyright file="TestGroupHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>A handler which belongs to one player and to clients from season 6 on.</summary>
[PlugIn]
[Guid("6C1F2B0E-3E6B-4C27-8E0A-6D1B8C3F2A22")]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class TestGroupHandler : GroupPacketHandlerPlugIn, IPacketHandlerPlugIn
{
    private readonly IClientVersionProvider _client;

    /// <summary>Initializes a new instance of the <see cref="TestGroupHandler"/> class.</summary>
    /// <param name="client">The player.</param>
    /// <param name="manager">The plug-ins.</param>
    /// <param name="loggerFactory">Makes the loggers.</param>
    public TestGroupHandler(IClientVersionProvider client, PlugInManager manager, ILoggerFactory loggerFactory)
        : base(client, manager, loggerFactory)
    {
        this._client = client;
        Assert.That(Owners.TryAdd(client, this), Is.True);
    }

    /// <inheritdoc />
    public override byte Key => 0x91;

    /// <summary>Gets the handlers which are in use.</summary>
    internal static ConcurrentDictionary<IClientVersionProvider, TestGroupHandler> Owners { get; } = [];

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        Owners.TryRemove(this._client, out _);
        base.Dispose(disposing);
    }
}
