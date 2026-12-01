// <copyright file="MapCardsCultureTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.ComponentModel;
using System.Globalization;
using Bunit;
using HNMO.Web.Map;
using HNMO.Web.Map.Components;
using Moq;

/// <summary>
/// Tests the culture used when a background game event refreshes the map cards.
/// </summary>
[TestFixture]
public sealed class MapCardsCultureTests
{
    /// <summary>
    /// Verifies the map count updates and the image description keeps the operator's selected culture.
    /// </summary>
    /// <param name="selectedLanguage">The language selected in Admin.</param>
    /// <param name="notificationLanguage">The language used by the game notification thread.</param>
    /// <param name="expectedDescription">The localized map description.</param>
    /// <returns>The test task.</returns>
    [TestCase("vi", "en", "Địa hình của Lorencia")]
    [TestCase("en", "vi", "Terrain of Lorencia")]
    public async Task BackgroundRefreshUsesSelectedCultureAsync(string selectedLanguage, string notificationLanguage, string expectedDescription)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var selectedCulture = CultureInfo.GetCultureInfo(selectedLanguage);
            CultureInfo.CurrentCulture = selectedCulture;
            CultureInfo.CurrentUICulture = selectedCulture;
            using var context = new BunitContext();
            var playerCount = 0;
            var map = new Mock<IGameMapInfo>();
            map.SetupGet(m => m.MapName).Returns("Lorencia");
            map.SetupGet(m => m.MapNumber).Returns((short)32000);
            map.SetupGet(m => m.TerrainData).Returns(new byte[ushort.MaxValue + 3]);
            map.SetupGet(m => m.PlayerCount).Returns(() => playerCount);
            var server = new Mock<IObservableGameServer>();
            server.SetupGet(s => s.Maps).Returns([map.Object]);
            var cards = context.Render<MapCards>(parameters => parameters.Add(c => c.GameServer, server.Object));
            Assert.That(cards.Find("img").GetAttribute("alt"), Is.EqualTo(expectedDescription));

            await Task.Run(() =>
            {
                var notificationCulture = CultureInfo.GetCultureInfo(notificationLanguage);
                CultureInfo.CurrentCulture = notificationCulture;
                CultureInfo.CurrentUICulture = notificationCulture;
                playerCount = 1;
                server.Raise(s => s.PropertyChanged += null, new PropertyChangedEventArgs(nameof(IObservableGameServer.Maps)));
            }).ConfigureAwait(false);

            cards.WaitForAssertion(() =>
            {
                Assert.That(cards.Find(".card-text").TextContent.Trim(), Does.EndWith(": 1"));
                Assert.That(cards.Find("img").GetAttribute("alt"), Is.EqualTo(expectedDescription));
            });
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }
}
