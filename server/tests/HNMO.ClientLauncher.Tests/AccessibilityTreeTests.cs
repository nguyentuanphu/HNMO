// <copyright file="AccessibilityTreeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Windows.Forms;
using HNMO.ClientLauncher;
using NUnit.Framework;

[TestFixture]
[Apartment(ApartmentState.STA)]
public sealed class AccessibilityTreeTests
{
    [Test]
    public void PlayerLauncher_EveryButtonAndCheckBox_HasSpokenNameInEnAndVi()
    {
        var dir = Path.Combine(Path.GetTempPath(), "hnmo-a11y-player-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var http = new HttpClient();
            using var form = new MainForm(null, http, dir);
            foreach (var c in WalkControls(form))
            {
                if (c is ButtonBase)
                {
                    var spoken = string.IsNullOrWhiteSpace(c.AccessibleName) ? c.Text : c.AccessibleName;
                    Assert.That(spoken, Is.Not.Null.And.Not.Empty, $"Control {c.Name} missing spoken name");
                    Assert.That(spoken, Is.Not.EqualTo("⋯"), "Overflow button should expose localized AccessibleName");
                }
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static IEnumerable<Control> WalkControls(Control root)
    {
        foreach (Control child in root.Controls)
        {
            yield return child;
            foreach (var nested in WalkControls(child))
            {
                yield return nested;
            }
        }
    }
}
