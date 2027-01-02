// <copyright file="HostWindow.Show.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.Globalization;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using HNMO.Tray;

/// <content>Shows what HNMO reports.</content>
internal sealed partial class HostWindow
{
    private readonly List<string> _recent = [];
    private readonly Dictionary<string, string> _shown = [];
    private readonly List<(string Season, Pill Pill, TextBlock Below)> _realmStates = [];
    private readonly Dictionary<string, CheckBox> _switchBoxes = new(StringComparer.OrdinalIgnoreCase);

    internal void ApplySummary(JsonElement summary)
    {
        this._data = HostData.Read(summary, this._data);
        this._summaryError = null;
        this._title.Text = this.Title = this._data.GameName;
        this.ApplyBrand(this._data);
        this.ShowAll();
    }

    internal void ApplyBrand(HostData data)
    {
        this._windowTheme = HostWindowTheme.NormalizePresetKey(data.WindowTheme);
        this._hasCustomBrand = data.HasCustomBrand;
        this._themeHint.IsVisible = data.HasCustomBrand;
        var key = $"{data.AccentColor}|{data.BackgroundColor}|{data.PanelColor}|{data.TextColor}";
        if (!string.Equals(this._themeKey, key, StringComparison.Ordinal))
        {
            this._themeKey = key;
            this.ApplyTheme(HostWindowTheme.Resolve(data.AccentColor, data.BackgroundColor, data.PanelColor, data.TextColor));
        }
        else
        {
            this.ApplyThemeButtons();
        }

        this.ApplyLogo(data.LogoUrl);
    }

    private void CaptureInitialThemeRoles(Control? control)
    {
        if (control is null || control is ProgressBar or Image)
        {
            return;
        }

        if (control is Border border && border.Tag is not ThemeRole && border.Background is ISolidColorBrush sb)
        {
            var cardColor = ((ISolidColorBrush)Ui.Card).Color;
            var innerColor = ((ISolidColorBrush)Ui.CardInner).Color;
            var darkColor = ((ISolidColorBrush)Ui.Dark).Color;
            this._themeRoles[border] = sb.Color == cardColor
                ? ThemeRole.Card
                : sb.Color == innerColor
                    ? ThemeRole.Inner
                    : sb.Color == darkColor
                        ? ThemeRole.Window
                        : ThemeRole.Fixed;
        }
        else if (control is Button button && button.Tag is ButtonKind kind)
        {
            this._themeRoles[button] = kind switch
            {
                ButtonKind.Primary => ThemeRole.ButtonPrimary,
                ButtonKind.Danger => ThemeRole.ButtonDanger,
                _ => ThemeRole.ButtonNormal,
            };
        }
        else if (control is CheckBox or RadioButton)
        {
            this._themeRoles[control] = ThemeRole.TextPrimary;
        }
        else if (control is TextBlock tb && tb.Foreground is ISolidColorBrush fg)
        {
            var c = fg.Color;
            var isFixed = c == ((ISolidColorBrush)Ui.Amber).Color
                || c == ((ISolidColorBrush)Ui.Red).Color
                || c == ((ISolidColorBrush)Ui.Green).Color
                || c == ((ISolidColorBrush)Ui.NoticeLight).Color;
            if (isFixed)
            {
                this._themeRoles[tb] = ThemeRole.Fixed;
            }
            else if (c == ((ISolidColorBrush)Ui.Muted).Color)
            {
                this._themeRoles[tb] = ThemeRole.TextMuted;
            }
            else if (c == ((ISolidColorBrush)Ui.Light).Color)
            {
                var onWindow = tb.Parent is Control parent
                    && this._themeRoles.TryGetValue(parent, out var parentRole)
                    && parentRole == ThemeRole.Window;
                this._themeRoles[tb] = onWindow ? ThemeRole.TextOnWindow : ThemeRole.TextPrimary;
            }
        }

        if (control is Panel panel)
        {
            if (panel.Background is ISolidColorBrush pb && pb.Color == ((ISolidColorBrush)Ui.Dark).Color)
            {
                this._themeRoles[panel] = ThemeRole.Window;
            }

            foreach (var child in panel.Children)
            {
                this.CaptureInitialThemeRoles(child);
            }
        }
        else if (control is Decorator dec)
        {
            this.CaptureInitialThemeRoles(dec.Child);
        }
        else if (control is ContentControl cc && cc.Content is Control contentCtrl)
        {
            this.CaptureInitialThemeRoles(contentCtrl);
        }
    }

    private void ApplyTheme(HostWindowTheme next)
    {
        this._theme = next;
        this.RequestedThemeVariant = Ui.IsLightRgb(next.BgWindow) ? ThemeVariant.Light : ThemeVariant.Dark;
        var nextWindow = Ui.ToBrush(next.BgWindow);
        var nextCard = Ui.ToBrush(next.BgCard);
        var nextInner = Ui.ToBrush(next.BgInner);
        var nextLine = Ui.ToBrush(next.BorderLine);
        var nextLight = Ui.ToBrush(next.TextPrimary);
        var nextOnWindow = Ui.ToBrush(next.TextOnWindow);
        var nextMuted = Ui.ToBrush(next.TextMuted);

        this.Background = nextWindow;
        this.Foreground = nextOnWindow;
        this.ApplyThemeToAvaloniaTree(
            this.Content as Control,
            next,
            nextWindow,
            nextCard,
            nextInner,
            nextLine,
            nextLight,
            nextOnWindow,
            nextMuted);
        Ui.Style(this._english, this.Language == "vi" ? ButtonKind.Normal : ButtonKind.Primary, next);
        Ui.Style(this._vietnamese, this.Language == "vi" ? ButtonKind.Primary : ButtonKind.Normal, next);
        this.ApplyThemeButtons(next);
        this._startBar.Foreground = Ui.GreenFor(next);
        this._startBar.Background = Ui.TrackFor(next);
        this._statusLine.Foreground = Ui.AmberFor(next);
        this._outsideResult.Foreground = Ui.AmberFor(next);
        this._relayText.Foreground = Ui.NoticeForeFor(next);
        this._countdownText.Foreground = Ui.NoticeForeFor(next);
        this._errorText.Foreground = Ui.RedFor(next);
        foreach (var hint in this._lockHints)
        {
            hint.Foreground = Ui.AmberFor(next);
        }

        this._footerBorder.Background = nextWindow;
        this._footerBorder.BorderBrush = nextLine;
        this.StyleMenuButtons();
        this._footer.Foreground = nextMuted;
        this._footer.IsVisible = true;
        this.ShowAll();
    }

    private void ApplyThemeButtons(HostWindowTheme? next = null)
    {
        var theme = next ?? this._theme;
        foreach (var (key, button) in this._themeButtons)
        {
            Ui.Style(button, string.Equals(key, this._windowTheme, StringComparison.OrdinalIgnoreCase) ? ButtonKind.Primary : ButtonKind.Normal, theme);
        }
    }

    private void ApplyThemeToAvaloniaTree(
        Control? control,
        HostWindowTheme next,
        IBrush nextWindow,
        IBrush nextCard,
        IBrush nextInner,
        IBrush nextLine,
        IBrush nextLight,
        IBrush nextOnWindow,
        IBrush nextMuted)
    {
        if (control is null || control is ProgressBar or Image)
        {
            return;
        }

        // Dynamic cards and pills tag their role directly so they never leak into _themeRoles; unmapped controls keep their colours.
        ThemeRole role;
        bool hasRole;
        if (control.Tag is ThemeRole taggedRole)
        {
            hasRole = true;
            role = taggedRole;
        }
        else
        {
            hasRole = this._themeRoles.TryGetValue(control, out role);
        }

        if (hasRole && control is Border border)
        {
            switch (role)
            {
                case ThemeRole.Card:
                    border.Background = nextCard;
                    border.BorderBrush = nextLine;
                    break;
                case ThemeRole.Inner:
                    border.Background = nextInner;
                    border.BorderBrush = nextLine;
                    break;
                case ThemeRole.Window:
                    border.Background = nextWindow;
                    if (border.BorderThickness.Top > 0 || border.BorderThickness.Bottom > 0)
                    {
                        border.BorderBrush = nextLine;
                    }

                    break;
                case ThemeRole.GreenCard:
                    border.Background = Ui.GreenBackFor(next);
                    border.BorderBrush = Ui.GreenBorderFor(next);
                    break;
                case ThemeRole.RedCard:
                    border.Background = Ui.RedBackFor(next);
                    border.BorderBrush = Ui.RedBorderFor(next);
                    break;
                case ThemeRole.NoticeCard:
                    border.Background = Ui.NoticeBackFor(next);
                    border.BorderBrush = Ui.NoticeBorderFor(next);
                    break;
            }
        }
        else if (control is Button button && button.Tag is ButtonKind kind)
        {
            Ui.Style(button, kind, next);
        }
        else if (hasRole && control is CheckBox or RadioButton)
        {
            if (control is Avalonia.Controls.Primitives.TemplatedControl templated)
            {
                templated.Foreground = nextLight;
            }
        }
        else if (hasRole && control is TextBlock tb)
        {
            switch (role)
            {
                case ThemeRole.TextMuted:
                    tb.Foreground = nextMuted;
                    break;
                case ThemeRole.TextPrimary:
                    tb.Foreground = nextLight;
                    break;
                case ThemeRole.TextOnWindow:
                    tb.Foreground = nextOnWindow;
                    break;
            }
        }

        if (control is Panel panel)
        {
            if (hasRole && role == ThemeRole.Window)
            {
                panel.Background = nextWindow;
            }

            foreach (var child in panel.Children)
            {
                this.ApplyThemeToAvaloniaTree(child, next, nextWindow, nextCard, nextInner, nextLine, nextLight, nextOnWindow, nextMuted);
            }
        }
        else if (control is Decorator dec)
        {
            this.ApplyThemeToAvaloniaTree(dec.Child, next, nextWindow, nextCard, nextInner, nextLine, nextLight, nextOnWindow, nextMuted);
        }
        else if (control is ContentControl cc && cc.Content is Control contentCtrl)
        {
            this.ApplyThemeToAvaloniaTree(contentCtrl, next, nextWindow, nextCard, nextInner, nextLine, nextLight, nextOnWindow, nextMuted);
        }
    }

    private Border InnerCard(params Control[] rows)
    {
        var card = Ui.CardOf(Ui.CardInner, rows);
        card.Tag = ThemeRole.Inner;
        card.Background = Ui.ToBrush(this._theme.BgInner);
        card.BorderBrush = Ui.ToBrush(this._theme.BorderLine);
        return card;
    }

    private TextBlock DynamicText(string text, double size = 12.5, bool muted = false, bool bold = false, bool inline = false)
    {
        var block = inline
            ? Ui.Inline(text, size, muted ? Ui.ToBrush(this._theme.TextMuted) : Ui.ToBrush(this._theme.TextPrimary), bold)
            : Ui.Text(text, size, muted ? Ui.ToBrush(this._theme.TextMuted) : Ui.ToBrush(this._theme.TextPrimary), bold);
        block.Tag = muted ? ThemeRole.TextMuted : ThemeRole.TextPrimary;
        return block;
    }

    private void ApplyLogo(string? rawLogoUrl)
    {
        var webPort = TrayState.ReadPorts(this._session.Root).WebPort;
        var resolved = HostBrandLogoCache.ResolveLogoUrl(rawLogoUrl, webPort) ?? string.Empty;
        if (string.Equals(this._logoUrl, resolved, StringComparison.Ordinal))
        {
            return;
        }

        this._logoUrl = resolved;
        if (string.IsNullOrEmpty(resolved))
        {
            this._customLogoBytes = null;
            this.SetLogoBitmap(null);
            return;
        }

        var cached = HostBrandLogoCache.TryGetCachedBytes(this._session.Root, resolved, webPort);
        if (cached is not null && this.TrySetLogoBytes(cached))
        {
            this._customLogoBytes = cached;
        }
        else
        {
            this._customLogoBytes = null;
            this.SetLogoBitmap(null);
        }

        _ = Task.Run(async () =>
        {
            var downloaded = await HostBrandLogoCache.FetchAndCacheAsync(this._session.Root, resolved, webPort: webPort).ConfigureAwait(false);
            if (downloaded is null)
            {
                return;
            }

            if (this._customLogoBytes is not null && downloaded.AsSpan().SequenceEqual(this._customLogoBytes))
            {
                return;
            }

            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!this._closed && string.Equals(this._logoUrl, resolved, StringComparison.Ordinal))
                {
                    if (this.TrySetLogoBytes(downloaded))
                    {
                        this._customLogoBytes = downloaded;
                    }
                }
            });
        });
    }

    private bool TrySetLogoBytes(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new Avalonia.Media.Imaging.Bitmap(ms);
            this.SetLogoBitmap(bmp);
            return true;
        }
        catch (Exception)
        {
            this.SetLogoBitmap(null);
            return false;
        }
    }

    private void SetLogoBitmap(Avalonia.Media.Imaging.Bitmap? custom)
    {
        var old = this._customLogo;
        this._customLogo = custom;
        this._logoImage.Source = custom ?? this._defaultLogo;
        old?.Dispose();
    }

    internal void ApplySummaryError(string reason)
    {
        this._summaryError = reason;
        this.ShowAll();
    }

    internal void ApplyStatus(TrayStatus status)
    {
        this._stoppingSince = status == TrayStatus.Stopping ? DateTimeOffset.UtcNow : null;
        this.AddRecent(TrayState.StatusText(status, this.SeasonsNotOpen.Count, this.Language));
        if (status == TrayStatus.Stopping)
        {
            this._showingStoppingResult = true;
            this.ShowResult(TrayState.StoppingProgressText(0, this.Language), Ui.AmberFor(this._theme));
        }
        else if (this._showingStoppingResult)
        {
            this._showingStoppingResult = false;
            this.ShowResult(string.Empty, Ui.MutedFor(this._theme));
        }

        this.ShowAll();
    }

    internal void ShowHubLink(bool linked, string? email)
    {
        this._hubLinked = linked;
        this._hubEmail = email;
        var identity = string.IsNullOrWhiteSpace(email) ? this.T("Linked", "Đã liên kết") : email;
        this._hubText.Text = linked
            ? this.T($"HNMO Hub (Google): Linked ({identity})", $"HNMO Hub (Google): Đã liên kết ({identity})")
            : this.T("HNMO Hub (Google): Not linked", "HNMO Hub (Google): Chưa liên kết");
        this._hubLink.IsVisible = !linked;
        this._hubUnlink.IsVisible = linked;
    }

    internal void ShowError(string message)
    {
        this.AddRecent(message);
        this._errorText.Text = message;
        this._hasError = true;
        this.ShowNotices();
    }

    internal void AddRecent(string message)
    {
        var formatted = TrayState.FormatRecentActivityLine(message, this.Language) ?? message;
        this._recent.Insert(0, $"{DateTime.Now:HH:mm}   {TrayState.TruncateNotice(formatted, 120)}");
        if (this._recent.Count > 8)
        {
            this._recent.RemoveRange(8, this._recent.Count - 8);
        }

        this.ShowEvents();
    }

    private void ShowResult(string text, IBrush brush)
    {
        this._result.Text = TrayState.TruncateNotice(text, 160);
        this._result.Foreground = brush;
    }

    private void ShowAll()
    {
        this.ShowHeader();
        this.ShowFacts();
        this.ShowRealms();
        this.ShowPlayers();
        this.ShowBackups();
        this.ShowEvents();
        this.ShowConnection();
        this.ShowSwitches();
        this.ShowNotices();
        this.UpdateButtons();
    }

    private void ShowHeader()
    {
        var anySeasonRunning = this._data?.Realms.Any(r => r.IsUp) == true;
        var badgeStatus = this.StartupFailed ? TrayStatus.Error : this._session.Status;
        var (badge, tone) = TrayState.ResolveHostBadge(badgeStatus, this._data?.DesktopReady, this._data?.WebGameReady == true, this._data?.Maintenance == true, this.Language, anySeasonRunning);
        var (back, fore) = Ui.Tone(tone, this._theme);
        this._badge.Set("●  " + badge, back, fore);
        if (this._data is null)
        {
            this._title.Text = this.T("Server Operations", "Điều hành server");
        }

        this._meta.Text = this.MetaText();
        this._statusLine.Text = this._session.StoppedByHost && this._session.Status is TrayStatus.Stopped or TrayStatus.Error
            ? this.T("HNMO is stopped. Press Start HNMO to start it again.", "HNMO đã tắt. Bấm Bật HNMO để chạy lại.")
            : this._summaryError is { } error && this.HnmoUp ? TrayState.SummaryErrorText(error, this.Language) : string.Empty;
        this._statusLine.IsVisible = this._statusLine.Text.Length > 0;
        var locked = this.NoHostAccount;
        var suffixEn = this.HnmoUp ? string.Empty : TrayState.NotReadySuffix(this._session.Status, "en");
        var suffixVi = this.HnmoUp ? string.Empty : TrayState.NotReadySuffix(this._session.Status, "vi");
        this.SetText(
            "admin-panel",
            (locked ? "Sign up" : "Admin panel") + suffixEn,
            (locked ? "Đăng ký" : "Trang quản trị") + suffixVi);
        this.SetText(
            "web-game",
            "Web game" + suffixEn,
            "Mở game web" + suffixVi);
        foreach (var hint in this._lockHints)
        {
            hint.IsVisible = locked;
        }

        foreach (var row in this._lockedRows)
        {
            row.IsEnabled = !locked;
        }
    }

    private string MetaText() =>
        $"{this._data?.GameName ?? "HenryN Mu Online"} Host  ·  v{this._data?.Version ?? "—"}  ·  {this.T("Uptime", "Hoạt động")}: {TrayState.FormatDuration(this._data?.Uptime)}  ·  {TrayState.FormatOrDash(this._data?.ServerTime)} {TrayState.TimeZoneText(this._data?.TimeZone)}  ·  ◷ {DateTime.Now:HH:mm:ss}";

    private void ShowFacts()
    {
        var realms = this._data?.Realms ?? [];
        this._online.Text = (this.HnmoUp ? this._data?.Online ?? 0 : 0).ToString(CultureInfo.InvariantCulture);
        this._running.Text = $"{(this.HnmoUp ? realms.Count(r => r.IsUp) : 0)}/{realms.Count}";
        this._runningBelow.Text = realms.Count > 0 ? string.Join(" · ", realms.Select(r => r.Name)) : this.WaitingText();
        var last = this._data?.LastBackup;
        this._backup.Text = last is null ? "—" : TrayState.FormatBackupClockTime(last.Created);
        this._backupBelow.Text = last is null ? this.T("No backup yet", "Chưa có bản sao lưu") : TrayState.FormatBackupDumpBadge(last.HasDump, this.Language);
        this.SetText("online-players", $"Online players ({this._data?.Online ?? 0})", $"Người chơi online ({this._data?.Online ?? 0})");
    }

    private string WaitingText() => this._data is not null
        ? this.T("No seasons are set up yet.", "Chưa có season nào được cài đặt.")
        : this._summaryError is { } error
            ? TrayState.SummaryErrorText(error, this.Language)
            : this.T("Waiting for host status...", "Đang chờ trạng thái server...");

    // Rows are only built anew when they differ, so that nothing flickers or loses the keyboard.
    private bool Changed(string list, string content)
    {
        content = $"{this.Language}|{Ui.IsLight(this._theme)}\n{content}";
        if (this._shown.TryGetValue(list, out var shown) && shown == content)
        {
            return false;
        }

        this._shown[list] = content;
        return true;
    }

    private void ShowRealms()
    {
        var realms = this._data?.Realms ?? [];
        var switches = this._data?.Switches ?? [];
        if (this.Changed("realms", $"{this.Language}|{string.Join('\n', realms.Select(r => $"{r.Season}|{r.Name}|{r.DownReason}|{r.ClosedPortsEn}|{r.Visible}").Concat(switches.Select(s => s.ToString()))) + (realms.Count == 0 ? this.WaitingText() : string.Empty)}"))
        {
            this.Forget("realm-");
            this._realmStates.Clear();
            this._switchBoxes.Clear();
            this._diagnosticsTexts.Clear();
            this._diagnosticsButtons.Clear();
            this._overviewRealms.Children.Clear();
            this._seasonRealms.Children.Clear();
            this._overviewRealms.Children.AddRange(realms.Select(r => this.RealmCard(r.Season, r.Name, r, false)));
            this._seasonRealms.Children.AddRange(realms.Select(r => this.RealmCard(r.Season, r.Name, r, true)));
            this._seasonRealms.Children.AddRange(switches.Where(s => !realms.Any(r => Same(r.Season, s.Season))).Select(s => this.RealmCard(s.Season, this.SeasonName(s.Season), null, true)));
            foreach (var rows in new[] { this._overviewRealms, this._seasonRealms })
            {
                if (rows.Children.Count == 0)
                {
                    rows.Children.Add(Ui.Text(this.WaitingText(), 12, this._summaryError is null ? Ui.MutedFor(this._theme) : Ui.AmberFor(this._theme)));
                }
            }
        }

        foreach (var (season, pill, below) in this._realmStates)
        {
            var realm = realms.FirstOrDefault(r => Same(r.Season, season));
            var state = this.HnmoUp ? realm?.State ?? "off" : "off";
            var (back, fore) = Ui.RealmTone(state, this._theme);
            pill.Set(TrayState.RealmStateLabel(state, realm?.Elapsed, this.Language), back, fore);
            below.Text = state == "ready"
                ? this.T($"{realm?.Online ?? 0} players online", $"{realm?.Online ?? 0} người chơi online")
                : state is "starting" or "restarting"
                    ? this.T("First start takes a few minutes", "Lần đầu khởi động mất vài phút")
                    : this.T("Not accepting connections", "Chưa mở kết nối");
        }

        foreach (var (season, box) in this._switchBoxes)
        {
            box.IsChecked = switches.Any(s => Same(s.Season, season) && s.Enabled);
        }
    }

    private Border RealmCard(string season, string name, RealmRow? realm, bool withSwitch)
    {
        var pill = new Pill { Tag = ThemeRole.Fixed };
        var below = this.DynamicText(string.Empty, 12, muted: true, inline: true);
        this._realmStates.Add((season, pill, below));
        var buttons = Ui.Flow(
            this.Action($"realm-start:{season}", "▷ Start", "▷ Bật", () => this.RealmActionAsync(season, name, "start"), fixedText: true),
            this.Action($"realm-restart:{season}", "↻ Restart", "↻ Khởi động lại", () => this.RealmActionAsync(season, name, "restart"), fixedText: true),
            this.Action($"realm-stop:{season}", "■ Stop", "■ Dừng", () => this.RealmActionAsync(season, name, "stop"), ButtonKind.Danger, fixedText: true));
        var rows = new List<Control> { Ui.Flow(this.DynamicText(name, 13.5, bold: true, inline: true), pill, below), buttons };
        if (realm is { Visible: false })
        {
            rows.Add(Ui.Flow(
                Ui.Text(this.T("Hidden from players", "Đang ẩn với người chơi"), 11.5, Ui.AmberFor(this._theme)),
                this.Action($"realm-show:{season}", "Show again", "Hiện lại", () => this.ShowRealmAgainAsync(season, name), fixedText: true)));
        }

        var choice = this._data?.Switches.FirstOrDefault(s => Same(s.Season, season));
        if (withSwitch && choice is not null)
        {
            var box = Ui.Check(this.T("Starts with HNMO", "Chạy cùng HNMO"), choice.Enabled);
            box.Foreground = Ui.ToBrush(this._theme.TextPrimary);
            box.Tag = ThemeRole.TextPrimary;
            box.Click += async (_, _) => await this.ToggleRealmAsync(choice, box).ConfigureAwait(true);
            this._switchBoxes[season] = box;
            buttons.Children.Add(box);
        }

        if (realm?.ClosedPortsEn is { } closedPorts)
        {
            rows.Add(Ui.Text(this.T(closedPorts, realm.ClosedPortsVi ?? closedPorts), 11.5, Ui.AmberFor(this._theme)));
        }
        else if (TrayState.DownReasonText(realm?.DownReason, this.Language) is { } reason)
        {
            rows.Add(Ui.Text(reason, 11.5, Ui.AmberFor(this._theme)));
        }

        if (withSwitch && choice is { CanToggle: false } && choice.Reason(this.Language) is { Length: > 0 } why)
        {
            rows.Add(Ui.Text((choice.Enabled ? this.T("Can't turn off: ", "Không tắt được: ") : this.T("Can't turn on: ", "Không bật được: ")) + why, 11.5, Ui.AmberFor(this._theme)));
        }

        if (withSwitch)
        {
            bool expanded = this._diagnostics.IsExpanded(season);
            var diagText = this.DynamicText(
                this._diagnostics.GetDisplayText(season) ?? this.T("Loading figures...", "Đang tải số liệu..."),
                11.5,
                muted: true);
            diagText.IsVisible = expanded;
            var diagBtn = this.Action(
                $"realm-diag:{season}",
                expanded ? "▾ Hide figures" : "▸ Figures",
                expanded ? "▾ Ẩn số liệu" : "▸ Số liệu",
                async () => await this.ToggleSeasonDiagnosticsAsync(season).ConfigureAwait(true),
                fixedText: true);
            buttons.Children.Add(diagBtn);
            rows.Add(diagText);
            this._diagnosticsTexts[season] = diagText;
            this._diagnosticsButtons[season] = diagBtn;
        }

        return this.InnerCard([.. rows]);
    }

    private async Task ToggleSeasonDiagnosticsAsync(string season)
    {
        bool next = !this._diagnostics.IsExpanded(season);
        this._diagnostics.SetExpanded(season, next);
        if (this._diagnosticsButtons.TryGetValue(season, out var btn))
        {
            btn.Content = next
                ? this.T("▾ Hide figures", "▾ Ẩn số liệu")
                : this.T("▸ Figures", "▸ Số liệu");
        }

        if (this._diagnosticsTexts.TryGetValue(season, out var text))
        {
            text.IsVisible = next;
            if (next)
            {
                text.Text = this._diagnostics.GetDisplayText(season) ?? this.T("Loading figures...", "Đang tải số liệu...");
            }
        }

        if (this._diagnostics.HasExpandedRealms)
        {
            this._diagnosticsTimer.Start();
            if (next)
            {
                await this.PollDiagnosticsAsync().ConfigureAwait(true);
            }
        }
        else
        {
            this._diagnosticsTimer.Stop();
        }
    }

    private async Task PollDiagnosticsAsync()
    {
        if (this._closed || !this._diagnostics.HasExpandedRealms)
        {
            this._diagnosticsTimer.Stop();
            return;
        }

        var updated = await this._diagnostics.PollExpandedOnceAsync(this.Language).ConfigureAwait(true);
        foreach (var (realm, value) in updated)
        {
            if (this._diagnosticsTexts.TryGetValue(realm, out var text) && this._diagnostics.IsExpanded(realm))
            {
                text.Text = value;
                text.IsVisible = true;
            }
        }
    }

    private void OpenSetupDialog()
    {
        if (this._setupDialog is { IsVisible: true } existing)
        {
            existing.Activate();
            return;
        }

        bool hasAdmin = this._data?.HostAccountReady == true;
        string path = hasAdmin ? HostSetupFlow.FinishSetupPath : HostSetupFlow.CreateAccountPath;
        int port = TrayState.ReadPorts(this._session.Root).WebPort;
        if (!Uri.TryCreate($"http://127.0.0.1:{port}{path}", UriKind.Absolute, out var uri))
        {
            return;
        }

        var dialog = new SetupWebViewDialog(uri, port, () => this.Language, Path.Combine(this._session.Root, "save"));
        dialog.Closed += (_, _) =>
        {
            if (ReferenceEquals(this._setupDialog, dialog))
            {
                this._setupDialog = null;
            }
        };
        this._setupDialog = dialog;
        dialog.Show(this);
    }

    private void RefreshCommunityLinks()
    {
        this.Forget("community-link-");
        this._communityButtons.Children.Clear();
        var links = HostSetupFlow.ReadCommunityLinks(Path.Combine(this._session.Root, "save"));
        bool vi = string.Equals(this.Language, "vi", StringComparison.OrdinalIgnoreCase);
        var entries = new List<(string Kind, string Label, string Url)>();
        if (links.DiscordUrl is { Length: > 0 } discord)
        {
            entries.Add(("discord", HostSetupFlow.Text.DiscordButton(vi), discord));
        }

        if (links.ZaloUrl is { Length: > 0 } zalo)
        {
            entries.Add(("zalo", HostSetupFlow.Text.ZaloButton(vi), zalo));
        }

        if (entries.Count == 0)
        {
            this._communityButtons.IsVisible = false;
            return;
        }

        this._communityButtons.IsVisible = true;
        foreach (var (kind, label, url) in entries)
        {
            var target = url;
            var btn = this.Action(
                $"community-link-{kind}",
                label,
                label,
                () => this.RunLocalAsync(
                    $"community-link-{kind}",
                    this.T($"Opened {label}.", $"Đã mở {label}."),
                    () => HostSystem.OpenAsync(target)),
                fixedText: true);
            this._communityButtons.Children.Add(btn);
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private string SeasonName(string season) => season.ToLowerInvariant() switch
    {
        "s6" => "Season 6.3",
        "s9" => "Season 9",
        "arena" => this.T("Arena", "Đấu trường (Arena)"),
        "classic" => this.T("Classic 0.97d", "Classic 0.97d"),
        _ => season,
    };

    private void ShowPlayers()
    {
        var all = this._data?.Players ?? [];
        var filter = this._playerSearch.Text?.Trim() ?? string.Empty;
        this._playersCount.Text = this.T($"{all.Count} online now", $"{all.Count} người đang online");
        if (!this.Changed("players", $"{this.Language}|{filter}\n{string.Join('\n', all)}"))
        {
            return;
        }

        this.Forget("player-");
        this._playerRows.Children.Clear();
        foreach (var p in all.Where(p => p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            var row = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("*,Auto"), ColumnSpacing = 12 };
            var info = this.DynamicText($"{p.Name}  ·  {p.Season.ToUpperInvariant()}  ·  {p.Map}", 12.5);
            info.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
            info.Margin = default;
            var msgBtn = this.Action($"player-message:{p.Season}:{p.Name}", "Message", "Nhắn", () => this.MessagePlayerAsync(p.Season, p.Name), fixedText: true);
            msgBtn.Margin = default;
            var kickBtn = this.Action($"player-kick:{p.Season}:{p.Name}", "✕ Kick", "✕ Đá khỏi game", () => this.KickPlayerAsync(p.Season, p.Name), ButtonKind.Danger, fixedText: true);
            kickBtn.Margin = default;
            var btns = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            btns.Children.AddRange([msgBtn, kickBtn]);
            Grid.SetColumn(info, 0);
            Grid.SetColumn(btns, 1);
            row.Children.AddRange([info, btns]);
            this._playerRows.Children.Add(this.InnerCard(row));
        }

        if (this._playerRows.Children.Count == 0)
        {
            this._playerRows.Children.Add(Ui.Text(all.Count == 0 ? this.T("No players online.", "Không có người chơi trực tuyến.") : this.T("No player matches the search.", "Không có người chơi khớp tìm kiếm."), 12, Ui.MutedFor(this._theme)));
        }

        this.UpdateButtons();
    }

    private void ShowBackups()
    {
        var backups = this._data?.Backups ?? [];
        if (!this.Changed("backups", $"{this.Language}\n{string.Join('\n', backups)}"))
        {
            return;
        }

        var size = TrayState.FormatBackupSize(backups.Sum(b => b.SizeBytes));
        this._backupTotal.Text = backups.Count == 0
            ? this.T("No backups yet. Back up now creates an archive with save files and the PostgreSQL dump.", "Chưa có bản sao lưu. Sao lưu ngay tạo bản lưu dữ liệu và CSDL PostgreSQL.")
            : this.T($"{backups.Count} backup(s)  ·  Total {size}", $"{backups.Count} bản sao lưu  ·  Tổng {size}");
        this.Forget("restore:");
        this._backupRows.Children.Clear();
        this._backupRows.Children.AddRange(backups.Take(3).Select(this.BackupCard));
    }

    private Border BackupCard(BackupRow backup)
    {
        var pill = new Pill { Tag = ThemeRole.Fixed };
        pill.Set(
            "●  " + TrayState.FormatBackupDumpBadge(backup.HasDump, this.Language),
            backup.HasDump ? Ui.GreenBackFor(this._theme) : Ui.AmberBackFor(this._theme),
            backup.HasDump ? Ui.GreenFor(this._theme) : Ui.AmberFor(this._theme));
        return this.InnerCard(
            this.DynamicText(backup.FileName, 12, bold: true),
            Ui.Flow(
                this.DynamicText($"{TrayState.FormatOrDash(backup.Created)}  ·  {TrayState.FormatBackupSize(backup.SizeBytes)}", 11.5, muted: true, inline: true),
                pill,
                this.Action($"restore:{backup.FileName}", "Restore", "Khôi phục", () => this.RestoreAsync(backup), fixedText: true)));
    }

    private void ShowEvents()
    {
        var server = this._data?.Events
            .Select(e => (e.Time, Text: TrayState.FormatRecentActivityLine(e.Message, this.Language)))
            .Where(e => e.Text is not null)
            .Select(e => string.IsNullOrWhiteSpace(e.Time) ? e.Text! : $"{e.Time}   {e.Text}")
            .ToList() ?? [];
        var lines = server.Count > 0 ? server : this._recent;
        this._recentText.Text = lines.Count == 0 ? "—" : string.Join('\n', lines.Take(4));
        var all = server.Concat(this._recent.Select(l => this.T("(this window) ", "(cửa sổ này) ") + l)).ToList();
        this._eventsText.Text = all.Count == 0
            ? this.T("No events yet. Actions and server events appear here.", "Chưa có sự kiện nào. Các thao tác và sự kiện của server sẽ hiện ở đây.")
            : string.Join('\n', all);
    }

    private void ShowConnection()
    {
        var data = this._data;
        var lan = data?.LanUrl ?? "—";
        var internet = data?.InternetUrl;
        var tailscale = data?.TailscaleUrl;
        this._lanText.Text = this.T($"Home network: {lan}", $"Mạng gia đình: {lan}");
        this._internetText.Text = string.IsNullOrWhiteSpace(internet) ? this.T("Internet: not set up", "Internet: chưa cài đặt") : $"Internet: {internet}";
        this._tailscaleText.Text = $"Tailscale: {tailscale}";
        this._tailscaleRow.IsVisible = !string.IsNullOrWhiteSpace(tailscale);
        this.ShowPhone(data?.Phone ?? PhoneAddresses.None);
        var desktop = data?.DesktopReady == true;
        var web = data?.WebGameReady == true;
        this._webPill.Set(
            web ? this.T("Ready", "Sẵn sàng") : desktop ? this.T("Relay error", "Kết nối game web lỗi") : this.T("Not ready", "Chưa sẵn sàng"),
            web ? Ui.GreenBackFor(this._theme) : Ui.AmberBackFor(this._theme),
            web ? Ui.GreenFor(this._theme) : Ui.AmberFor(this._theme));
        this._desktopPill.Set(
            desktop ? this.T("Ready", "Sẵn sàng") : this.T("Not ready", "Chưa sẵn sàng"),
            desktop ? Ui.GreenBackFor(this._theme) : Ui.AmberBackFor(this._theme),
            desktop ? Ui.GreenFor(this._theme) : Ui.AmberFor(this._theme));
        var disk = data?.FreeDiskGb is { } gb ? gb.ToString("F1", CultureInfo.InvariantCulture) + " GB" : "—";
        var ram = data?.RamUsedMb is { } mb ? mb.ToString("F0", CultureInfo.InvariantCulture) + " MB" : "—";
        this._healthText.Text =
            $"{this.T("Database", "Cơ sở dữ liệu")}: {(data?.DatabaseUp == true ? this.T("healthy", "bình thường") : this.T("not answering", "không phản hồi"))}\n"
            + $"{this.T("Free disk", "Ổ đĩa còn trống")}: {disk}  ·  RAM: {ram}"
            + (web || string.IsNullOrWhiteSpace(data?.WebGameReason) ? string.Empty : $"\n{this.T("Web game reason", "Lý do game web")}: {data.WebGameReason}")
            + (desktop || data is null ? string.Empty : $"\n{this.T("No season accepts desktop players yet.", "Chưa có season nhận người chơi desktop.")}");
    }

    private void ShowPhone(PhoneAddresses phone)
    {
        var homeMissing = phone.PhonePlayAllowed == false
            ? this.T("Phone play is off for this server.", "Chơi trên điện thoại đang tắt cho server này.")
            : this.T("This computer is in no home network.", "Máy này không ở trong mạng gia đình nào.");
        var tailscaleMissing = phone.PhonePlayAllowed == false
            ? this.T("Phone play is off for this server.", "Chơi trên điện thoại đang tắt cho server này.")
            : phone.TailscaleAllowed == false
                ? this.T("Tailscale is off for this server.", "Tailscale đang tắt cho server này.")
                : this.T("Tailscale isn't running on this computer.", "Tailscale không chạy trên máy này.");
        this._homeCode.Set(this.T("Same Wi-Fi", "Cùng Wi-Fi"), phone.HomeUrl, phone.HomeQr, homeMissing);
        this._tailscaleCode.Set("Tailscale", phone.TailscaleUrl, phone.TailscaleQr, tailscaleMissing);
        this.ShowSwitch("show-tailscale", this._showTailscalePill, phone.ShownToPlayers, Ui.GreenBackFor(this._theme), Ui.GreenFor(this._theme));
        this._showTailscaleText.Text = phone switch
        {
            { ShownToPlayers: true } => this.T("The players' launcher shows the Tailscale code. It works for phones which joined your Tailscale network.", "Launcher của người chơi hiện mã Tailscale. Mã dùng được cho điện thoại đã vào mạng Tailscale của bạn."),
            { TailscaleUrl: null } => this.T("Start Tailscale on this computer first.", "Hãy mở Tailscale trên máy này trước."),
            _ => this.T("Players don't get the Tailscale address.", "Người chơi không nhận được địa chỉ Tailscale."),
        };
    }

    private void ShowSwitches()
    {
        this._maintenanceText.Text = this._data?.Maintenance switch
        {
            true => this.T("Maintenance mode is ON: only admins can log in.", "Đang bảo trì: chỉ quản trị viên đăng nhập được."),
            false => this.T("Maintenance mode is off: players can log in.", "Không bảo trì: người chơi đăng nhập bình thường."),
            null => this.T("Maintenance mode: status unavailable.", "Chế độ bảo trì: chưa đọc được trạng thái."),
        };
        this._boostText.Text = this._data?.WeekendBoost switch
        {
            true => this.T("Weekend boost is ON (double EXP).", "Đang tăng EXP cuối tuần (x2)."),
            false => this.T("Weekend boost is off.", "Không tăng EXP cuối tuần."),
            null => this.T("Weekend boost: status unavailable.", "Tăng EXP cuối tuần: chưa đọc được trạng thái."),
        };
        this.ShowSwitch("maintenance", this._maintenancePill, this._data?.Maintenance, Ui.AmberBackFor(this._theme), Ui.AmberFor(this._theme));
        this.ShowSwitch("weekend-boost", this._boostPill, this._data?.WeekendBoost, Ui.GreenBackFor(this._theme), Ui.GreenFor(this._theme));
    }

    // What is on now stands in the pill, what a click does stands on the button: never both in one label.
    private void ShowSwitch(string key, Pill pill, bool? on, IBrush back, IBrush fore)
    {
        var text = on switch { true => this.T("On", "Đang bật"), false => this.T("Off", "Đang tắt"), null => this.T("Unknown", "Chưa rõ") };
        pill.Set(text, on == true ? back : Ui.NeutralBackFor(this._theme), on == true ? fore : Ui.MutedFor(this._theme));
        this.SetText(key, on == true ? "Turn off" : "Turn on", on == true ? "Tắt" : "Bật");
    }

    private void ShowNotices()
    {
        var startup = this._data?.Startup;
        var failed = startup?.Stage == "failed";
        this._startCard.IsVisible = (this.IsStarting || failed) && !this._session.StoppedByHost;
        if (failed)
        {
            this.Localize(this._startTitle, "HNMO did not start", "HNMO chưa khởi động được");
        }
        else
        {
            this.Localize(this._startTitle, "HNMO is starting...", "HNMO đang khởi động...");
        }

        this._startBar.IsIndeterminate = !failed && (startup is null || startup.Percent <= 0);
        this._startBar.Value = Math.Clamp(startup?.Percent ?? 0, 0, 100);
        this._startStep.Foreground = failed ? Ui.RedFor(this._theme) : Ui.AmberFor(this._theme);
        this._startStep.Text = failed
            ? string.IsNullOrWhiteSpace(startup!.Error) ? this.T("Start failed. Check save/logs.", "Khởi động thất bại. Xem save/logs.") : startup.Error
            : startup is null
                ? this.T("Preparing HNMO...", "Đang chuẩn bị HNMO...")
                : TrayState.StartupStepLabel(startup.Percent, startup.Phase, startup.Text, startup.Elapsed, this.Language);
        this._firstRun.IsVisible = startup?.FirstRun == true || this._data?.HostAccountReady != true;

        this._restoreCard.IsVisible = this.HasInterruptedRestore;
        var time = TrayState.FormatOrDash(this._data?.InterruptedRestoreTime);
        this._restoreText.Text = this.T($"The seasons can't start now. Your data from before the restore ({time}) is safe.", $"Hiện chưa bật được season nào. Dữ liệu trước khi khôi phục ({time}) vẫn còn.");
        this._signUpCard.IsVisible = this.NoHostAccount;
        this._relayText.Text = this.T("Web relay not ready. Desktop players can still connect.", "Kết nối game web chưa sẵn sàng. Người chơi desktop vẫn có thể kết nối.");
        this._relayBanner.IsVisible = this._data is { DesktopReady: true, WebGameReady: false } && this.HnmoUp;
        this._countdownBanner.IsVisible = this._data?.RestartAt is not null;
        this.ShowCountdown();
        this._errorBanner.IsVisible = this._hasError;
    }

    private void ShowCountdown()
    {
        var left = this._data?.RestartAt is { } at ? Math.Max(0, (int)Math.Ceiling((at - DateTimeOffset.UtcNow).TotalSeconds)) : 0;
        var clock = TrayState.FormatCountdownClock(left);
        this._countdownText.Text = this.T($"Server restart scheduled in {clock}", $"Khởi động lại server sau {clock}");
    }
}
