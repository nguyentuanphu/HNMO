// <copyright file="ModelResources.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests.Properties;

using System.Resources;

/// <summary>
/// Stands for the texts of this project, like a generated resource class.
/// </summary>
internal class ModelResources
{
    public static ResourceManager ResourceManager { get; } = new(typeof(ModelResources));
}
