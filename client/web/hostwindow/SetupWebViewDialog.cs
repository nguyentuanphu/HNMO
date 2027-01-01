// <copyright file="SetupWebViewDialog.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using HNMO.Tray;

/// <summary>
/// Hosts the local AdminPanel setup flow inside an embedded <see cref="NativeWebView"/> (MIT
/// <c>Avalonia.Controls.WebView</c> 12.1.2: <c>WKWebView</c> on macOS, <c>WebKitGTK</c> on Linux).
/// Enforces <see cref="HostSetupFlow.ClassifyNavigation"/> so only loopback admin routes load
/// embedded; Google sign-in and external URLs open in the normal system browser. Falls back cleanly
/// to the browser if the system web view cannot initialize (e.g., Linux without WebKitGTK).
/// </summary>
internal sealed class SetupWebViewDialog : Window
{
    private readonly Uri _initialUri;
    private readonly int _expectedAdminPort;
    private readonly Func<string> _language;
    private readonly string _saveDirectory;
    private readonly Panel _host = new();
    private readonly TextBlock _statusText;
    private NativeWebView? _webView;
    private bool _closed;

    public SetupWebViewDialog(Uri initialUri, int expectedAdminPort, Func<string> language, string saveDirectory)
    {
        this._initialUri = initialUri;
        this._expectedAdminPort = expectedAdminPort;
        this._language = language;
        this._saveDirectory = saveDirectory;
        bool vi = IsVi();

        this.Title = HostSetupFlow.Text.SetupTitle(vi);
        this.Width = 960;
        this.Height = 720;
        this.MinWidth = 640;
        this.MinHeight = 480;
        this.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this.Background = Ui.Dark;
        this.Foreground = Ui.Light;

        this._statusText = Ui.Text(string.Empty, 12, Ui.Muted);
        var openBrowserBtn = Ui.Button(HostSetupFlow.Text.OpenInBrowserButton(vi));
        openBrowserBtn.Click += async (_, _) => await HostSystem.OpenAsync(this._initialUri.ToString()).ConfigureAwait(true);

        var laterBtn = Ui.Button(vi ? "Để sau" : "Later");
        laterBtn.Click += (_, _) =>
        {
            HostSetupFlow.MarkChecklistDismissed(this._saveDirectory);
            this.Close();
        };

        var topBar = new Border
        {
            Padding = new Thickness(12, 8),
            Background = Ui.Card,
            BorderBrush = Ui.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = DockRow(this._statusText, Ui.Flow(openBrowserBtn, laterBtn)),
        };

        var root = new DockPanel();
        DockPanel.SetDock(topBar, Dock.Top);
        root.Children.Add(topBar);
        root.Children.Add(this._host);
        this.Content = root;

        this.Closed += (_, _) =>
        {
            this._closed = true;
            if (this._webView is not null)
            {
                this._webView.NavigationStarted -= this.OnNavigationStarted;
                this._webView = null;
            }
        };

        this.TryMountWebView();
    }

    private bool IsVi() => string.Equals(this._language(), "vi", StringComparison.OrdinalIgnoreCase);

    private static DockPanel DockRow(Control left, Control right)
    {
        var panel = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        panel.Children.Add(right);
        panel.Children.Add(left);
        return panel;
    }

    private void TryMountWebView()
    {
        bool vi = this.IsVi();
        try
        {
            var embeddedUri = WithEmbeddedQuery(this._initialUri);
            var view = new NativeWebView
            {
                Source = embeddedUri,
            };
            view.NavigationStarted += this.OnNavigationStarted;
            this._webView = view;
            this._host.Children.Clear();
            this._host.Children.Add(view);
            this._statusText.Text = embeddedUri.ToString();
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or DllNotFoundException or TypeInitializationException or InvalidOperationException or NotSupportedException)
        {
            this.ShowFallback(
                HostSetupFlow.Text.WebViewMissingTitle(vi),
                vi
                    ? "Máy tính chưa có WebKitGTK hoặc không khởi tạo được khung thiết lập nhúng. Hãy bấm Mở trong trình duyệt để tiếp tục."
                    : "WebKitGTK is missing or the embedded setup view could not start. Click Open in browser to continue setup without getting stuck.",
                ex.Message);
        }
    }

    private static Uri WithEmbeddedQuery(Uri uri)
    {
        if (uri.Query.Contains("embedded=1", StringComparison.OrdinalIgnoreCase))
        {
            return uri;
        }

        var separator = string.IsNullOrEmpty(uri.Query) ? "?" : "&";
        return new Uri($"{uri.Scheme}://{uri.Authority}{uri.AbsolutePath}{uri.Query}{separator}embedded=1{uri.Fragment}");
    }

    private void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        if (this._closed || e.Request is null)
        {
            return;
        }

        var decision = HostSetupFlow.ClassifyNavigation(e.Request, this._expectedAdminPort);
        if (decision == SetupNavigationTarget.AllowedEmbedded)
        {
            this._statusText.Text = e.Request.ToString();
            return;
        }

        e.Cancel = true;
        string targetUrl = e.Request.ToString();
        bool vi = this.IsVi();
        Dispatcher.UIThread.Post(async () =>
        {
            await HostSystem.OpenAsync(targetUrl).ConfigureAwait(true);
            if (decision == SetupNavigationTarget.GoogleOAuthExternal && !this._closed)
            {
                this.ShowFallback(
                    HostSetupFlow.Text.WaitingGoogleTitle(vi),
                    vi
                        ? "Trình duyệt đã được mở để đăng nhập Google an toàn. Quá trình đăng nhập sẽ hoàn tất trong trình duyệt (chưa tự chuyển bước trong cửa sổ này). Bạn có thể bấm Để sau hoặc dùng mật khẩu tại đây."
                        : "Your browser was opened for secure Google sign-in. Sign-in finishes in your browser (automatic return inside this window is coming next). Click Later to close or use a password here instead.",
                    null,
                    showUsePassword: true);
            }
        });
    }

    private void ShowFallback(string title, string body, string? detail, bool showUsePassword = false)
    {
        bool vi = this.IsVi();
        var openBtn = Ui.Button(HostSetupFlow.Text.OpenInBrowserButton(vi), ButtonKind.Primary);
        openBtn.Click += async (_, _) => await HostSystem.OpenAsync(this._initialUri.ToString()).ConfigureAwait(true);

        var actions = Ui.Flow(openBtn);
        if (showUsePassword)
        {
            var retryBtn = Ui.Button(HostSetupFlow.Text.CancelWaitButton(vi));
            retryBtn.Click += (_, _) => this.TryMountWebView();
            actions.Children.Add(retryBtn);
        }

        var laterBtn = Ui.Button(vi ? "Để sau" : "Later");
        laterBtn.Click += (_, _) =>
        {
            HostSetupFlow.MarkChecklistDismissed(this._saveDirectory);
            this.Close();
        };
        actions.Children.Add(laterBtn);

        var items = new List<Control>
        {
            Ui.Text(title, 18, bold: true),
            Ui.Text(body, 13, Ui.Muted),
            actions,
        };
        if (!string.IsNullOrWhiteSpace(detail))
        {
            items.Add(Ui.Text(detail, 11.5, Ui.Muted));
        }

        this._host.Children.Clear();
        this._host.Children.Add(new Border
        {
            Padding = new Thickness(28),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            MaxWidth = 560,
            Child = Ui.CardOf(Ui.Card, [.. items]),
        });
    }
}
