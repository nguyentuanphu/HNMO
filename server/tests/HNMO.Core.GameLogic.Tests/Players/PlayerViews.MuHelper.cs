// <copyright file="PlayerViews.MuHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.GameLogic.Views.MuHelper;

/// <summary>What the client is told about its helper.</summary>
internal sealed partial class PlayerViews : IMuHelperStatusUpdatePlugIn, IMuHelperConfigurationUpdatePlugIn
{
    /// <inheritdoc />
    ValueTask IMuHelperStatusUpdatePlugIn.StartAsync() => this.Write($"helper on {this.Player.MuHelper.LastPayment}");

    /// <inheritdoc />
    ValueTask IMuHelperStatusUpdatePlugIn.StopAsync() => this.Write("helper off");

    /// <inheritdoc />
    ValueTask IMuHelperStatusUpdatePlugIn.ConsumeMoneyAsync(uint money) => this.Write($"helper costs {money}");

    /// <inheritdoc />
    ValueTask IMuHelperConfigurationUpdatePlugIn.UpdateMuHelperConfigurationAsync(Memory<byte> data)
    {
        this.MuHelperSettings = data;
        return this.Write($"helper has {Convert.ToHexString(data.Span)}");
    }

    /// <summary>Gets the settings which were shown last, not as a copy.</summary>
    public Memory<byte> MuHelperSettings { get; private set; }
}
