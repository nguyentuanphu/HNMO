// <copyright file="GameFilesOverlayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

/// <summary>
/// Verifies N88: per-season World Editor overlay files are served before packed/base data,
/// deleting the overlay restores the original file, seasons stay isolated, and traversal is blocked.
/// </summary>
[TestFixture]
public sealed class GameFilesOverlayTests
{
    private static async Task<(int StatusCode, string Body)> ServeAsync(GameFiles files, string relPath)
    {
        var ctx = new DefaultHttpContext();
        using var ms = new MemoryStream();
        ctx.Response.Body = ms;
        var handled = await files.TryServeAsync(ctx, relPath).ConfigureAwait(false);
        ms.Position = 0;
        using var reader = new StreamReader(ms, Encoding.UTF8);
        var body = await reader.ReadToEndAsync().ConfigureAwait(false);
        return (handled ? ctx.Response.StatusCode : 404, body);
    }

    /// <summary>Overlay file wins over base data, removing it restores original, and path traversal is rejected.</summary>
    [Test]
    public async Task Overlay_ServedBeforeBase_RestoresOriginalWhenRemoved_AndIsolatesSeasonsAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-n88-overlay-" + Guid.NewGuid().ToString("N"));
        var baseDir = Path.Combine(root, "data");
        var overlayS6 = Path.Combine(baseDir, "editor-overlay", "s6");
        var overlayS9 = Path.Combine(baseDir, "editor-overlay", "s9");
        Directory.CreateDirectory(Path.Combine(baseDir, "World6"));
        Directory.CreateDirectory(Path.Combine(overlayS6, "World6"));
        Directory.CreateDirectory(Path.Combine(overlayS9, "World6"));

        var baseFile = Path.Combine(baseDir, "World6", "meta.json");
        var s6File = Path.Combine(overlayS6, "World6", "meta.json");
        var s9File = Path.Combine(overlayS9, "World6", "meta.json");
        var secretFile = Path.Combine(root, "secret.json");

        await File.WriteAllTextAsync(baseFile, "{\"src\":\"original\"}").ConfigureAwait(false);
        await File.WriteAllTextAsync(s6File, "{\"src\":\"overlay-s6\"}").ConfigureAwait(false);
        await File.WriteAllTextAsync(s9File, "{\"src\":\"overlay-s9\"}").ConfigureAwait(false);
        await File.WriteAllTextAsync(secretFile, "{\"secret\":true}").ConfigureAwait(false);

        try
        {
            using var s6Files = new GameFiles(baseDir);
            s6Files.SetOverlayRoot(overlayS6);

            using var s9Files = new GameFiles(baseDir);
            s9Files.SetOverlayRoot(overlayS9);

            var (_, s6Body) = await ServeAsync(s6Files, "World6/meta.json").ConfigureAwait(false);
            var (_, s9Body) = await ServeAsync(s9Files, "World6/meta.json").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(s6Body, Is.EqualTo("{\"src\":\"overlay-s6\"}"));
                Assert.That(s9Body, Is.EqualTo("{\"src\":\"overlay-s9\"}"));
            });

            // Remove s6 overlay -> original base data is served again, s9 stays untouched.
            File.Delete(s6File);
            var (_, restoredBody) = await ServeAsync(s6Files, "World6/meta.json").ConfigureAwait(false);
            var (_, s9StillBody) = await ServeAsync(s9Files, "World6/meta.json").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(restoredBody, Is.EqualTo("{\"src\":\"original\"}"));
                Assert.That(s9StillBody, Is.EqualTo("{\"src\":\"overlay-s9\"}"));
            });

            // Traversal outside overlay root is rejected.
            var (travStatus, _) = await ServeAsync(s6Files, "../../../secret.json").ConfigureAwait(false);
            Assert.That(travStatus, Is.EqualTo(404));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
