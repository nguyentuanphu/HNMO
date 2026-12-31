// <copyright file="UxGuide32SynonymSearchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Linq;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>
/// UX-GUIDE-32: Verifies EN + VI synonym &amp; host-question search ranking in top 3 results for Ctrl+K and FAQ search.
/// </summary>
[TestFixture]
public class UxGuide32SynonymSearchTests
{
    [TestCase("đồ shop chưa +0", "merchants")]
    [TestCase("shop item level 0", "merchants")]
    [TestCase("cloudflare", "online-guide")]
    [TestCase("mở online", "online-guide")]
    [TestCase("season A B", "seasons")]
    [TestCase("khôi phục", "db-log-retention")]
    [TestCase("hoàn tác", "db-log-retention")]
    [TestCase("xoay camera", "help-hub")]
    [TestCase("bản thử nghiệm", "updates")]
    [TestCase("canary", "updates")]
    public void SynonymQueries_ReturnTargetRouteInTopThree_ForBothEnAndVi(string query, string expectedRoute)
    {
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var cultureName in new[] { "en-US", "vi-VN" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);

                var faqTop3 = HostFaqCatalog.Search(query, 3).Select(x => x.TargetRoute.TrimStart('/')).ToArray();
                Assert.That(faqTop3, Does.Contain(expectedRoute), $"FAQ search ({cultureName}) for '{query}' expected '{expectedRoute}' in top 3: [{string.Join(", ", faqTop3)}].");

                var paletteTop3 = CommandPalette.Search(query, 10).Take(3).Select(x => x.Route.TrimStart('/')).ToArray();
                Assert.That(paletteTop3, Does.Contain(expectedRoute), $"Ctrl+K search ({cultureName}) for '{query}' expected '{expectedRoute}' in top 3: [{string.Join(", ", paletteTop3)}].");
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }
}
