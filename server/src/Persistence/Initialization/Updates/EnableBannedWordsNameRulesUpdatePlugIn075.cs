// <copyright file="EnableBannedWordsNameRulesUpdatePlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Enables the 1.0.8 banned and reserved words migration on version 0.75 databases.
/// </summary>
[PlugIn]
[Display(
    Name = nameof(HNMO.Persistence.Initialization.Properties.PlugInResources.EnableBannedWordsNameRulesUpdatePlugIn_Name),
    Description = nameof(HNMO.Persistence.Initialization.Properties.PlugInResources.EnableBannedWordsNameRulesUpdatePlugIn_Description),
    ResourceType = typeof(HNMO.Persistence.Initialization.Properties.PlugInResources))]
[Guid("8A3B9E70-5C1D-4E2A-9B01-7D4C2F8E1083")]
public class EnableBannedWordsNameRulesUpdatePlugIn075 : EnableBannedWordsNameRulesUpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => Version075.DataInitialization.Id;
}
