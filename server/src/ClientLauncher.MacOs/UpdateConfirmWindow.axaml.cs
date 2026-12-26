// <copyright file="UpdateConfirmWindow.axaml.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Confirmation modal prompted before applying a client update.
/// </summary>
public sealed partial class UpdateConfirmWindow : Window
{
    /// <summary>
    /// Initializes a new instance of the <see cref="UpdateConfirmWindow"/> class for XAML designer use.
    /// </summary>
    public UpdateConfirmWindow()
        : this(ServerCatalog.GetAssemblyVersion(typeof(UpdateConfirmWindow).Assembly), "0 MB", LauncherLanguage.English)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="UpdateConfirmWindow"/> class.
    /// </summary>
    /// <param name="targetVersion">Target update version string.</param>
    /// <param name="sizeSummary">Formatted download size label.</param>
    /// <param name="language">UI language.</param>
    /// <param name="palette">Optional active brand palette.</param>
    public UpdateConfirmWindow(string targetVersion, string sizeSummary, LauncherLanguage language, LauncherBrandPalette? palette = null)
    {
        this.InitializeComponent();
        this.Title = LauncherLocalization.Get("UpdateModalTitle", language);

        if (this.FindControl<TextBlock>("MessageLabel") is { } msg)
        {
            msg.Text = LauncherLocalization.Get("UpdateModalMessage", language, targetVersion, sizeSummary);
        }

        if (this.FindControl<Button>("CancelButton") is { } cancel)
        {
            cancel.Content = LauncherLocalization.Get("SettingsCancel", language);
            cancel.Click += (_, _) => this.Close(false);
        }

        if (this.FindControl<Button>("UpdateButton") is { } update)
        {
            update.Content = LauncherLocalization.Get("UpdateModalProceed", language);
            update.Click += (_, _) => this.Close(true);
        }

        LauncherThemeColors.ApplyWindowPalette(this, palette ?? LauncherBrandPalette.Default);
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
