// <copyright file="ServerList.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.ComponentModel;
using HNMO.Interfaces;

/// <summary>All servers of this program.</summary>
public sealed class ServerList : IServerProvider
{
    private readonly System.Threading.Lock _lock = new();
    private volatile IManageableServer[] _servers = [];

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets the servers. The list never changes; there is a new one after each change.</summary>
    public IList<IManageableServer> Servers => Array.AsReadOnly(this._servers);

    /// <summary>Adds a server, if it isn't there.</summary>
    /// <param name="server">The server.</param>
    public void Add(IManageableServer server) => this.Change(x => x.Contains(server) ? x : [.. x, server]);

    /// <summary>Removes a server.</summary>
    /// <param name="server">The server.</param>
    public void Remove(IManageableServer server) => this.Change(x => x.Contains(server) ? [.. x.Where(other => !ReferenceEquals(other, server))] : x);

    private void Change(Func<IManageableServer[], IManageableServer[]> change)
    {
        lock (this._lock)
        {
            var old = this._servers;
            this._servers = change(old);
            if (ReferenceEquals(old, this._servers))
            {
                return;
            }
        }

        this.PropertyChanged?.Invoke(this, new(nameof(this.Servers)));
    }
}
