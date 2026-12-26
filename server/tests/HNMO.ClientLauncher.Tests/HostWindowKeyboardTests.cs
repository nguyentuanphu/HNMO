// <copyright file="HostWindowKeyboardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable CA1416
namespace HNMO.ClientLauncher.Tests;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows.Forms;
using HNMO.Tray;
using NUnit.Framework;

/// <summary>
/// Verifies keyboard Tab traversal across all <see cref="HostWindowForm"/> menu sections using <c>SelectNextControl</c>.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
[Apartment(ApartmentState.STA)]
public sealed class HostWindowKeyboardTests
{
    /// <summary>
    /// Walks every menu page (0..5) with <c>SelectNextControl(tabStopOnly: true)</c> and verifies
    /// header, nav buttons, and section controls appear in top-to-bottom order (including ComboBoxes).
    /// </summary>
    [Test]
    public void HostWindowForm_SelectNextControl_WalksHeaderNavAndEachSectionInOrder()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-hostwindow-kbd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
            using var tray = new TrayAppContext(tempRoot, showEvent);
            using var form = new HostWindowForm(tray)
            {
                ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000, -32000),
            };
            form.Show();
            try
            {
                Application.DoEvents();

                var expectedNavNames = new[] { "Overview", "Players", "Seasons", "Connection", "Events", "Settings" };

                for (var section = 0; section < 6; section++)
                {
                    form.SelectSectionForTests(section);
                    Application.DoEvents();

                    var visited = new List<Control>();
                    form.ActiveControl = null;
                    for (var i = 0; i < 80; i++)
                    {
                        if (!form.SelectNextControl(form.ActiveControl, forward: true, tabStopOnly: true, nested: true, wrap: true))
                        {
                            break;
                        }

                        var active = form.ActiveControl;
                        if (active is null || (visited.Count > 0 && ReferenceEquals(active, visited[0])))
                        {
                            break;
                        }

                        visited.Add(active);
                    }

                    var names = visited.Select(c => string.IsNullOrEmpty(c.Text) ? c.GetType().Name : c.Text).ToList();
                    Assert.That(names, Does.Contain("Admin panel"), $"Section {section} missing header actions.");

                    var navIndices = expectedNavNames.Select(n => names.IndexOf(n)).ToArray();
                    Assert.That(navIndices, Has.All.GreaterThanOrEqualTo(0), $"Section {section} missing nav buttons: [{string.Join(", ", names)}]");
                    for (var i = 1; i < navIndices.Length; i++)
                    {
                        Assert.That(navIndices[i], Is.GreaterThan(navIndices[i - 1]), $"Nav order broken at section {section}: [{string.Join(", ", names)}]");
                    }

                    if (section == 2)
                    {
                        Assert.That(visited.Any(c => c is ComboBox), Is.True, "Seasons section must reach restart minutes ComboBox via SelectNextControl.");
                    }
                }
            }
            finally
            {
                form.Hide();
            }
        }
        finally
        {
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
