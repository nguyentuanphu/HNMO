// <copyright file="SymbolOfKundunStackedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Makes a Lost Map of five Symbols of Kundun.</summary>
[Guid("F07A9CED-F43E-4824-9587-F5C3C3187A13")]
[PlugIn]
public class SymbolOfKundunStackedPlugIn() : TicketStackedPlugInBase((14, 29), (14, 28));
