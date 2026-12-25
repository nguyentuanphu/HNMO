// <copyright file="RealmStartingPage.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Globalization;
using System.Net;

/// <summary>
/// The page a host sees at the admin panel's address while a season still starts.
/// It asks every 5 seconds whether the panel answers and opens it then. A plain <c>meta refresh</c> isn't enough: a browser
/// doesn't reload an address with a <c>#</c> part that way, and the sign-up address of the start script has one.
/// </summary>
public static class RealmStartingPage
{
    /// <summary>Seconds between two looks at the panel.</summary>
    public const int CheckSeconds = 5;

    /// <summary>
    /// The response header that marks this page. The page waits only while it sees this header (or no panel at all), so any
    /// other answer of the panel, an error included, is shown to the host.
    /// </summary>
    public const string HeaderName = "X-HNMO-Starting";

    /// <summary>Builds the page in English and Vietnamese.</summary>
    /// <param name="nameEn">The season's English name.</param>
    /// <param name="nameVi">The season's Vietnamese name.</param>
    /// <param name="elapsedSeconds">The seconds since the start, or <see langword="null"/> when they aren't known.</param>
    /// <param name="reasonEn">Why it takes a while, in English, or <see langword="null"/> for the text about the first start.</param>
    /// <param name="reasonVi">The same in Vietnamese.</param>
    /// <returns>The HTML document.</returns>
    public static string Render(string nameEn, string nameVi, int? elapsedSeconds = null, string? reasonEn = null, string? reasonVi = null)
    {
        var en = WebUtility.HtmlEncode(nameEn);
        var vi = WebUtility.HtmlEncode(nameVi);
        var elapsed = elapsedSeconds is { } seconds
            ? $"<p>Elapsed / Đã chạy: <span class=\"elapsed\"><span id=\"elapsed\">{Math.Max(0, seconds).ToString(CultureInfo.InvariantCulture)}</span>s</span></p>"
            : string.Empty;
        var whyEn = WebUtility.HtmlEncode(reasonEn ?? $"The first start of {nameEn} sets up its save database and takes a few minutes.");
        var whyVi = WebUtility.HtmlEncode(reasonVi ?? $"Lần khởi động đầu tiên của {nameVi} thiết lập cơ sở dữ liệu và mất vài phút.");
        return $$"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8" />
              <meta name="viewport" content="width=device-width, initial-scale=1" />
              <noscript><meta http-equiv="refresh" content="{{CheckSeconds}}" /></noscript>
              <title>HNMO — {{en}} is starting… / {{vi}} đang khởi động…</title>
              <style>
                body { font-family: system-ui, -apple-system, sans-serif; background: #0f172a; color: #e2e8f0; margin: 0; display: grid; place-items: center; min-height: 100vh; padding: 24px; box-sizing: border-box; }
                .card { max-width: 520px; width: 100%; box-sizing: border-box; background: #1e293b; border: 1px solid #334155; border-radius: 12px; padding: 24px; box-shadow: 0 12px 32px rgba(0,0,0,.35); }
                h1 { margin: 0 0 8px; font-size: 1.35rem; color: #f8fafc; }
                p { margin: 8px 0; line-height: 1.5; color: #cbd5e1; }
                .elapsed { font-variant-numeric: tabular-nums; color: #38bdf8; font-weight: 600; }
                .note { margin-top: 14px; padding-top: 12px; border-top: 1px solid #334155; font-size: .92rem; color: #94a3b8; }
              </style>
            </head>
            <body>
              <main class="card">
                <h1>{{en}} is starting… / <span lang="vi">{{vi}} đang khởi động…</span></h1>
                {{elapsed}}
                <p>{{whyEn}} This page opens the admin panel by itself when it is ready.</p>
                <p lang="vi">{{whyVi}} Trang này sẽ tự mở trang quản trị khi sẵn sàng.</p>
                <p class="note">One host account works for every season. / <span lang="vi">Một tài khoản chủ máy dùng cho mọi mùa giải.</span></p>
              </main>
              <script>
                (function () {
                  var counter = document.getElementById('elapsed');
                  if (counter) {
                    var shown = Number(counter.textContent), since = Date.now();
                    setInterval(function () { counter.textContent = shown + Math.floor((Date.now() - since) / 1000); }, 1000);
                  }
                  // Nothing answers for a moment when the panel takes over: keep this page then, and look again.
                  function look() {
                    fetch(location.href, { cache: 'no-store', credentials: 'same-origin', redirect: 'manual' })
                      .then(function (answer) { return !answer.headers.get('{{HeaderName}}') && answer.status !== 502 && answer.status !== 504; }, function () { return false; })
                      .then(function (ready) { if (ready) { location.reload(); } else { setTimeout(look, {{CheckSeconds * 1000}}); } });
                  }
                  setTimeout(look, {{CheckSeconds * 1000}});
                })();
              </script>
            </body>
            </html>
            """;
    }
}
