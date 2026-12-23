// <copyright file="HostWindow.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using HNMO.Tray;

/// <summary>The window: the same header, six sections, colours and texts as the Windows one.</summary>
internal sealed class HostWindow : Window
{
    private static readonly IBrush Dark = Brush.Parse("#111613");
    private static readonly IBrush Card = Brush.Parse("#191f1b");
    private static readonly IBrush CardInner = Brush.Parse("#1d251f");
    private static readonly IBrush ButtonBack = Brush.Parse("#37483c");
    private static readonly IBrush ButtonBorder = Brush.Parse("#6f8a77");
    private static readonly IBrush DangerBorder = Brush.Parse("#b5705c");
    private static readonly IBrush Line = Brush.Parse("#303b32");
    private static readonly IBrush Light = Brush.Parse("#edf1e9");
    private static readonly IBrush Muted = Brush.Parse("#a3b1a6");
    private static readonly IBrush Green = Brush.Parse("#9ed6ae");
    private static readonly IBrush GreenBack = Brush.Parse("#24372b");
    private static readonly IBrush Amber = Brush.Parse("#f1c67e");
    private static readonly IBrush AmberBack = Brush.Parse("#3a2f21");
    private static readonly IBrush NeutralBack = Brush.Parse("#29312b");
    private static readonly IBrush PrimaryText = Brush.Parse("#182019");

    private readonly string _root;
    private readonly string _language;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public HostWindow(string root, string language)
    {
        this._root = root;
        this._language = language;
        this.Title = "HNMO";
        this.Width = 1080;
        this.Height = 760;
        this.MinWidth = 800;
        this.MinHeight = 600;
        this.Background = Dark;
        this.Foreground = Light;
        this.FontSize = 13;
        using var icon = typeof(HostWindow).Assembly.GetManifestResourceStream("HNMO.HostWindow.HNMOIcon.png")!;
        this.Logo = new Bitmap(icon);
        this.Icon = new WindowIcon(this.Logo);
        this.Show(null, null);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += async (_, _) => await this.RefreshAsync().ConfigureAwait(true);
        this.Opened += async (_, _) =>
        {
            await this.RefreshAsync().ConfigureAwait(true);
            timer.Start();
        };
        this.Closed += (_, _) => timer.Stop();
    }

    private Bitmap Logo { get; }

    private static string Text(JsonElement? e, string name, string other = "—") =>
        e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? other : other;

    private static int? Number(JsonElement? e, string name) =>
        e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    private static bool Is(JsonElement? e, string name) =>
        e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static List<JsonElement> Items(JsonElement? e, string name) =>
        e is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray()] : [];

    private static TextBlock Say(string text, double size = 12, IBrush? brush = null, bool bold = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = brush ?? Light,
        FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
        TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Border Pill(string text, IBrush back, IBrush fore) => new()
    {
        Background = back,
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(10, 3),
        Margin = new Thickness(0, 0, 10, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Child = Say(text, 11.5, fore, true),
    };

    private static Border CardOf(IBrush back, params Control[] rows)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.AddRange(rows);
        return new Border { Background = back, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 12), Margin = new Thickness(0, 0, 0, 12), Child = stack };
    }

    private static WrapPanel Flow(params Control[] items)
    {
        var flow = new WrapPanel();
        flow.Children.AddRange(items);
        return flow;
    }

    private static Button Action(string text, char kind = 'n') => new()
    {
        Content = text,
        Background = kind == 'p' ? Green : ButtonBack,
        Foreground = kind == 'p' ? PrimaryText : Light,
        BorderBrush = kind == 'd' ? DangerBorder : kind == 'p' ? Green : ButtonBorder,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(12, 6),
        Margin = new Thickness(0, 0, 6, 6),
        FontSize = 12.5,
    };

    private string T(string en, string vi) => TrayState.L(en, vi, this._language);

    private async Task RefreshAsync()
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{TrayState.ReadPorts(this._root).WebPort}/api/control/host-window/summary");
            if (TrayState.ReadHostToken(this._root) is { Length: > 0 } token)
            {
                request.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
            }

            using var answer = await this._http.SendAsync(request).ConfigureAwait(true);
            if (!answer.IsSuccessStatusCode)
            {
                this.Show(null, TrayState.DescribeRequestFailure((int)answer.StatusCode, null, 10, this._language));
                return;
            }

            using var summary = JsonDocument.Parse(await answer.Content.ReadAsStringAsync().ConfigureAwait(true));
            this.Show(summary.RootElement, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            this.Show(null, TrayState.DescribeRequestFailure(0, ex, 10, this._language));
        }
    }

    private void Show(JsonElement? data, string? error)
    {
        var page = new DockPanel();
        void Dock(Control c, Dock side)
        {
            DockPanel.SetDock(c, side);
            page.Children.Add(c);
        }

        Dock(this.Header(data, error), Avalonia.Controls.Dock.Top);
        Dock(new Border { Padding = new Thickness(12, 4), Child = Say(TrayState.DeveloperCreditText(this._language) + this.T(" · HNMO Developments only develops the software; this server is run by its host.", " · HNMO Developments chỉ phát triển phần mềm; máy chủ này do chủ máy chủ vận hành."), 11, Muted) }, Avalonia.Controls.Dock.Bottom);
        Dock(this.Menu(), Avalonia.Controls.Dock.Left);
        page.Children.Add(new ScrollViewer { Content = this.Overview(data, error), Padding = new Thickness(6, 14, 18, 18) });
        this.Content = page;
    }

    private Border Header(JsonElement? data, string? error)
    {
        var name = Text(data, "gameName", "HNMO");
        var snapshot = Items(data, "snapshots").Cast<JsonElement?>().FirstOrDefault();
        var (badge, tone) = TrayState.ResolveHostBadge(data is null ? TrayStatus.Starting : TrayStatus.Ready, Is(data, "desktopReady"), Is(data, "webGame"), Is(data, "maintenanceMode"), this._language);
        var good = tone.Equals("healthy", StringComparison.OrdinalIgnoreCase);
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(Flow(
            new Image { Source = this.Logo, Width = 34, Height = 34, Margin = new Thickness(0, 0, 10, 0) },
            Pill("●  " + badge, good ? GreenBack : AmberBack, good ? Green : Amber),
            Say(name, 20, bold: true)));
        stack.Children.Add(Say($"{name} Host  ·  v{Text(data, "version")}  ·  {this.T("Uptime", "Hoạt động")}: {TrayState.FormatDuration(Number(snapshot, "uptimeSeconds"))}", 12, Muted));
        if (error is not null)
        {
            stack.Children.Add(Say(TrayState.SummaryErrorText(error, this._language), 12.5, Amber, true));
        }

        stack.Children.Add(Flow(
            Action(this.T("Admin panel", "Trang quản trị"), 'p'),
            Action(this.T("Web game", "Mở game web")),
            Action(this.T("▷ Start HNMO", "▷ Bật HNMO")),
            Action(this.T("↻ Restart HNMO", "↻ Khởi động lại HNMO")),
            Action(this.T("■ Stop HNMO", "■ Tắt HNMO"), 'd'),
            Action(this.T("⇧ Check for updates", "⇧ Kiểm tra cập nhật"))));
        return new Border { Padding = new Thickness(18, 10, 18, 4), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = stack };
    }

    private StackPanel Menu()
    {
        var menu = new StackPanel { Width = 160, Margin = new Thickness(10, 10, 6, 10), Spacing = 2 };
        (string En, string Vi)[] names = [("Overview", "Tổng quan"), ("Players", "Người chơi"), ("Seasons", "Season"), ("Connection", "Kết nối"), ("Events", "Sự kiện"), ("Settings", "Cài đặt")];
        foreach (var (en, vi) in names)
        {
            var first = menu.Children.Count == 0;
            menu.Children.Add(new Border { Background = first ? GreenBack : Dark, CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 7), Child = Say(this.T(en, vi), 13, first ? Green : Muted, first) });
        }

        return menu;
    }

    private StackPanel Overview(JsonElement? data, string? error)
    {
        var realms = Items(data, "realmStatuses");
        var ready = realms.Count(r => Text(r, "state") == "ready");
        var online = Items(data, "snapshots").Sum(s => Number(s, "onlineCount") ?? 0);
        var backup = Items(data, "backups").Cast<JsonElement?>().FirstOrDefault();
        var facts = new UniformGrid3(
            this.Fact(this.T("Players online", "Người chơi online"), online.ToString(), this.T("Across running realms", "Tổng các realm đang chạy")),
            this.Fact(this.T("Realms running", "Realm đang chạy"), $"{ready}/{realms.Count}", data is null ? this.T("Waiting for host status...", "Đang chờ trạng thái máy chủ...") : string.Empty),
            this.Fact(this.T("Last backup", "Sao lưu gần nhất"), backup is null ? "—" : TrayState.FormatBackupClockTime(Text(backup, "createdSydney")), this.T("Host local time", "Giờ trên máy host")));
        var rows = new List<Control>
        {
            Say(this.T("Seasons", "Season"), 15, bold: true),
        };
        rows.AddRange(realms.Select(this.Realm));
        if (realms.Count == 0)
        {
            rows.Add(Say(error is null ? this.T("Waiting for host status...", "Đang chờ trạng thái máy chủ...") : TrayState.SummaryErrorText(error, this._language), 12, Muted));
        }

        var quick = CardOf(
            Card,
            Say(this.T("Quick actions", "Thao tác nhanh"), 15, bold: true),
            Flow(
                Action(this.T($"☺ Online players ({online})", $"☺ Người chơi online ({online})")),
                Action(this.T("Message all", "Nhắn tất cả")),
                Action(this.T("↓ Back up now", "↓ Sao lưu ngay"), 'p'),
                Action(this.T("▤ Backup history & restore", "▤ Lịch sử sao lưu & khôi phục")),
                Action(this.T("◷ Schedule restart", "◷ Hẹn khởi động lại")),
                Action(this.T("≡ View logs", "≡ Xem nhật ký")),
                Action(this.T("Open save folder", "Mở thư mục lưu")),
                Action(this.T("Settings & Language (EN / VI)", "Cài đặt & Ngôn ngữ (EN / VI)"))));
        var stack = new StackPanel();
        stack.Children.AddRange([facts, CardOf(Card, [.. rows]), quick]);
        return stack;
    }

    private Border Fact(string title, string value, string below) =>
        CardOf(Card, Say(title, 12, Muted), Say(value, 24, bold: true), Say(below, 11.5, Muted));

    private Border Realm(JsonElement realm)
    {
        var state = Text(realm, "state", "off");
        var up = state is "ready" or "starting" or "restarting";
        var online = Number(realm, "onlineCount") ?? 0;
        var below = state == "ready"
            ? this.T($"{online} players online", $"{online} người chơi online")
            : up ? this.T("First start takes a few minutes", "Lần đầu khởi động mất vài phút") : this.T("Not accepting connections", "Chưa mở kết nối");
        var name = Say(Text(realm, "name"), 13.5, bold: true);
        name.Margin = new Thickness(0, 0, 10, 0);
        var card = CardOf(
            CardInner,
            Flow(name, Pill(TrayState.RealmStateLabel(state, Number(realm, "elapsedSeconds"), this._language), state == "ready" ? GreenBack : up ? AmberBack : NeutralBack, state == "ready" ? Green : up ? Amber : Muted), Say(below, 12, Muted)),
            Flow(Action(this.T("▷ Start", "▷ Bật")), Action(this.T("↻ Restart", "↻ Khởi động lại")), Action(this.T("■ Stop", "■ Dừng"), 'd')));
        card.Margin = default;
        return card;
    }

    private sealed class UniformGrid3 : Grid
    {
        public UniformGrid3(params Border[] cards)
        {
            this.ColumnDefinitions = new ColumnDefinitions("*,12,*,12,*");
            for (var i = 0; i < cards.Length; i++)
            {
                SetColumn(cards[i], i * 2);
                this.Children.Add(cards[i]);
            }
        }
    }
}
