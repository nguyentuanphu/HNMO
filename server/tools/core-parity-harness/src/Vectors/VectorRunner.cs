// <copyright file="VectorRunner.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.CoreParityHarness.Vectors;

using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>
/// Loads JSON test vectors and compares registered <c>old</c> vs <c>new</c> handlers per realm.
/// </summary>
public sealed class VectorRunner
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, VectorHandlerPair> _handlers = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Registers a named <c>old</c> vs <c>new</c> vector handler pair.</summary>
    public VectorRunner Register(string handlerName, Func<RealmId, JsonElement, JsonElement> oldHandler, Func<RealmId, JsonElement, JsonElement> newHandler)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(handlerName);
        ArgumentNullException.ThrowIfNull(oldHandler);
        ArgumentNullException.ThrowIfNull(newHandler);
        this._handlers[handlerName] = new VectorHandlerPair(oldHandler, newHandler);
        return this;
    }

    /// <summary>Loads a vector suite from a JSON string (supports either a suite object or a bare vector array).</summary>
    public static VectorSuite LoadFromJson(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });

        if (document.RootElement.ValueKind == JsonValueKind.Array)
        {
            var vectors = JsonSerializer.Deserialize<List<TestVector>>(json, SerializerOptions)
                ?? throw new FormatException("Vector JSON array deserialized to null.");
            return new VectorSuite { Vectors = vectors };
        }

        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            return JsonSerializer.Deserialize<VectorSuite>(json, SerializerOptions)
                ?? throw new FormatException("Vector suite JSON deserialized to null.");
        }

        throw new FormatException("Vector JSON root must be an object ({ handler, vectors }) or an array of vectors.");
    }

    /// <summary>Loads all vector suites from a single JSON file or recursively from a directory of <c>*.json</c> files.</summary>
    public static IReadOnlyList<VectorSuite> LoadFromPath(string path)
    {
        if (File.Exists(path))
        {
            return [LoadFromJson(File.ReadAllText(path))];
        }

        if (Directory.Exists(path))
        {
            var files = Directory.GetFiles(path, "*.json", SearchOption.AllDirectories)
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
            return files.Select(f => LoadFromJson(File.ReadAllText(f))).ToArray();
        }

        throw new FileNotFoundException($"Vector file or directory not found: '{path}'.", path);
    }

    /// <summary>Executes loaded suites across the selected realms.</summary>
    public VectorRunReport Run(IEnumerable<VectorSuite> suites, IReadOnlyList<RealmId> realms, string? defaultHandler = null)
    {
        var mismatches = new List<VectorMismatch>();
        var executed = 0;
        var passed = 0;

        foreach (var suite in suites)
        {
            foreach (var vector in suite.Vectors)
            {
                var handlerKey = vector.Handler ?? suite.Handler ?? defaultHandler;
                foreach (var realm in realms)
                {
                    if (!RealmCatalog.SelectorMatches(vector.Realm, realm))
                    {
                        continue;
                    }

                    executed++;
                    var vectorMismatches = this.ExecuteSingle(vector, handlerKey, realm);
                    if (vectorMismatches.Count == 0)
                    {
                        passed++;
                    }
                    else
                    {
                        mismatches.AddRange(vectorMismatches);
                    }
                }
            }
        }

        return new VectorRunReport(executed, passed, mismatches);
    }

    /// <summary>Serializes a <see cref="JsonElement"/> into deterministic compact canonical JSON (sorted object keys).</summary>
    public static string ToCanonicalJson(JsonElement element)
    {
        var sb = new StringBuilder();
        WriteCanonical(element, sb);
        return sb.ToString();
    }

    /// <summary>Compares two JSON values structurally and returns the first differing JSON path, if any.</summary>
    public static bool JsonEquals(JsonElement expected, JsonElement actual, out string? differingPath)
    {
        return CompareElements(expected, actual, "$", out differingPath);
    }

    private List<VectorMismatch> ExecuteSingle(TestVector vector, string? handlerKey, RealmId realm)
    {
        var inputJson = ToCanonicalJson(vector.Input);
        var expectedJson = ToCanonicalJson(vector.Expected);

        if (string.IsNullOrWhiteSpace(handlerKey) || !this._handlers.TryGetValue(handlerKey, out var pair))
        {
            return
            [
                new VectorMismatch(
                    vector.Id,
                    realm,
                    VectorMismatchKind.MissingHandler,
                    inputJson,
                    expectedJson,
                    $"<missing handler '{handlerKey ?? "<none>"}'>"),
            ];
        }

        JsonElement oldActual;
        try
        {
            oldActual = pair.OldHandler(realm, vector.Input).Clone();
        }
        catch (Exception ex)
        {
            return
            [
                new VectorMismatch(
                    vector.Id,
                    realm,
                    VectorMismatchKind.HandlerError,
                    inputJson,
                    expectedJson,
                    $"<old threw {ex.GetType().Name}: {SanitizeSingleLine(ex.Message)}>"),
            ];
        }

        JsonElement newActual;
        try
        {
            newActual = pair.NewHandler(realm, vector.Input).Clone();
        }
        catch (Exception ex)
        {
            return
            [
                new VectorMismatch(
                    vector.Id,
                    realm,
                    VectorMismatchKind.HandlerError,
                    inputJson,
                    expectedJson,
                    $"<new threw {ex.GetType().Name}: {SanitizeSingleLine(ex.Message)}>"),
            ];
        }

        var mismatches = new List<VectorMismatch>();

        if (!JsonEquals(vector.Expected, oldActual, out var oldDiffPath))
        {
            mismatches.Add(new VectorMismatch(
                vector.Id,
                realm,
                VectorMismatchKind.OldVsExpected,
                inputJson,
                expectedJson,
                ToCanonicalJson(oldActual),
                oldDiffPath));
        }

        if (!JsonEquals(vector.Expected, newActual, out var newDiffPath))
        {
            mismatches.Add(new VectorMismatch(
                vector.Id,
                realm,
                VectorMismatchKind.NewVsExpected,
                inputJson,
                expectedJson,
                ToCanonicalJson(newActual),
                newDiffPath));
        }
        else if (!JsonEquals(oldActual, newActual, out var parityDiffPath))
        {
            mismatches.Add(new VectorMismatch(
                vector.Id,
                realm,
                VectorMismatchKind.NewVsOld,
                inputJson,
                ToCanonicalJson(oldActual),
                ToCanonicalJson(newActual),
                parityDiffPath));
        }

        return mismatches;
    }

    private static string SanitizeSingleLine(string message)
        => message.Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static bool CompareElements(JsonElement expected, JsonElement actual, string path, out string? differingPath)
    {
        if (expected.ValueKind != actual.ValueKind)
        {
            differingPath = path;
            return false;
        }

        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var expProps = expected.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                var actProps = actual.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
                var allKeys = expProps.Keys.Union(actProps.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal);
                foreach (var key in allKeys)
                {
                    var childPath = $"{path}.{key}";
                    if (!expProps.TryGetValue(key, out var expVal) || !actProps.TryGetValue(key, out var actVal))
                    {
                        differingPath = childPath;
                        return false;
                    }

                    if (!CompareElements(expVal, actVal, childPath, out differingPath))
                    {
                        return false;
                    }
                }

                differingPath = null;
                return true;
            }

            case JsonValueKind.Array:
            {
                var expLen = expected.GetArrayLength();
                var actLen = actual.GetArrayLength();
                if (expLen != actLen)
                {
                    differingPath = $"{path}.length";
                    return false;
                }

                for (var i = 0; i < expLen; i++)
                {
                    if (!CompareElements(expected[i], actual[i], $"{path}[{i}]", out differingPath))
                    {
                        return false;
                    }
                }

                differingPath = null;
                return true;
            }

            case JsonValueKind.Number:
                if (expected.TryGetDecimal(out var expDec) && actual.TryGetDecimal(out var actDec))
                {
                    if (expDec == actDec)
                    {
                        differingPath = null;
                        return true;
                    }

                    differingPath = path;
                    return false;
                }

                if (expected.GetDouble().Equals(actual.GetDouble()))
                {
                    differingPath = null;
                    return true;
                }

                differingPath = path;
                return false;

            case JsonValueKind.String:
                if (string.Equals(expected.GetString(), actual.GetString(), StringComparison.Ordinal))
                {
                    differingPath = null;
                    return true;
                }

                differingPath = path;
                return false;

            case JsonValueKind.True:
            case JsonValueKind.False:
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                differingPath = null;
                return true;

            default:
                if (string.Equals(expected.GetRawText(), actual.GetRawText(), StringComparison.Ordinal))
                {
                    differingPath = null;
                    return true;
                }

                differingPath = path;
                return false;
        }
    }

    private static void WriteCanonical(JsonElement element, StringBuilder sb)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                sb.Append('{');
                var firstProp = true;
                foreach (var prop in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    if (!firstProp)
                    {
                        sb.Append(',');
                    }

                    firstProp = false;
                    sb.Append(JsonSerializer.Serialize(prop.Name));
                    sb.Append(':');
                    WriteCanonical(prop.Value, sb);
                }

                sb.Append('}');
                break;

            case JsonValueKind.Array:
                sb.Append('[');
                var firstItem = true;
                foreach (var item in element.EnumerateArray())
                {
                    if (!firstItem)
                    {
                        sb.Append(',');
                    }

                    firstItem = false;
                    WriteCanonical(item, sb);
                }

                sb.Append(']');
                break;

            case JsonValueKind.String:
                sb.Append(JsonSerializer.Serialize(element.GetString()));
                break;

            case JsonValueKind.Number:
                sb.Append(element.TryGetDecimal(out var dec)
                    ? dec.ToString(CultureInfo.InvariantCulture)
                    : element.GetRawText());
                break;

            case JsonValueKind.True:
                sb.Append("true");
                break;

            case JsonValueKind.False:
                sb.Append("false");
                break;

            case JsonValueKind.Null:
                sb.Append("null");
                break;

            default:
                sb.Append(element.GetRawText());
                break;
        }
    }
}
