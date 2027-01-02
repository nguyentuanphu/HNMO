// <copyright file="HnmoDropGuideHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>
/// Handles in-game Drop Guide queries (<c>C2 F5 89</c> request / <c>C2 F5 8A</c> response)
/// backed strictly by the running server's live <see cref="GameConfiguration"/> (no static wiki tables).
/// </summary>
[PlugIn]
[Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.HnmoDropGuideHandlerPlugIn_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.HnmoDropGuideHandlerPlugIn_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
[Guid("B7A3F218-9E4C-4D62-8A1F-3C5E7B9D0412")]
[MinimumClient(0, 0, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoDropGuideHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Client-to-server request subcode (<c>F5 89</c>).</summary>
    public const byte RequestSubCode = 0x89;

    /// <summary>Server-to-client response subcode (<c>F5 8A</c>).</summary>
    public const byte ResponseSubCode = 0x8A;

    private const int MaxSources = 30;
    private const int MaxWorldPools = 20;
    private const int MaxSearchResults = 24;
    private const int MaxQueryLength = 64;

    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 10, perSecond: 2.0);

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => RequestSubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is null || !RateLimiter.TryTake(player))
        {
            return;
        }

        var config = player.GameContext.Configuration;
        if (!IsItemGuideEnabled(config))
        {
            await SendResponseAsync(player, new DropGuideResponseDto { Enabled = false }).ConfigureAwait(false);
            return;
        }

        DropGuideRequestDto? request = null;
        var json = ExtractJsonPayload(packet.Span);
        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                request = JsonSerializer.Deserialize<DropGuideRequestDto>(json, JsonOptions);
            }
            catch (JsonException)
            {
                await SendResponseAsync(player, new DropGuideResponseDto { Enabled = true, Error = "invalid_json" }).ConfigureAwait(false);
                return;
            }
        }

        var response = BuildResponse(player.GameContext.Configuration, request);
        await SendResponseAsync(player, response).ConfigureAwait(false);
    }

    /// <summary>Returns whether the host has enabled the item drop guide for this server's <see cref="WebsitePlugIn"/>.</summary>
    /// <param name="configuration">The running server's game configuration.</param>
    /// <returns><see langword="true"/> when <see cref="WebsitePlugIn"/> is active and <see cref="WebsiteConfiguration.ItemGuideEnabled"/> is true.</returns>
    internal static bool IsItemGuideEnabled(GameConfiguration configuration)
    {
        var plugIn = configuration.PlugInConfigurations
            .FirstOrDefault(p => p.TypeId == typeof(WebsitePlugIn).GUID);
        if (plugIn is null || !plugIn.IsActive)
        {
            return false;
        }

        var websiteConfig = plugIn.GetConfiguration<WebsiteConfiguration>(referenceHandler: null);
        return websiteConfig is { ItemGuideEnabled: true };
    }

    /// <summary>Builds a live drop-guide response from <paramref name="configuration"/>.</summary>
    /// <param name="configuration">The running server's game configuration.</param>
    /// <param name="request">Optional item lookup or search query.</param>
    /// <returns>The response payload DTO.</returns>
    internal static DropGuideResponseDto BuildResponse(GameConfiguration configuration, DropGuideRequestDto? request)
    {
        var response = new DropGuideResponseDto { Enabled = true };
        var query = request?.Query?.Trim();
        if (!string.IsNullOrEmpty(query) && query.Length > MaxQueryLength)
        {
            query = query[..MaxQueryLength];
        }

        ItemDefinition? selectedItem = null;
        if (request?.Group is >= 0 and <= byte.MaxValue && request.Number is >= 0 and <= short.MaxValue)
        {
            selectedItem = configuration.Items.FirstOrDefault(i =>
                i.IsActive && i.Group == request.Group.Value && i.Number == request.Number.Value);
        }

        if (!string.IsNullOrEmpty(query))
        {
            var matches = configuration.Items
                .Where(i => i.IsActive && MatchesQuery(i, query))
                .OrderBy(i => i.Group)
                .ThenBy(i => i.Number)
                .Take(MaxSearchResults)
                .ToList();

            foreach (var match in matches)
            {
                response.Results.Add(new DropGuideItemSummaryDto
                {
                    Group = match.Group,
                    Number = match.Number,
                    NameEn = GetEn(match.Name),
                    NameVi = GetViOrEn(match.Name),
                });
            }

            selectedItem ??= matches.FirstOrDefault();
        }

        if (selectedItem is null)
        {
            return response;
        }

        response.Item = new DropGuideItemSummaryDto
        {
            Group = selectedItem.Group,
            Number = selectedItem.Number,
            NameEn = GetEn(selectedItem.Name),
            NameVi = GetViOrEn(selectedItem.Name),
        };

        var seenSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var map in configuration.Maps.Where(m => m.IsActive))
        {
            var mapEn = GetEn(map.Name);
            var mapVi = GetViOrEn(map.Name);
            var mapHasItem = map.DropItemGroups.Any(g => g.PossibleItems.Any(i => i.Group == selectedItem.Group && i.Number == selectedItem.Number));

            foreach (var spawn in map.MonsterSpawns)
            {
                var monster = spawn.MonsterDefinition;
                if (monster is null || !monster.IsActive || monster.ObjectKind != NpcObjectKind.Monster)
                {
                    continue;
                }

                var monsterHasItem = monster.DropItemGroups.Any(g => g.PossibleItems.Any(i => i.Group == selectedItem.Group && i.Number == selectedItem.Number));
                if (!monsterHasItem && !mapHasItem)
                {
                    continue;
                }

                var key = $"{map.Number}:{monster.Number}";
                if (!seenSources.Add(key))
                {
                    continue;
                }

                var level = (int)(monster.Attributes.FirstOrDefault(a => a.AttributeDefinition == Stats.Level)?.Value ?? 0);
                response.Sources.Add(new DropGuideSourceDto
                {
                    MapEn = mapEn,
                    MapVi = mapVi,
                    MonsterEn = GetEn(monster.Designation),
                    MonsterVi = GetViOrEn(monster.Designation),
                    Level = level,
                    MonsterPool = monsterHasItem,
                });

                if (response.Sources.Count >= MaxSources)
                {
                    break;
                }
            }

            if (response.Sources.Count >= MaxSources)
            {
                break;
            }
        }

        foreach (var group in configuration.DropItemGroups)
        {
            if (group.PossibleItems.All(i => i.Group != selectedItem.Group || i.Number != selectedItem.Number))
            {
                continue;
            }

            var rawDesc = group.Description.GetTranslation(English);
            var nameEn = string.IsNullOrWhiteSpace(rawDesc) ? "World drop" : rawDesc;
            var nameVi = GetViOrEn(group.Description);
            if (string.IsNullOrWhiteSpace(nameVi))
            {
                nameVi = nameEn;
            }

            response.WorldPools.Add(new DropGuideWorldPoolDto
            {
                NameEn = nameEn,
                NameVi = nameVi,
                MinLevel = group.MinimumMonsterLevel ?? 0,
                MaxLevel = group.MaximumMonsterLevel ?? 0,
            });

            if (response.WorldPools.Count >= MaxWorldPools)
            {
                break;
            }
        }

        // Boxes / event rewards containing the selected item (matches WebsiteItemGuideCatalogue.foundInBoxes).
        var seenBoxes = new HashSet<(byte Group, short Number, byte Level)>();
        foreach (var box in configuration.Items)
        {
            if (!box.IsActive)
            {
                continue;
            }

            foreach (var pool in box.DropItems)
            {
                if (pool.Chance <= 0 || pool.PossibleItems.All(i => i.Group != selectedItem.Group || i.Number != selectedItem.Number))
                {
                    continue;
                }

                if (!seenBoxes.Add((box.Group, box.Number, pool.SourceItemLevel)))
                {
                    continue;
                }

                response.FoundInBoxes.Add(new DropGuideBoxSourceDto
                {
                    NameEn = GetEn(box.Name),
                    NameVi = GetViOrEn(box.Name),
                    Level = pool.SourceItemLevel,
                });

                if (response.FoundInBoxes.Count >= MaxWorldPools)
                {
                    break;
                }
            }

            if (response.FoundInBoxes.Count >= MaxWorldPools)
            {
                break;
            }
        }

        return response;
    }

    private static bool MatchesQuery(ItemDefinition item, string query)
    {
        var en = item.Name.GetTranslation(English);
        if (!string.IsNullOrEmpty(en) && en.Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var vi = item.Name.GetTranslation(Vietnamese);
        return !string.IsNullOrEmpty(vi) && vi.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetEn(LocalizedString text)
        => text.GetTranslation(English) ?? string.Empty;

    private static string GetViOrEn(LocalizedString text)
    {
        var vi = text.GetTranslation(Vietnamese);
        return string.IsNullOrWhiteSpace(vi) ? GetEn(text) : vi;
    }

    private static string ExtractJsonPayload(ReadOnlySpan<byte> packet)
    {
        if (packet.Length <= 5)
        {
            return string.Empty;
        }

        var payload = packet[5..].TrimEnd((byte)0);
        return payload.IsEmpty ? string.Empty : Encoding.UTF8.GetString(payload);
    }

    private static async ValueTask SendResponseAsync(Player player, DropGuideResponseDto response)
    {
        if (player is not RemotePlayer { Connection: { Connected: true } connection })
        {
            return;
        }

        var json = JsonSerializer.Serialize(response, JsonOptions);
        var jsonBytes = Encoding.UTF8.GetBytes(json);
        var totalLength = 5 + jsonBytes.Length;
        if (totalLength > ushort.MaxValue)
        {
            return;
        }

        var buffer = new byte[totalLength];
        buffer[0] = 0xC2;
        buffer[1] = (byte)((totalLength >> 8) & 0xFF);
        buffer[2] = (byte)(totalLength & 0xFF);
        buffer[3] = ChatCommandGroupHandlerPlugIn.GroupKey;
        buffer[4] = ResponseSubCode;
        jsonBytes.CopyTo(buffer, 5);
        using (await connection.OutputLock.LockAsync().ConfigureAwait(false))
        {
            await connection.Output.WriteAsync(buffer).ConfigureAwait(false);
        }
    }

    internal sealed class DropGuideRequestDto
    {
        [JsonPropertyName("group")]
        public int? Group { get; set; }

        [JsonPropertyName("number")]
        public int? Number { get; set; }

        [JsonPropertyName("q")]
        public string? Query { get; set; }
    }

    internal sealed class DropGuideResponseDto
    {
        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; }

        [JsonPropertyName("error")]
        public string? Error { get; set; }

        [JsonPropertyName("item")]
        public DropGuideItemSummaryDto? Item { get; set; }

        [JsonPropertyName("sources")]
        public List<DropGuideSourceDto> Sources { get; set; } = [];

        [JsonPropertyName("worldPools")]
        public List<DropGuideWorldPoolDto> WorldPools { get; set; } = [];

        [JsonPropertyName("foundInBoxes")]
        public List<DropGuideBoxSourceDto> FoundInBoxes { get; set; } = [];

        [JsonPropertyName("results")]
        public List<DropGuideItemSummaryDto> Results { get; set; } = [];
    }

    internal sealed class DropGuideBoxSourceDto
    {
        [JsonPropertyName("nameEn")]
        public string NameEn { get; set; } = string.Empty;

        [JsonPropertyName("nameVi")]
        public string NameVi { get; set; } = string.Empty;

        [JsonPropertyName("level")]
        public int Level { get; set; }
    }

    internal sealed class DropGuideItemSummaryDto
    {
        [JsonPropertyName("group")]
        public int Group { get; set; }

        [JsonPropertyName("number")]
        public int Number { get; set; }

        [JsonPropertyName("nameEn")]
        public string NameEn { get; set; } = string.Empty;

        [JsonPropertyName("nameVi")]
        public string NameVi { get; set; } = string.Empty;
    }

    internal sealed class DropGuideSourceDto
    {
        [JsonPropertyName("mapEn")]
        public string MapEn { get; set; } = string.Empty;

        [JsonPropertyName("mapVi")]
        public string MapVi { get; set; } = string.Empty;

        [JsonPropertyName("monsterEn")]
        public string MonsterEn { get; set; } = string.Empty;

        [JsonPropertyName("monsterVi")]
        public string MonsterVi { get; set; } = string.Empty;

        [JsonPropertyName("level")]
        public int Level { get; set; }

        [JsonPropertyName("monsterPool")]
        public bool MonsterPool { get; set; }
    }

    internal sealed class DropGuideWorldPoolDto
    {
        [JsonPropertyName("nameEn")]
        public string NameEn { get; set; } = string.Empty;

        [JsonPropertyName("nameVi")]
        public string NameVi { get; set; } = string.Empty;

        [JsonPropertyName("minLevel")]
        public int MinLevel { get; set; }

        [JsonPropertyName("maxLevel")]
        public int MaxLevel { get; set; }
    }
}
