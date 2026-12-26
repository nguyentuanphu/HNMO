// <copyright file="GamePicture.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.GamePictures;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using Microsoft.AspNetCore.Components;

/// <summary>The game's own picture of a thing which is otherwise only a number.</summary>
public partial class GamePicture
{
    private const double MaximumItemScale = 2.5;
    private const string Folder = "_content/HNMO.Web.Shared/img/game/";

    /// <summary>Gets or sets the kind.</summary>
    [Parameter]
    public GamePictureKind Kind { get; set; }

    /// <summary>Gets or sets the item group; only for items.</summary>
    [Parameter]
    public int Group { get; set; }

    /// <summary>Gets or sets the number.</summary>
    [Parameter]
    public int Number { get; set; }

    /// <summary>Gets or sets the item level; used when an item has level-specific icons.</summary>
    [Parameter]
    public int Level { get; set; }

    /// <summary>Gets or sets the object itself, in place of the kind and the number.</summary>
    [Parameter]
    public object? Object { get; set; }

    /// <summary>Gets or sets the width and height of the frame, in pixels.</summary>
    [Parameter]
    public int Size { get; set; } = 48;

    /// <summary>Gets or sets a value indicating whether an empty frame keeps the place of a missing picture.</summary>
    [Parameter]
    public bool KeepSpace { get; set; }

    private string BoxStyle => FormattableString.Invariant($"width:{this.Size}px;height:{this.Size}px");

    private string? MapUrl => this.Resolved is { Kind: GamePictureKind.Map } map && GamePictureSheets.MapFileNumber(map.Number) is { } fileNumber
        ? FormattableString.Invariant($"{Folder}map_{fileNumber}.webp")
        : null;

    private string? ItemStyle
    {
        get
        {
            if (this.Resolved is not { Kind: GamePictureKind.Item } item || GamePictureSheets.FindItem(item.Group, item.Number) is not { } cut)
            {
                return null;
            }

            if (this.Level > 0 && item.Group == 14 && item.Number == 11 && this.Level <= 15)
            {
                var boxSize = Math.Max(16, this.Size - 8);
                return FormattableString.Invariant($"width:{boxSize}px;height:{boxSize}px;background-image:url(_content/HNMO.Web.ItemEditor/img/items/item_{item.Group}_{item.Number}_{this.Level}.png);background-size:contain;background-position:center;background-repeat:no-repeat");
            }

            // Without its empty edges the drawing fills the box; tiny drawings aren't blown up without limit.
            double width = cut.Right - cut.Left;
            double height = cut.Bottom - cut.Top;
            var scale = Math.Min(MaximumItemScale, (this.Size - 8) / Math.Max(width, height));
            return FormattableString.Invariant($"width:{width * scale:0.##}px;height:{height * scale:0.##}px;background-image:url(_content/HNMO.Web.ItemEditor/img/items/item_{item.Group}_{item.Number}_0.png);background-size:{cut.Width * scale:0.##}px {cut.Height * scale:0.##}px;background-position:-{cut.Left * scale:0.##}px -{cut.Top * scale:0.##}px");
        }
    }

    private string? SheetStyle
    {
        get
        {
            if (this.Resolved is not { Kind: GamePictureKind.Npc or GamePictureKind.Monster or GamePictureKind.Skill } picture
                || GamePictureSheets.Find(picture.Kind, picture.Number) is not { } place)
            {
                return null;
            }

            var isSkill = picture.Kind == GamePictureKind.Skill;
            double height = this.Size - 8;
            var width = isSkill ? height * 40 / 56 : height;
            var sheet = isSkill ? "skills" : "monsters";
            return FormattableString.Invariant($"width:{width:0.##}px;height:{height:0.##}px;background-image:url({Folder}{sheet}.webp);background-size:{width * GamePictureSheets.Columns:0.##}px auto;background-position:-{place.Column * width:0.##}px -{place.Row * height:0.##}px");
        }
    }

    private (GamePictureKind Kind, int Group, int Number)? Resolved => this.Object switch
    {
        null => (this.Kind, this.Group, this.Number),
        ItemDefinition item => (GamePictureKind.Item, item.Group, item.Number),
        MonsterDefinition monster => (GamePictureKind.Monster, 0, monster.Number),
        GameMapDefinition map => (GamePictureKind.Map, 0, map.Number),
        Skill skill => (GamePictureKind.Skill, 0, skill.Number),
        _ => null,
    };

    /// <summary>Determines whether objects of a type can have a picture.</summary>
    /// <param name="type">The type.</param>
    /// <returns><see langword="true"/> for items, monsters, maps and skills.</returns>
    public static bool HasPictures(Type type) =>
        typeof(ItemDefinition).IsAssignableFrom(type)
        || typeof(MonsterDefinition).IsAssignableFrom(type)
        || typeof(GameMapDefinition).IsAssignableFrom(type)
        || typeof(Skill).IsAssignableFrom(type);
}
