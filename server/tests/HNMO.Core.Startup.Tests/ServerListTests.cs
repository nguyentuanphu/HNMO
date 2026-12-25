// <copyright file="ServerListTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.Interfaces;

/// <summary>Tests for <see cref="ServerList"/>.</summary>
[TestFixture]
internal sealed class ServerListTests
{
    /// <summary>Each change gives a new list and is told; a list which somebody has never changes.</summary>
    [Test]
    public void Changes()
    {
        var list = new ServerList();
        var told = 0;
        list.PropertyChanged += (sender, e) => told += e.PropertyName == nameof(IServerProvider.Servers) && sender == list ? 1 : 0;
        var (first, second) = (FakeServer<IGameServer>.Make(1, []).Server, FakeServer<IGameServer>.Make(2, []).Server);
        list.Add(first);
        var before = list.Servers;
        list.Add(second);
        list.Add(second);
        Assert.That((told, before.Count), Is.EqualTo((2, 1)));
        Assert.That(list.Servers, Is.EqualTo(new[] { first, second }));
        list.Remove(first);
        list.Remove(first);
        Assert.That(told, Is.EqualTo(3));
        Assert.That(list.Servers, Is.EqualTo(new[] { second }));
        Assert.That(() => list.Servers.Add(first), Throws.TypeOf<NotSupportedException>());
    }
}
