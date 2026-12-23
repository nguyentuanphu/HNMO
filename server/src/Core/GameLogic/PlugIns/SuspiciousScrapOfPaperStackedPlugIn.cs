// <copyright file="SuspiciousScrapOfPaperStackedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Makes an order of five Suspicious Scraps of Paper.</summary>
[Guid("E1A74C92-8B35-4F0D-9D26-3C5B8E1F7A40")]
[PlugIn]
public class SuspiciousScrapOfPaperStackedPlugIn() : TicketStackedPlugInBase((14, 101), (14, 102));
