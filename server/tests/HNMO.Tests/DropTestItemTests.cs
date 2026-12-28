// <copyright file="DropTestItemTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.DropRules;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Behavioral tests for <see cref="DropTestItem"/>.
/// </summary>
[TestFixture]
public class DropTestItemTests
{
    /// <summary>
    /// Verifies that <see cref="DropTestItem.Add"/> counts skill, luck, normal option, sockets,
    /// and orders <see cref="DropTestItem.ExcellentOptions"/> by count descending then option number ascending.
    /// </summary>
    [Test]
    public void AddCountsFlagsAndOrdersExcellentOptions()
    {
        var definition = new BasicModel.ItemDefinition { Group = 0, Number = 1, Name = "Short Sword" };
        var line = new DropTestItem(definition, level: 3, isExcellent: true, ancientSet: null);

        var opt1 = new BasicModel.IncreasableItemOption { Number = 1, OptionType = ItemOptionTypes.Excellent };
        var opt2 = new BasicModel.IncreasableItemOption { Number = 2, OptionType = ItemOptionTypes.Excellent };
        var opt3 = new BasicModel.IncreasableItemOption { Number = 3, OptionType = ItemOptionTypes.Excellent };
        var luck = new BasicModel.IncreasableItemOption { Number = 0, OptionType = ItemOptionTypes.Luck };
        var normal = new BasicModel.IncreasableItemOption { Number = 0, OptionType = ItemOptionTypes.Option };

        var item1 = new BasicModel.Item { Definition = definition, HasSkill = true, SocketCount = 2 };
        item1.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = luck });
        item1.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = normal });
        item1.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = opt2 });
        item1.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = opt3 });

        var item2 = new BasicModel.Item { Definition = definition, HasSkill = false, SocketCount = 0 };
        item2.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = opt3 });
        item2.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = opt1 });

        line.Add(item1);
        line.Add(item2);

        Assert.Multiple(() =>
        {
            Assert.That(line.Count, Is.EqualTo(2));
            Assert.That(line.WithSkill, Is.EqualTo(1));
            Assert.That(line.WithLuck, Is.EqualTo(1));
            Assert.That(line.WithOption, Is.EqualTo(1));
            Assert.That(line.WithSockets, Is.EqualTo(1));
            Assert.That(line.ExcellentOptions, Is.EqualTo(new[] { (opt3, 2), (opt1, 1), (opt2, 1) }));
        });
    }
}
