// <copyright file="SymbolOfKundunStackedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Makes a Lost Map of five Symbols of Kundun.</summary>
[Guid("F07A9CED-F43E-4824-9587-F5C3C3187A13")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SymbolOfKundunStackedPlugIn_Name), Description = nameof(PlugInResources.SymbolOfKundunStackedPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SymbolOfKundunStackedPlugIn() : TicketStackedPlugInBase((14, 29), (14, 28));
