// <copyright file="NameSearchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Web.Shared.Services;
using NUnit.Framework;

/// <summary>Tests for <see cref="NameSearch"/>.</summary>
[TestFixture]
public sealed class NameSearchTests
{
    [Test]
    public void MatchesFoldsVietnameseAccentsAndChecksAllWordsAcrossLanguages()
    {
        var item = new ItemDefinition
        {
            Name = new LocalizedString("Dragon Sword").WithTranslation(CultureInfo.GetCultureInfo("vi"), "Kiếm Rồng Đỏ"),
        };

        Assert.Multiple(() =>
        {
            Assert.That(NameSearch.Matches(item, null), Is.True);
            Assert.That(NameSearch.Matches(item, "   "), Is.True);
            Assert.That(NameSearch.Matches(item, "dragon"), Is.True);
            Assert.That(NameSearch.Matches(item, "sword dragon"), Is.True);
            Assert.That(NameSearch.Matches(item, "kiem rong do"), Is.True);
            Assert.That(NameSearch.Matches(item, "ĐỎ kiếm"), Is.True);
            Assert.That(NameSearch.Matches(item, "dragon kiếm"), Is.False);
            Assert.That(NameSearch.Matches(new GameMapDefinition { Name = "Thành Lorencia" }, "thanh"), Is.True);
        });
    }
}
