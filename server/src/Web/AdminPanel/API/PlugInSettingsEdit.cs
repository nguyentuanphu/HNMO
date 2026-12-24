// <copyright file="PlugInSettingsEdit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;

/// <summary>What became of saving.</summary>
internal enum PlugInSettingsSaveResult
{
    /// <summary>Nothing was written, because a value which was changed here was changed elsewhere as well.</summary>
    Refused,

    /// <summary>The page shows what is stored now.</summary>
    Saved,

    /// <summary>Saved, but other values were changed elsewhere, so the page has to read them again.</summary>
    SavedWithOtherChanges,
}

/// <summary>
/// The settings of a plug-in while they are edited on a page. It remembers them as they were read, so that saving writes only what
/// was changed on the page into what is stored at that moment.
/// </summary>
internal sealed class PlugInSettingsEdit
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly Type _plugIn;
    private readonly Func<PlugInConfiguration, object?> _parse;
    private readonly ReferenceHandler? _references;
    private JsonObject _read;
    private bool _wasStored;
    private bool _wasOn;

    /// <summary>Initializes a new instance of the <see cref="PlugInSettingsEdit"/> class.</summary>
    /// <param name="plugIn">The plug-in.</param>
    /// <param name="settings">The settings as they were read, or the defaults. Later changes of the object don't matter.</param>
    /// <param name="parse">Reads the settings of a row; <see langword="null"/>, when it has none.</param>
    /// <param name="wasStored">Whether settings were stored.</param>
    /// <param name="isOn">Whether the page shows the plug-in as switched on.</param>
    /// <param name="references">Resolves the references to game data, for settings which hold them.</param>
    public PlugInSettingsEdit(Type plugIn, object settings, Func<PlugInConfiguration, object?> parse, bool wasStored, bool isOn, ReferenceHandler? references = null)
    {
        this._plugIn = plugIn;
        this._parse = parse;
        this._references = references;
        this._read = this.Serialize(settings);
        this._wasStored = wasStored;
        this._wasOn = isOn;
    }

    /// <summary>Starts to edit settings which were read with <see cref="PlugInSettings.ReadStoredAsync{T}"/>.</summary>
    /// <typeparam name="T">The type of the settings.</typeparam>
    /// <param name="plugIn">The plug-in.</param>
    /// <param name="saved">The settings as they were read; <see langword="null"/>, when none were stored.</param>
    /// <param name="isOn">Whether the page shows the plug-in as switched on.</param>
    /// <param name="shown">The settings as the page shows them, when it changes them while loading.</param>
    /// <returns>The edit.</returns>
    public static PlugInSettingsEdit Of<T>(Type plugIn, T? saved, bool isOn, T? shown = null)
        where T : class, new() =>
        new(plugIn, shown ?? saved ?? new T(), row => PlugInSettings.Parse<T>(row.CustomConfiguration), saved is not null, isOn);

    /// <summary>Tells whether something differs from what was read.</summary>
    /// <param name="settings">The settings on the page.</param>
    /// <param name="isOn">Whether the plug-in is switched on on the page.</param>
    /// <returns><see langword="true"/>, if so.</returns>
    public bool IsChanged(object settings, bool isOn) => isOn != this._wasOn || !JsonNode.DeepEquals(this.Serialize(settings), this._read);

    /// <summary>Saves the values which were changed on the page.</summary>
    /// <param name="persistence">Reads what is stored right now.</param>
    /// <param name="operations">The operations which check the rights and write the activity log.</param>
    /// <param name="settings">The settings on the page.</param>
    /// <param name="isOn">Whether the plug-in is switched on on the page.</param>
    /// <returns><see langword="true"/>, when other values were changed elsewhere, so the page has to read the settings again.</returns>
    /// <exception cref="AdminOperationException">A value which was changed here was changed elsewhere as well; nothing is written.</exception>
    public async Task<bool> SaveAsync(IPersistenceContextProvider persistence, PluginWriteOperations operations, object settings, bool isOn) =>
        await this.TrySaveAsync(persistence, operations, settings, isOn).ConfigureAwait(false) switch
        {
            PlugInSettingsSaveResult.Refused => throw new AdminOperationException(EventText.L(
                "Not saved. The same settings were changed somewhere else after you opened this page. Your input is still here; note it down, then open the page again to see the new values.",
                "Chưa lưu. Cùng cài đặt này đã được đổi ở nơi khác sau khi bạn mở trang. Nội dung bạn nhập vẫn còn ở đây; hãy ghi lại rồi mở lại trang để xem giá trị mới.")),
            var result => result == PlugInSettingsSaveResult.SavedWithOtherChanges,
        };

    /// <summary>Saves the values which were changed on the page.</summary>
    /// <param name="persistence">Reads what is stored right now.</param>
    /// <param name="operations">The operations which check the rights and write the activity log.</param>
    /// <param name="settings">The settings on the page.</param>
    /// <param name="isOn">Whether the plug-in is switched on on the page.</param>
    /// <returns>The result.</returns>
    public async Task<PlugInSettingsSaveResult> TrySaveAsync(IPersistenceContextProvider persistence, PluginWriteOperations operations, object settings, bool isOn)
    {
        var row = await PlugInSettings.ReadRowAsync(persistence, this._plugIn, default).ConfigureAwait(false);
        var stored = row is not null && this._parse(row) is { } values ? this.Serialize(values) : null;
        var now = this.Serialize(settings);
        var isChanged = !JsonNode.DeepEquals(now, this._read);
        if (isChanged && (stored is null ? this._wasStored : IsConflict(this._read, now, stored)))
        {
            return PlugInSettingsSaveResult.Refused;
        }

        var id = this._plugIn.GUID;
        var result = stored is null || JsonNode.DeepEquals(stored, this._read) ? PlugInSettingsSaveResult.Saved : PlugInSettingsSaveResult.SavedWithOtherChanges;
        if (isChanged || stored is null)
        {
            var json = this.TextToStore(row, stored, now);
            var preview = await operations.ReplaceFromPanelAsync(id, settings, json, false, null, default).ConfigureAwait(false);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await operations.ReplaceFromPanelAsync(id, settings, json, true, token, default).ConfigureAwait(false);
            }

            this._read = now;
            this._wasStored = true;
        }

        // A switch which wasn't touched here stays as somebody else set it.
        if (isOn != this._wasOn && row?.IsActive != isOn)
        {
            var preview = await operations.SetActiveAsync(id, isOn, false, null, default).ConfigureAwait(false);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await operations.SetActiveAsync(id, isOn, true, token, default).ConfigureAwait(false);
            }
        }

        this._wasOn = isOn;
        return result;
    }

    /// <summary>Tells whether a value was changed here and, to something else, in the store.</summary>
    /// <param name="read">The value as it was read.</param>
    /// <param name="now">The value on the page.</param>
    /// <param name="stored">The value which is stored now.</param>
    /// <returns><see langword="true"/>, if so.</returns>
    internal static bool IsConflict(JsonNode? read, JsonNode? now, JsonNode? stored)
    {
        if (PlugInSettings.IsSame(read, now) || PlugInSettings.IsSame(read, stored) || PlugInSettings.IsSame(now, stored))
        {
            return false;
        }

        return (read, now, stored) switch
        {
            (JsonObject before, JsonObject after, JsonObject other) =>
                before.Concat(after).Select(value => value.Key).Distinct().Any(key => IsConflict(before[key], after[key], other[key])),
            (JsonArray before, JsonArray after, JsonArray other) when before.Count == after.Count && before.Count == other.Count && after.All(item => item is JsonObject) =>
                Enumerable.Range(0, after.Count).Any(i => IsEntryConflict(before[i], after[i], other[i])),
            _ => true,
        };
    }

    // Only entries with the same id are surely the same thing; at the same place of a list there can be another one.
    private static bool IsEntryConflict(JsonNode? read, JsonNode? now, JsonNode? stored) =>
        IsConflict(read, now, stored)
        || (!JsonNode.DeepEquals(read, now) && !JsonNode.DeepEquals(read, stored) && !JsonNode.DeepEquals(now, stored)
            && !(read?["Id"] is { } id && JsonNode.DeepEquals(id, now?["Id"]) && JsonNode.DeepEquals(id, stored?["Id"])));

    private JsonObject Serialize(object settings)
    {
        var holder = new PlugInConfiguration();
        holder.SetConfiguration(settings, this._references);
        return (JsonObject)JsonNode.Parse(holder.CustomConfiguration!)!;
    }

    private string TextToStore(PlugInConfiguration? row, JsonObject? stored, JsonObject now)
    {
        if (stored is null)
        {
            return now.ToJsonString(Indented);
        }

        // The stored text can hold more than the settings read here, such as references to game data (the monsters of Kanturu's phases).
        var target = this._references is null && JsonNode.Parse(row!.CustomConfiguration!) is JsonObject text ? text : stored;
        PlugInSettings.WriteChanges(target, this._read, now);
        return target.ToJsonString(Indented);
    }
}
