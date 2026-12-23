// <copyright file="Program.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

/// <summary>The host window for Linux (first step: header and overview, read only).</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args) =>
        AppBuilder.Configure(() => new HostWindowApp(args)).UsePlatformDetect().StartWithClassicDesktopLifetime(args);

    private sealed class HostWindowApp(string[] args) : Application
    {
        public override void Initialize()
        {
            this.RequestedThemeVariant = ThemeVariant.Dark;
            this.Styles.Add(new FluentTheme());
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (this.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.MainWindow = new HostWindow(args.FirstOrDefault() ?? AppContext.BaseDirectory, args.ElementAtOrDefault(1) ?? "en");
            }

            base.OnFrameworkInitializationCompleted();
        }
    }
}
