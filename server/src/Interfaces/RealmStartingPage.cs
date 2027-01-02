// <copyright file="RealmStartingPage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Globalization;
using System.Net;

/// <summary>
/// The page a host sees at the admin panel's address while HNMO still starts.
/// It asks every 5 seconds whether the panel answers and opens it then. A plain <c>meta refresh</c> isn't enough: a browser
/// doesn't reload an address with a <c>#</c> part that way, and the sign-up address of the start script has one.
/// </summary>
public static class RealmStartingPage
{
    /// <summary>Seconds between two looks at the panel.</summary>
    public const int CheckSeconds = 5;

    /// <summary>Seconds without any answer from the server before stopping the timer and telling the host HNMO has stopped.</summary>
    public const int StoppedAfterSeconds = 30;

    /// <summary>Seconds of answering "starting" before telling the host that startup is taking longer than usual.</summary>
    public const int SlowAfterSeconds = 300;

    /// <summary>
    /// The response header that marks this page. The page waits only while it sees this header (or no panel at all), so any
    /// other answer of the panel, an error included, is shown to the host.
    /// </summary>
    public const string HeaderName = "X-HNMO-Starting";

    /// <summary>Normalizes the displayed name so hosts never see internal "Shared Host" labels.</summary>
    private static string NormalizeDisplayName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "HNMO";
        }

        var trimmed = name.Trim();
        if (trimmed.Equals("Shared Host", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Máy chủ dùng chung", StringComparison.OrdinalIgnoreCase))
        {
            return "HNMO";
        }

        return trimmed;
    }

    private static string FormatElapsed(int seconds, bool vietnamese)
    {
        var clamped = Math.Max(0, seconds);
        var minutes = clamped / 60;
        var rest = clamped % 60;
        return vietnamese
            ? $"{minutes.ToString(CultureInfo.InvariantCulture)} phút {rest.ToString(CultureInfo.InvariantCulture)} giây"
            : $"{minutes.ToString(CultureInfo.InvariantCulture)}m {rest.ToString(CultureInfo.InvariantCulture)}s";
    }

    /// <summary>Builds the starting page styled like the admin sign-in page, showing one language at a time with an EN/VI switch.</summary>
    /// <param name="nameEn">The season's English name (internal "Shared Host" is shown as "HNMO").</param>
    /// <param name="nameVi">The season's Vietnamese name (internal "Máy chủ dùng chung" is shown as "HNMO").</param>
    /// <param name="elapsedSeconds">The seconds since the start, or <see langword="null"/> when they aren't known.</param>
    /// <param name="reasonEn">Why it takes a while, in English, or <see langword="null"/> for the text about the first start.</param>
    /// <param name="reasonVi">The same in Vietnamese.</param>
    /// <returns>The HTML document.</returns>
    public static string Render(string nameEn, string nameVi, int? elapsedSeconds = null, string? reasonEn = null, string? reasonVi = null)
    {
        var enName = NormalizeDisplayName(nameEn);
        var viName = NormalizeDisplayName(nameVi);
        var en = WebUtility.HtmlEncode(enName);
        var vi = WebUtility.HtmlEncode(viName);
        var initialSeconds = elapsedSeconds is { } s ? Math.Max(0, s) : -1;
        var hasElapsed = initialSeconds >= 0;
        var whyEn = WebUtility.HtmlEncode(reasonEn ?? $"The first start of {enName} sets up its save database and takes a few minutes.");
        var whyVi = WebUtility.HtmlEncode(reasonVi ?? $"Lần khởi động đầu tiên của {viName} thiết lập cơ sở dữ liệu và mất vài phút.");
        var elapsedHtml = hasElapsed
            ? $"<p class=\"elapsed-row\"><span class=\"lbl-en\">Elapsed:</span><span class=\"lbl-vi\">Đã chạy:</span> <span id=\"elapsed\" class=\"elapsed\" data-seconds=\"{initialSeconds.ToString(CultureInfo.InvariantCulture)}\"><span class=\"lbl-en\">{FormatElapsed(initialSeconds, false)}</span><span class=\"lbl-vi\">{FormatElapsed(initialSeconds, true)}</span></span></p>"
            : string.Empty;

        return $$"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1" />
              <noscript><meta http-equiv="refresh" content="{{CheckSeconds}}" /></noscript>
              <title>HNMO — Starting…</title>
              <style>
                :root {
                  --bg: #f4f6fb;
                  --card: #ffffff;
                  --border: #dfe4f0;
                  --text: #1b2130;
                  --muted: #5a647a;
                  --brand: #3f52d4;
                  --brand-soft: #eef0fd;
                  --warn-bg: #fff8e6;
                  --warn-border: #f0d08a;
                  --warn-text: #7a5200;
                  --stop-bg: #fef1f1;
                  --stop-border: #f3c2c2;
                  --stop-text: #9a2424;
                  --shadow: 0 12px 32px rgba(20, 32, 66, 0.08);
                }
                @media (prefers-color-scheme: dark) {
                  :root {
                    --bg: #0f1422;
                    --card: #161d2f;
                    --border: #2a344c;
                    --text: #e8ecf6;
                    --muted: #9aa6c1;
                    --brand: #7387ff;
                    --brand-soft: rgba(115, 135, 255, 0.14);
                    --warn-bg: rgba(227, 162, 26, 0.12);
                    --warn-border: rgba(227, 162, 26, 0.35);
                    --warn-text: #f3c766;
                    --stop-bg: rgba(214, 69, 69, 0.14);
                    --stop-border: rgba(214, 69, 69, 0.38);
                    --stop-text: #f59c9c;
                    --shadow: 0 12px 32px rgba(0, 0, 0, 0.45);
                  }
                }
                * { box-sizing: border-box; }
                body { font-family: system-ui, -apple-system, "Segoe UI", Roboto, sans-serif; background: var(--bg); color: var(--text); margin: 0; display: grid; place-items: center; min-height: 100vh; padding: 24px; }
                .card { max-width: 440px; width: 100%; background: var(--card); border: 1px solid var(--border); border-radius: 14px; padding: 28px; box-shadow: var(--shadow); }
                .top { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin-bottom: 18px; }
                .brand { display: inline-flex; align-items: center; gap: 10px; font-weight: 700; font-size: 1rem; color: var(--text); }
                .badge { width: 32px; height: 32px; border-radius: 8px; background: var(--brand); color: #fff; display: grid; place-items: center; font-weight: 700; font-size: .95rem; }
                .lang-switch { display: inline-flex; border: 1px solid var(--border); border-radius: 8px; overflow: hidden; }
                .lang-switch button { background: transparent; border: 0; color: var(--muted); font-size: .75rem; font-weight: 600; padding: 4px 10px; cursor: pointer; }
                .lang-switch button.active { background: var(--brand-soft); color: var(--brand); }
                h1 { margin: 0 0 8px; font-size: 1.35rem; color: var(--text); }
                p { margin: 8px 0; line-height: 1.5; color: var(--muted); font-size: .95rem; }
                .elapsed-row { color: var(--text); font-weight: 500; }
                .elapsed { font-variant-numeric: tabular-nums; color: var(--brand); font-weight: 600; }
                .banner { display: none; margin: 14px 0 6px; padding: 12px 14px; border-radius: 10px; font-size: .92rem; line-height: 1.45; }
                .banner.slow { background: var(--warn-bg); border: 1px solid var(--warn-border); color: var(--warn-text); }
                .banner.stopped { background: var(--stop-bg); border: 1px solid var(--stop-border); color: var(--stop-text); font-weight: 500; }
                body.state-slow .banner.slow { display: block; }
                body.state-stopped .banner.stopped { display: block; }
                .h-stopped { display: none; }
                body.state-stopped .h-starting { display: none; }
                body.state-stopped .h-stopped { display: inline; }
                body.state-stopped #why-text { display: none; }
                html[lang="en"] .lbl-vi { display: none; }
                html[lang="vi"] .lbl-en { display: none; }
              </style>
            </head>
            <body>
              <main class="card">
                <div class="top">
                  <div class="brand"><span class="badge">H</span><span>HNMO</span></div>
                  <div class="lang-switch" role="group" aria-label="Language">
                    <button type="button" id="lang-en" class="active">EN</button>
                    <button type="button" id="lang-vi">VI</button>
                  </div>
                </div>
                <h1 id="heading">
                  <span class="h-starting"><span class="lbl-en">{{en}} is starting…</span><span class="lbl-vi">{{vi}} đang khởi động…</span></span>
                  <span class="h-stopped"><span class="lbl-en">HNMO has stopped</span><span class="lbl-vi">HNMO đã dừng</span></span>
                </h1>
                {{elapsedHtml}}
                <div class="banner stopped" id="stopped-banner" role="alert">
                  <span class="lbl-en">HNMO has stopped. Open HNMO Server again.</span>
                  <span class="lbl-vi">HNMO đã dừng. Anh/chị mở lại HNMO Server.</span>
                </div>
                <div class="banner slow" id="slow-banner" role="status">
                  <span class="lbl-en">This is taking longer than usual. Check the HNMO Server window or open <code>save/logs/server.log</code> for details.</span>
                  <span class="lbl-vi">Quá trình khởi động đang lâu hơn bình thường. Hãy xem cửa sổ HNMO Server hoặc mở <code>save/logs/server.log</code> để kiểm tra.</span>
                </div>
                <p id="why-text">
                  <span class="lbl-en">{{whyEn}} This page opens the admin panel automatically when ready.</span>
                  <span class="lbl-vi">{{whyVi}} Trang này sẽ tự mở trang quản trị khi sẵn sàng.</span>
                </p>
              </main>
              <script>
                (function () {
                  var CHECK_MS = {{CheckSeconds * 1000}};
                  var STOPPED_MS = 30000;
                  var SLOW_MS = 300000;
                  var lang = 'en';
                  var docEl = (typeof document !== 'undefined' && document.documentElement) ? document.documentElement : null;
                  var body = (typeof document !== 'undefined' && document.body) ? document.body : null;
                  try {
                    var navLang = (typeof navigator !== 'undefined' && (navigator.language || navigator.userLanguage)) || 'en';
                    if (String(navLang).toLowerCase().indexOf('vi') === 0) { lang = 'vi'; }
                  } catch (e) {}

                  var counter = document.getElementById('elapsed');
                  var btnEn = document.getElementById('lang-en');
                  var btnVi = document.getElementById('lang-vi');
                  var stoppedAt = 0;
                  var timerId = null;
                  var startMs = Date.now();
                  var initialSeconds = counter ? Number(counter.getAttribute('data-seconds') || counter.textContent || 0) : -1;
                  var lastNoAnswerSince = 0;
                  var stopped = false;

                  function formatTime(sec, l) {
                    var s = Math.max(0, Math.floor(sec));
                    var m = Math.floor(s / 60);
                    var r = s % 60;
                    return l === 'vi' ? (m + ' phút ' + r + ' giây') : (m + 'm ' + r + 's');
                  }

                  function renderElapsed() {
                    if (!counter) return;
                    var sec = stopped ? stoppedAt : (initialSeconds + Math.floor((Date.now() - startMs) / 1000));
                    if (sec < 0) sec = 0;
                    counter.textContent = formatTime(sec, lang);
                    if (sec * 1000 >= SLOW_MS && !stopped && body) {
                      body.className = 'state-slow';
                    }
                  }

                  function setLang(next) {
                    lang = next === 'vi' ? 'vi' : 'en';
                    if (docEl) docEl.setAttribute('lang', lang);
                    if (btnEn) btnEn.className = lang === 'en' ? 'active' : '';
                    if (btnVi) btnVi.className = lang === 'vi' ? 'active' : '';
                    try {
                      if (typeof document !== 'undefined') {
                        document.title = lang === 'vi' ? 'HNMO — Đang khởi động…' : 'HNMO — Starting…';
                      }
                    } catch (e) {}
                    renderElapsed();
                  }

                  if (btnEn && btnEn.addEventListener) btnEn.addEventListener('click', function () { setLang('en'); });
                  if (btnVi && btnVi.addEventListener) btnVi.addEventListener('click', function () { setLang('vi'); });
                  setLang(lang);

                  if (counter && typeof setInterval === 'function') {
                    timerId = setInterval(renderElapsed, 1000);
                  }

                  function markStopped() {
                    if (stopped) return;
                    stopped = true;
                    stoppedAt = initialSeconds >= 0 ? (initialSeconds + Math.floor((Date.now() - startMs) / 1000)) : 0;
                    if (timerId !== null && typeof clearInterval === 'function') { clearInterval(timerId); timerId = null; }
                    if (body) body.className = 'state-stopped';
                    renderElapsed();
                  }

                  function markRunning(elapsedNowMs) {
                    lastNoAnswerSince = 0;
                    if (stopped) {
                      stopped = false;
                      initialSeconds = stoppedAt;
                      startMs = Date.now();
                      if (body) body.className = '';
                      if (counter && typeof setInterval === 'function' && timerId === null) {
                        timerId = setInterval(renderElapsed, 1000);
                      }
                    }
                    if (elapsedNowMs >= SLOW_MS && body) {
                      body.className = 'state-slow';
                    }
                  }

                  function look() {
                    fetch(location.href, { cache: 'no-store', credentials: 'same-origin', redirect: 'manual' })
                      .then(function (answer) {
                        var isStartingHeader = Boolean(answer.headers.get('{{HeaderName}}'));
                        var isGateway = answer.status === 502 || answer.status === 504;
                        if (!isStartingHeader && !isGateway) {
                          return { ready: true, noAnswer: false };
                        }
                        if (isGateway) {
                          return { ready: false, noAnswer: true };
                        }
                        return { ready: false, noAnswer: false };
                      }, function () {
                        return { ready: false, noAnswer: true };
                      })
                      .then(function (result) {
                        if (result.ready) {
                          location.reload();
                          return;
                        }
                        var now = Date.now();
                        if (result.noAnswer) {
                          if (!lastNoAnswerSince) lastNoAnswerSince = now;
                          if (now - lastNoAnswerSince >= STOPPED_MS) {
                            markStopped();
                          }
                        } else {
                          var totalMs = (initialSeconds >= 0 ? initialSeconds * 1000 : 0) + (now - startMs);
                          markRunning(totalMs);
                        }
                        setTimeout(look, CHECK_MS);
                      });
                  }
                  setTimeout(look, CHECK_MS);
                })();
              </script>
            </body>
            </html>
            """;
    }
}
