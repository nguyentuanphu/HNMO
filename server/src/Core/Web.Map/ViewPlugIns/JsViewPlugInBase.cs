// <copyright file="JsViewPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map.ViewPlugIns;

using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>Base class for JS-backed map view plug-ins (§2.2).</summary>
public abstract class JsViewPlugInBase
{
    /// <summary>Initializes a new instance of the <see cref="JsViewPlugInBase"/> class.</summary>
    /// <param name="jsRuntime">The JS runtime.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="worldAccessor">The JS world accessor prefix (e.g. <c>window[appId].world</c>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    protected JsViewPlugInBase(IJSRuntime jsRuntime, ILogger logger, string worldAccessor, CancellationToken cancellationToken)
    {
        this.JsRuntime = jsRuntime;
        this.Logger = logger;
        this.WorldAccessor = worldAccessor;
        this.CancellationToken = cancellationToken;
    }

    /// <summary>Gets the JS runtime.</summary>
    protected IJSRuntime JsRuntime { get; }

    /// <summary>Gets the logger.</summary>
    protected ILogger Logger { get; }

    /// <summary>Gets the JS world accessor prefix.</summary>
    protected string WorldAccessor { get; }

    /// <summary>Gets the cancellation token.</summary>
    protected CancellationToken CancellationToken { get; }

    /// <summary>Gets the JS method name under <see cref="WorldAccessor"/>.</summary>
    protected abstract string JsMethodName { get; }

    /// <summary>Invokes the JS world method with <paramref name="args"/>.</summary>
    /// <param name="args">The JS arguments.</param>
    /// <returns>The task.</returns>
    protected async ValueTask InvokeAsync(params object?[] args)
    {
        if (this.CancellationToken.IsCancellationRequested)
        {
            return;
        }

        try
        {
            await this.JsRuntime.InvokeVoidAsync($"{this.WorldAccessor}.{this.JsMethodName}", this.CancellationToken, args).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or JSDisconnectedException or ObjectDisposedException)
        {
            this.Logger.LogDebug(ex, "Ignored JS invocation failure for {Method}.", this.JsMethodName);
        }
    }
}
