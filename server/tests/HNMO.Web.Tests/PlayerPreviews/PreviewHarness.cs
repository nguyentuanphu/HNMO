// <copyright file="PreviewHarness.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.PlayerPreviews;

using System.Globalization;
using System.IO;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Draws the previews of the player's side for one season and one language of the panel.</summary>
internal sealed class PreviewHarness : IDisposable
{
    /// <summary>A text of the host which would run, if a page took it as markup.</summary>
    public const string Script = "<script>alert(1)</script>";

    private readonly CultureInfo _previousUiCulture = CultureInfo.CurrentUICulture;

    /// <summary>Initializes a new instance of the <see cref="PreviewHarness"/> class.</summary>
    /// <param name="language">The language of the panel; the preview starts with it, too.</param>
    /// <param name="season">The season of the panel.</param>
    public PreviewHarness(string language = "en", string season = HnmoSeasonInstance.SeasonSix)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        this.Context.JSInterop.Mode = JSRuntimeMode.Loose;
        this.Context.Services.AddSingleton(new AdminPanelSeason(season));
    }

    /// <summary>Gets the test context.</summary>
    public BunitContext Context { get; } = new();

    /// <summary>Checks that nothing in a preview can be followed, pressed or run.</summary>
    /// <typeparam name="TComponent">The component.</typeparam>
    /// <param name="cut">The preview.</param>
    public static void AssertHarmless<TComponent>(IRenderedComponent<TComponent> cut)
        where TComponent : IComponent
    {
        foreach (var selector in new[] { "script", "a", "button", "form", "iframe" })
        {
            Assert.That(cut.FindAll(selector), Is.Empty, selector);
        }
    }

    /// <summary>Reads a file of the repository.</summary>
    /// <param name="parts">The path in the repository.</param>
    /// <returns>The text, with simple line breaks.</returns>
    public static string ReadRepositoryFile(params string[] parts)
    {
        var relativePath = Path.Combine(parts);
        for (var directory = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate).Replace("\r\n", "\n", StringComparison.Ordinal);
            }
        }

        throw new FileNotFoundException(relativePath);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Context.Dispose();
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }
}
