// <copyright file="IFeaturePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Is a feature of the game which can be switched on and off.</summary>
[Guid("D786314A-4168-4FCF-93F8-A350AD0E752E")]
[PlugInPoint("Feature", "Is a feature of the game which can be switched on and off.")]
public interface IFeaturePlugIn
{
}
