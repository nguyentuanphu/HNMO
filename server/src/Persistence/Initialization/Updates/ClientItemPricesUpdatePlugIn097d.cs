// <copyright file="ClientItemPricesUpdatePlugIn097d.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// The same prices as <see cref="ClientItemPricesUpdatePlugIn"/> for databases of Classic 0.97d.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("7E1B64D2-93AF-4C58-B0D7-2A6C8F15E943")]
public class ClientItemPricesUpdatePlugIn097d : ClientItemPricesUpdatePlugIn
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;
}
