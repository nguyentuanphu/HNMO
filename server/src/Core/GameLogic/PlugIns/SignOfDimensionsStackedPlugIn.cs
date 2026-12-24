// <copyright file="SignOfDimensionsStackedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Makes a Mirror of Dimensions of five Signs of Dimensions.</summary>
[Guid("6D2F8B41-0C7E-4A93-B15D-E84A3F29C706")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SignOfDimensionsStackedPlugIn_Name), Description = nameof(PlugInResources.SignOfDimensionsStackedPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SignOfDimensionsStackedPlugIn() : TicketStackedPlugInBase((14, 110), (14, 111));
