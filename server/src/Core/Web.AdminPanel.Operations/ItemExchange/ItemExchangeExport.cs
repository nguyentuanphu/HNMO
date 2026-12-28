// <copyright file="ItemExchangeExport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations.ItemExchange;

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence;

/// <summary>Builds the v2 ItemExchange JSON payload and left-out item report (§3.6).</summary>
public static class ItemExchangeExport
{
    /// <summary>Export format version.</summary>
    public const int FormatVersion = 2;

    /// <summary>Export source identifier.</summary>
    public const string Source = "HNMO";

    /// <summary>Client game version.</summary>
    public const string ClientGameVersion = "season6";

    /// <summary>Maximum exported item group.</summary>
    public const byte MaxGroup = 15;

    /// <summary>Maximum exported item number.</summary>
    public const short MaxNumber = 511;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NewLine = "\n",
    };

    /// <summary>Serializes eligible <paramref name="definitions"/> as UTF-8 without BOM terminated by a single LF.</summary>
    /// <param name="definitions">The item definitions.</param>
    /// <returns>The UTF-8 JSON bytes.</returns>
    public static byte[] BuildJsonBytes(IEnumerable<ItemDefinition> definitions)
    {
        var items = definitions
            .Where(d => d.Group <= MaxGroup && d.Number is >= 0 and <= MaxNumber)
            .OrderBy(d => d.Group)
            .ThenBy(d => d.Number)
            .ThenBy(d => d is IIdentifiable ident ? ident.Id : Guid.Empty)
            .Select(d => new ItemExchangeField
            {
                Group = d.Group,
                Number = d.Number,
                Name = d.Name.ToString() ?? string.Empty,
                Width = d.Width,
                Height = d.Height,
            })
            .ToList();

        var payload = new
        {
            version = FormatVersion,
            source = Source,
            clientGameVersion = ClientGameVersion,
            items,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions).TrimEnd('\r', '\n') + "\n";
        return Encoding.UTF8.GetBytes(json);
    }

    /// <summary>Returns items excluded by group/number bounds sorted by group then number.</summary>
    /// <param name="definitions">The item definitions.</param>
    /// <returns>The excluded items.</returns>
    public static IReadOnlyList<ItemDefinition> GetLeftOutItems(IEnumerable<ItemDefinition> definitions)
        => definitions
            .Where(d => d.Group > MaxGroup || d.Number is < 0 or > MaxNumber)
            .OrderBy(d => d.Group)
            .ThenBy(d => d.Number)
            .ToList();
}
