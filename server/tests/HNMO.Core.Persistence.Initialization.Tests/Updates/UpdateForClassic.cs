// <copyright file="UpdateForClassic.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests.Updates;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Updates;

/// <summary>An update which the first data of Classic has already.</summary>
[Guid("0C40D2A2-96BE-4703-BE10-D0F6A0C2A8C3")]
[PlugIn]
public sealed class UpdateForClassic : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => "0.97d";

    /// <inheritdoc />
    public override string Name => "Classic";

    /// <inheritdoc />
    public override string Description => "Included";

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt { get; } = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration) => throw new InvalidOperationException("It must not run.");
}
