// <copyright file="PlayerViews.Login.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.GameLogic.Views.Login;

/// <content>What the client is told about logins.</content>
internal sealed partial class PlayerViews : IShowLoginResultPlugIn, ILogoutPlugIn, IHnmoBanNoticeViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowLoginResultAsync(LoginResult loginResult) => this.Write($"login {loginResult}");

    /// <inheritdoc />
    public ValueTask LogoutAsync(LogoutType logoutType) => this.Write($"logout {logoutType}");

    /// <inheritdoc />
    public ValueTask SendBanNoticeAsync(string json) => this.Write($"notice {json}");
}
