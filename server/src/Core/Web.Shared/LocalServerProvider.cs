// <copyright file="LocalServerProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

using System.ComponentModel;
using HNMO.Interfaces;

/// <summary><see cref="IServerProvider"/> wrapper over a local server list raising <see cref="PropertyChanged"/> (§2.1.4).</summary>
public sealed class LocalServerProvider(IList<IManageableServer> servers) : IServerProvider
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public IList<IManageableServer> Servers => servers;

    /// <summary>Notifies subscribers that the server collection changed.</summary>
    public void NotifyServersChanged()
        => this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.Servers)));
}
