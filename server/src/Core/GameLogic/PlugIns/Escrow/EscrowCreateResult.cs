// <copyright file="EscrowCreateResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Outcome of <see cref="EscrowContractsPlugIn.CreateContractValidated"/>.</summary>
public sealed record EscrowCreateResult
{
    /// <summary>Gets a value indicating whether the contract was created.</summary>
    public bool Success => this.Error == EscrowCreateError.None && this.Contract is not null;

    /// <summary>Gets the validation error, or <see cref="EscrowCreateError.None"/> on success.</summary>
    public EscrowCreateError Error { get; init; }

    /// <summary>Gets the English message.</summary>
    public string MessageEn { get; init; } = string.Empty;

    /// <summary>Gets the Vietnamese message.</summary>
    public string MessageVi { get; init; } = string.Empty;

    /// <summary>Gets the created contract view on success.</summary>
    public EscrowCreatedView? Contract { get; init; }

    /// <summary>Creates a failure result.</summary>
    /// <param name="error">The error code.</param>
    /// <param name="messageEn">The English error message.</param>
    /// <param name="messageVi">The Vietnamese error message.</param>
    /// <returns>The failure result.</returns>
    public static EscrowCreateResult Fail(EscrowCreateError error, string messageEn, string messageVi)
        => new() { Error = error, MessageEn = messageEn, MessageVi = messageVi };

    /// <summary>Creates a success result.</summary>
    /// <param name="view">The created contract view.</param>
    /// <returns>The success result.</returns>
    public static EscrowCreateResult Ok(EscrowCreatedView view)
        => new()
        {
            Error = EscrowCreateError.None,
            Contract = view,
            MessageEn = $"Contract {view.Id} created.",
            MessageVi = $"Đã tạo hợp đồng {view.Id}.",
        };
}
