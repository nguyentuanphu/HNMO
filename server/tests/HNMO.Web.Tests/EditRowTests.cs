// <copyright file="EditRowTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.Web.AdminPanel.Components.EasyForm;

/// <summary>Tests for the line of a list which opens to edit.</summary>
[TestFixture]
public class EditRowTests
{
    /// <summary>
    /// A switch in the closed line can be clicked. A browser takes the click on a checkbox back when a handler around it
    /// prevents the default action, which a simulated change doesn't show; so the markup must not ask for it.
    /// </summary>
    [Test]
    public void AClickOnASwitchInTheLineIsNotTakenBack()
    {
        using var context = new BunitContext();
        var row = context.Render<EditRow>(p => p.Add(r => r.Title, "Line").Add(r => r.Buttons, "<input type=\"checkbox\" role=\"switch\" />"));

        for (var element = row.Find("input"); element is not null; element = element.ParentElement)
        {
            Assert.That(element.Attributes.Select(a => a.Name), Has.None.Contains("onclick:preventdefault").IgnoreCase, element.TagName);
        }
    }
}
