// <copyright file="App.axaml.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Avalonia application shell wiring macOS <c>hnmo://</c> URL activation events
/// (<see cref="IActivatableLifetime"/> / <see cref="ProtocolActivatedEventArgs"/>) and single-instance IPC.
/// </summary>
public sealed class App : Application
{
    private readonly string? _initialJoinUri;
    private readonly SingleInstanceJoinIpc? _singleInstanceIpc;
    private readonly CancellationTokenSource _ipcCts = new();
    private MainWindow? _mainWindow;

    /// <summary>
    /// Initializes a new instance of the <see cref="App"/> class.
    /// </summary>
    public App()
        : this(null, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="App"/> class with startup URI and IPC handle.
    /// </summary>
    /// <param name="initialJoinUri">Optional initial <c>hnmo://join?...</c> command-line argument.</param>
    /// <param name="singleInstanceIpc">Primary single-instance IPC handle if owned.</param>
    public App(string? initialJoinUri, SingleInstanceJoinIpc? singleInstanceIpc)
    {
        this._initialJoinUri = initialJoinUri;
        this._singleInstanceIpc = singleInstanceIpc;
    }

    /// <inheritdoc />
    public override void Initialize()
    {
        LauncherThemeColors.ApplyVietnameseTypography();
        AvaloniaXamlLoader.Load(this);
    }

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (this.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(initialJoinUri: this._initialJoinUri);
            this._mainWindow = window;
            desktop.MainWindow = window;

            if (this.TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
            {
                activatable.Activated += this.OnPlatformActivated;
            }

            if (this._singleInstanceIpc is not null)
            {
                _ = this.ListenForForwardedUrisAsync(this._singleInstanceIpc, this._ipcCts.Token);
            }

            desktop.Exit += (_, _) =>
            {
                this._ipcCts.Cancel();
                this._singleInstanceIpc?.Dispose();
                this._ipcCts.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnPlatformActivated(object? sender, ActivatedEventArgs args)
    {
        if (args.Kind == ActivationKind.OpenUri &&
            args is ProtocolActivatedEventArgs protocol &&
            protocol.Uri is { } uri)
        {
            var raw = uri.ToString();
            Dispatcher.UIThread.Post(() =>
            {
                this._mainWindow?.BringToFront();
                this._mainWindow?.HandleIncomingJoinUri(raw);
            });
        }
        else if (args.Kind == ActivationKind.Reopen)
        {
            Dispatcher.UIThread.Post(() => this._mainWindow?.BringToFront());
        }
    }

    private async Task ListenForForwardedUrisAsync(SingleInstanceJoinIpc ipc, CancellationToken cancellationToken)
    {
        try
        {
            await ipc.ListenAsync(
                raw =>
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        this._mainWindow?.BringToFront();
                        if (raw.StartsWith("hnmo://", StringComparison.OrdinalIgnoreCase))
                        {
                            this._mainWindow?.HandleIncomingJoinUri(raw);
                        }
                    });
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
