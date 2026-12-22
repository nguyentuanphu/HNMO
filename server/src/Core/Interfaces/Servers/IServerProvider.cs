// <copyright file="IServerProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.ComponentModel;

/// <summary>Knows all servers.</summary>
public interface IServerProvider : INotifyPropertyChanged
{
    /// <summary>Gets the servers.</summary>
    ICollection<IManageableServer> Servers { get; }
}
