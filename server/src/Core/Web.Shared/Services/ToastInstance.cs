// <copyright file="ToastInstance.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.Threading;

/// <summary>Represents an active toast notification.</summary>
public sealed class ToastInstance : IDisposable
{
    /// <summary>Initializes a new instance of the <see cref="ToastInstance"/> class.</summary>
    /// <param name="level">The severity level.</param>
    /// <param name="message">The toast body message.</param>
    /// <param name="heading">The optional heading.</param>
    public ToastInstance(ToastLevel level, string message, string? heading)
    {
        this.Level = level;
        this.Message = message;
        this.Heading = heading;
    }

    /// <summary>Gets the toast identifier.</summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Gets the severity level.</summary>
    public ToastLevel Level { get; }

    /// <summary>Gets the toast message.</summary>
    public string Message { get; }

    /// <summary>Gets the optional toast heading.</summary>
    public string? Heading { get; }

    /// <summary>Gets or sets a value indicating whether the toast is fading out.</summary>
    public bool IsClosing { get; set; }

    /// <summary>Gets or sets the auto-close or fade-removal timer.</summary>
    internal Timer? Timer { get; set; }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Timer?.Dispose();
        this.Timer = null;
    }
}
