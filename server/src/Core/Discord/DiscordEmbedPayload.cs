// <copyright file="DiscordEmbedPayload.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>Normalized Discord embed payload with length limits and batching (§5.3).</summary>
public sealed record DiscordEmbedPayload(
    string Title,
    string Description,
    int Color,
    DateTime TimestampUtc,
    string? Footer = null)
{
    /// <summary>Maximum embeds per Discord message (§5.3).</summary>
    public const int MaxEmbedsPerMessage = 10;

    /// <summary>Maximum combined text length per Discord message (§5.3).</summary>
    public const int MaxTotalTextLength = 6000;

    /// <summary>Gets the combined UTF-16 text length (<c>Title + Description + Footer</c>).</summary>
    public int TextLength => this.Title.Length + this.Description.Length + (this.Footer?.Length ?? 0);

    /// <summary>Returns a copy with <see cref="Title"/>, <see cref="Description"/>, and <see cref="Footer"/> clamped to Discord field and total message limits.</summary>
    /// <returns>The clamped payload.</returns>
    public DiscordEmbedPayload Limit()
    {
        var title = DiscordFormatting.TruncateWithEllipsis(this.Title, DiscordFormatting.MaxTitleLength);
        var description = DiscordFormatting.TruncateWithEllipsis(this.Description, DiscordFormatting.MaxDescriptionLength);
        var footer = this.Footer is null ? null : DiscordFormatting.TruncateWithEllipsis(this.Footer, DiscordFormatting.MaxFooterLength);

        var excess = title.Length + description.Length + (footer?.Length ?? 0) - MaxTotalTextLength;
        if (excess > 0)
        {
            if (footer is not null)
            {
                var remainingFooter = footer.Length - excess;
                if (remainingFooter <= 0)
                {
                    excess -= footer.Length;
                    footer = null;
                }
                else
                {
                    footer = DiscordFormatting.TruncateWithEllipsis(footer, remainingFooter);
                    excess = 0;
                }
            }

            if (excess > 0)
            {
                var remainingDescription = description.Length - excess;
                if (remainingDescription <= 0)
                {
                    excess -= description.Length;
                    description = string.Empty;
                }
                else
                {
                    description = DiscordFormatting.TruncateWithEllipsis(description, remainingDescription);
                    excess = 0;
                }
            }

            if (excess > 0)
            {
                var remainingTitle = title.Length - excess;
                title = remainingTitle <= 0 ? string.Empty : DiscordFormatting.TruncateWithEllipsis(title, remainingTitle);
            }
        }

        return new(title, description, this.Color, DateTime.SpecifyKind(this.TimestampUtc, DateTimeKind.Utc), footer);
    }

    /// <summary>Splits <paramref name="embeds"/> into batches of up to 10 embeds and &lt;= 6000 total chars (§5.3).</summary>
    /// <param name="embeds">The embeds to batch.</param>
    /// <returns>Ordered message batches.</returns>
    public static IReadOnlyList<IReadOnlyList<DiscordEmbedPayload>> BatchEmbeds(IEnumerable<DiscordEmbedPayload> embeds)
    {
        ArgumentNullException.ThrowIfNull(embeds);

        var result = new List<IReadOnlyList<DiscordEmbedPayload>>();
        var current = new List<DiscordEmbedPayload>(MaxEmbedsPerMessage);
        var currentLength = 0;

        foreach (var raw in embeds)
        {
            var limited = raw.Limit();
            if (current.Count > 0 && (current.Count >= MaxEmbedsPerMessage || currentLength + limited.TextLength > MaxTotalTextLength))
            {
                result.Add(current);
                current = new List<DiscordEmbedPayload>(MaxEmbedsPerMessage);
                currentLength = 0;
            }

            current.Add(limited);
            currentLength += limited.TextLength;
        }

        if (current.Count > 0)
        {
            result.Add(current);
        }

        return result;
    }
}
