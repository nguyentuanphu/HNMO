// <copyright file="UpdateForSeasonSix.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests.Updates;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Updates;

/// <summary>An update which a new database of Season 6 runs, because all plug-ins are found.</summary>
[Guid("0C40D2A2-96BE-4703-BE10-D0F6A0C2A8C2")]
[PlugIn]
public sealed class UpdateForSeasonSix : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => "Season6";

    /// <inheritdoc />
    public override string Name => "Name||vi=Tên";

    /// <inheritdoc />
    public override string Description => $"There were settings: {this.HadSettings}";

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => true;

    /// <inheritdoc />
    public override int Version => 2;

    /// <inheritdoc />
    public override DateTime CreatedAt { get; } = new(2026, 8, 7, 16, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override DateTime UpdatedAt { get; } = new(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>Gets the version which was there before.</summary>
    public int? InstalledVersion { get; private set; }

    /// <summary>Gets a value indicating whether the plug-ins had their settings.</summary>
    public bool HadSettings { get; private set; }

    /// <summary>Adds an attribute.</summary>
    /// <param name="context">The context.</param>
    /// <param name="configuration">The configuration.</param>
    /// <param name="attribute">The attribute.</param>
    /// <returns>Whether it was added.</returns>
    public bool Add(IContext context, GameConfiguration configuration, AttributeDefinition attribute) => this.AddStatIfNotExists(context, configuration, attribute);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration, int? installedVersion)
    {
        this.InstalledVersion = installedVersion;
        return base.ApplyAsync(context, gameConfiguration, installedVersion);
    }

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        this.HadSettings = gameConfiguration.PlugInConfigurations.Count > 0;
        return default;
    }
}
