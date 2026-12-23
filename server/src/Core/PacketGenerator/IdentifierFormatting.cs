// <copyright file="IdentifierFormatting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PacketGenerator;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

/// <summary>
/// Naming, keyword-escaping, and literal formatting helpers for clean-room packet emitters.
/// </summary>
internal static class IdentifierFormatting
{
    private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
        "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
        "void", "volatile", "while",
    };

    /// <summary>
    /// Converts a PascalCase identifier into camelCase.
    /// </summary>
    public static string ToCamelCase(string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
        {
            return identifier;
        }

        if (identifier.Length == 1)
        {
            return identifier.ToLowerInvariant();
        }

        // Handle leading acronyms such as "NPCs" -> "npcs" or "IPAddress" -> "ipAddress" if uppercase run,
        // while keeping standard single-capital prefixes like "ServerId" -> "serverId".
        if (char.IsUpper(identifier[0]) && char.IsUpper(identifier[1]))
        {
            int upperLen = 0;
            while (upperLen < identifier.Length && char.IsUpper(identifier[upperLen]))
            {
                upperLen++;
            }

            if (upperLen == identifier.Length || !char.IsLower(identifier[upperLen]))
            {
                return identifier.ToLowerInvariant();
            }

            if (upperLen > 1)
            {
                return string.Concat(
                    identifier[..(upperLen - 1)].ToLowerInvariant(),
                    identifier.AsSpan(upperLen - 1));
            }
        }

        return string.Concat(char.ToLowerInvariant(identifier[0]).ToString(), identifier.AsSpan(1));
    }

    /// <summary>
    /// Formats a C# method parameter identifier, prefixing <c>@</c> if it collides with a C# reserved keyword.
    /// </summary>
    public static string ToCSharpParamName(string pascalName)
    {
        var camel = ToCamelCase(pascalName);
        return CSharpKeywords.Contains(camel) ? "@" + camel : camel;
    }

    /// <summary>
    /// Formats a C++ method parameter identifier, suffixing <c>_</c> on <c>class</c> per ABI contract.
    /// </summary>
    public static string ToCppParamName(string pascalName)
    {
        var camel = ToCamelCase(pascalName);
        return camel == "class" ? "class_" : camel;
    }

    /// <summary>
    /// Parses a <c>0xNN</c> hex byte string into a <see cref="byte"/>.
    /// </summary>
    public static byte ParseHexByte(string hexByte)
    {
        var digits = hexByte.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? hexByte.AsSpan(2)
            : hexByte.AsSpan();
        return byte.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Formats a byte as <c>0xNN</c>.
    /// </summary>
    public static string FormatHexByte(byte value) => $"0x{value:X2}";

    /// <summary>
    /// Formats a C# default value expression for a field that declares <see cref="WireFieldSpec.DefaultValue"/>.
    /// </summary>
    public static string FormatCSharpDefaultLiteral(WireFieldSpec field, string resolvedCSharpType)
    {
        if (field.Type == "enum")
        {
            if (!string.IsNullOrEmpty(field.DefaultSymbol))
            {
                // Ensure packet-local enum symbols qualify properly when referenced from Ref structs or ConnectionExtensions.
                var symbol = field.DefaultSymbol!;
                if (!symbol.StartsWith(resolvedCSharpType + ".", StringComparison.Ordinal) && symbol.Contains('.', StringComparison.Ordinal))
                {
                    var memberPart = symbol[(symbol.LastIndexOf('.') + 1)..];
                    return $"{resolvedCSharpType}.{memberPart}";
                }

                return symbol;
            }

            var rawInt = field.DefaultValue!.Value.GetInt32();
            return $"({resolvedCSharpType}){rawInt.ToString(CultureInfo.InvariantCulture)}";
        }

        var val = field.DefaultValue!.Value;
        return field.Type switch
        {
            "bool" => val.ValueKind == JsonValueKind.True || (val.ValueKind == JsonValueKind.String && bool.Parse(val.GetString()!)) ? "true" : "false",
            "u8" => val.GetByte().ToString(CultureInfo.InvariantCulture),
            "u16" => val.GetUInt16().ToString(CultureInfo.InvariantCulture),
            "u32" => $"{val.GetUInt32().ToString(CultureInfo.InvariantCulture)}U",
            "u64" => $"{val.GetUInt64().ToString(CultureInfo.InvariantCulture)}UL",
            "f32" => $"{val.GetSingle().ToString(CultureInfo.InvariantCulture)}F",
            "f64" => val.GetDouble().ToString(CultureInfo.InvariantCulture),
            "string" => $"\"{val.GetString()}\"",
            _ => val.GetRawText(),
        };
    }

    /// <summary>
    /// Formats the web descriptor <c>defaultValue</c> string per SPEC.md section 2.3.
    /// </summary>
    public static string? FormatWebDefaultString(WireFieldSpec field)
    {
        if (field.DefaultValue is null && field.DefaultSymbol is null && field.DefaultNote is null)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(field.DefaultSymbol))
        {
            return field.DefaultSymbol;
        }

        if (!string.IsNullOrEmpty(field.DefaultNote))
        {
            const string prefix = "legacy-raw-leading-zero:";
            return field.DefaultNote.StartsWith(prefix, StringComparison.Ordinal)
                ? field.DefaultNote[prefix.Length..]
                : field.DefaultNote;
        }

        var elem = field.DefaultValue!.Value;
        return elem.ValueKind switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.String => elem.GetString(),
            _ => elem.GetRawText(),
        };
    }
}
