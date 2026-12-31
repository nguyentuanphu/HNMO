// <copyright file="DeveloperFolderPortPlannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Generic;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Startup;
using NUnit.Framework;

/// <summary>
/// Tests for <see cref="DeveloperFolderPortPlanner"/> and runtime port-offset shifting across
/// ConnectServer, GameServer, and ChatServer for multiple folders on one developer computer.
/// </summary>
[TestFixture]
public sealed class DeveloperFolderPortPlannerTests
{
    /// <summary>
    /// Verifies that <see cref="DeveloperFolderPortPlanner.FindFreeOffset"/> returns <c>0</c> when default
    /// ports are free, and steps by <c>1000</c> when any web/admin/connect/game/chat port is occupied.
    /// </summary>
    [Test]
    public void FindFreeOffset_StepsPastOccupiedGameChatOrWebPorts()
    {
        Assert.That(DeveloperFolderPortPlanner.FindFreeOffset(new HashSet<int>()), Is.EqualTo(0));

        // Folder 1 occupies default GameServer or ChatServer port -> folder 2 gets +1000.
        Assert.That(DeveloperFolderPortPlanner.FindFreeOffset(new HashSet<int> { 45901 }), Is.EqualTo(1000));
        Assert.That(DeveloperFolderPortPlanner.FindFreeOffset(new HashSet<int> { 45980 }), Is.EqualTo(1000));
        Assert.That(DeveloperFolderPortPlanner.FindFreeOffset(new HashSet<int> { 46080 }), Is.EqualTo(1000));

        // Folders 1 and 2 occupy 8080 and 46980 -> folder 3 gets +2000.
        Assert.That(DeveloperFolderPortPlanner.FindFreeOffset(new HashSet<int> { 8080, 46980 }), Is.EqualTo(2000));
    }

    /// <summary>
    /// Verifies that <see cref="ChatServerDefinitionExtensions.ConvertToSettings"/> and
    /// <see cref="ConnectServerContainer.ResolveClientListenerPort"/> apply the runtime folder offset
    /// without mutating stored configuration entities.
    /// </summary>
    [Test]
    public void RuntimePortOffset_ShiftsChatAndConnectServerWithoutMutatingConfig()
    {
        var chatDef = new ChatServerDefinition();
        var chatEp = new ChatServerEndpoint
        {
            NetworkPort = 45980,
            Client = new GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        chatDef.Endpoints.Add(chatEp);

        var settings = chatDef.ConvertToSettings(runtimePortOffset: 1000);
        Assert.That(settings.Endpoints[0].NetworkPort, Is.EqualTo(46980));
        Assert.That(chatEp.NetworkPort, Is.EqualTo(45980));

        var connectPort = ConnectServerContainer.ResolveClientListenerPort(44406, hostConnectServerPort: null, seasonOffset: 0, runtimePortOffset: 1000);
        Assert.That(connectPort, Is.EqualTo(45406));

        Assert.That(DeveloperFolderPortPlanner.ResolveRuntimePortOffset(name => name == "HNMO_PORT_OFFSET" ? "2000" : null), Is.EqualTo(2000));
        Assert.That(DeveloperFolderPortPlanner.ResolveRuntimePortOffset(_ => "invalid"), Is.EqualTo(0));
    }
}
