// <copyright file="GmManagerFormatAuditTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Reflection;
using HNMO.Web.AdminPanel.Pages;
using NUnit.Framework;

/// <summary>
/// Unit tests for server coverage row 172 (<see cref="GmManager"/> <c>FormatAuditOutcome</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class GmManagerFormatAuditTests
{
    private CultureInfo? _savedUiCulture;

    [SetUp]
    public void SaveCulture() => this._savedUiCulture = CultureInfo.CurrentUICulture;

    [TearDown]
    public void RestoreCulture()
    {
        if (this._savedUiCulture is not null)
        {
            CultureInfo.CurrentUICulture = this._savedUiCulture;
        }
    }

    /// <summary>
    /// Verifies that <c>FormatAuditOutcome</c> keeps English outcomes verbatim and translates all
    /// known outcomes (including missing-permissions) when UI culture is Vietnamese.
    /// </summary>
    [Test]
    public void Row172_GmManager_FormatAuditOutcome_TranslatesInVietnameseAndPreservesEnglish()
    {
        var method = typeof(GmManager).GetMethod("FormatAuditOutcome", BindingFlags.NonPublic | BindingFlags.Static)!;

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        Assert.That((string)method.Invoke(null, ["Allowed"])!, Is.EqualTo("Allowed"));

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        Assert.Multiple(() =>
        {
            Assert.That((string)method.Invoke(null, [string.Empty])!, Is.EqualTo(string.Empty));
            Assert.That((string)method.Invoke(null, ["Allowed"])!, Is.EqualTo("Cho phép"));
            Assert.That((string)method.Invoke(null, ["Allowed (legacy unlisted GM)"])!, Is.EqualTo("Cho phép (GM cũ chưa liệt kê)"));
            Assert.That((string)method.Invoke(null, ["Denied (GM not listed in GM Manager)"])!, Is.EqualTo("Từ chối (GM chưa có trong Quản lý GM)"));
            Assert.That((string)method.Invoke(null, ["Denied (missing Ban, Kick)"])!, Is.EqualTo("Từ chối (thiếu Ban, Kick)"));
            Assert.That((string)method.Invoke(null, ["Other outcome"])!, Is.EqualTo("Other outcome"));
        });
    }
}
