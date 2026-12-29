// <copyright file="AdminToolValidation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

/// <summary>Validates MCP tool inputs at the protocol boundary, throwing <see cref="ArgumentException"/> for invalid values.</summary>
internal static class AdminToolValidation
{
    /// <summary>Maximum length for short identifier/name string arguments.</summary>
    public const int MaxIdentifierLength = 256;

    /// <summary>Maximum length for free-text message/reason string arguments.</summary>
    public const int MaxTextLength = 1024;

    /// <summary>Maximum length for JSON patch/payload string arguments.</summary>
    public const int MaxJsonLength = 65_536;

    /// <summary>Maximum count for identifier list arguments.</summary>
    public const int MaxListCount = 500;

    /// <summary>Requires a non-whitespace string within <paramref name="maxLength"/>.</summary>
    /// <param name="value">The value.</param>
    /// <param name="paramName">The parameter name.</param>
    /// <param name="maxLength">The maximum allowed length.</param>
    public static void RequireText(string? value, string paramName, int maxLength = MaxIdentifierLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"'{paramName}' is required.", paramName);
        }

        if (value.Length > maxLength)
        {
            throw new ArgumentException($"'{paramName}' exceeds maximum length of {maxLength}.", paramName);
        }
    }

    /// <summary>Validates an optional string does not exceed <paramref name="maxLength"/>.</summary>
    /// <param name="value">The value.</param>
    /// <param name="paramName">The parameter name.</param>
    /// <param name="maxLength">The maximum allowed length.</param>
    public static void OptionalText(string? value, string paramName, int maxLength = MaxTextLength)
    {
        if (value is not null && value.Length > maxLength)
        {
            throw new ArgumentException($"'{paramName}' exceeds maximum length of {maxLength}.", paramName);
        }
    }

    /// <summary>Requires a non-empty identifier.</summary>
    /// <param name="value">The identifier.</param>
    /// <param name="paramName">The parameter name.</param>
    public static void RequireGuid(Guid value, string paramName)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException($"'{paramName}' must not be empty.", paramName);
        }
    }

    /// <summary>Validates an optional list of identifiers for length and non-empty entries.</summary>
    /// <param name="values">The list.</param>
    /// <param name="paramName">The parameter name.</param>
    /// <param name="maxCount">The maximum allowed count.</param>
    public static void OptionalGuidList(IReadOnlyList<Guid>? values, string paramName, int maxCount = MaxListCount)
    {
        if (values is null)
        {
            return;
        }

        if (values.Count > maxCount)
        {
            throw new ArgumentException($"'{paramName}' exceeds maximum count of {maxCount}.", paramName);
        }

        foreach (var id in values)
        {
            if (id == Guid.Empty)
            {
                throw new ArgumentException($"'{paramName}' must not contain empty identifiers.", paramName);
            }
        }
    }

    /// <summary>Validates pagination offset and limit.</summary>
    /// <param name="offset">The offset.</param>
    /// <param name="limit">The page size.</param>
    public static void RequirePage(int offset, int limit)
    {
        if (offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "offset must be non-negative.");
        }

        if (limit is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), "limit must be between 1 and 100.");
        }
    }

    /// <summary>Requires a non-negative integer value.</summary>
    /// <param name="value">The value.</param>
    /// <param name="paramName">The parameter name.</param>
    public static void RequireNonNegative(int value, string paramName)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(paramName, $"'{paramName}' must be non-negative.");
        }
    }

    /// <summary>Requires a strictly positive integer value.</summary>
    /// <param name="value">The value.</param>
    /// <param name="paramName">The parameter name.</param>
    public static void RequirePositive(int value, string paramName)
    {
        if (value <= 0)
        {
            throw new ArgumentOutOfRangeException(paramName, $"'{paramName}' must be positive.");
        }
    }

    /// <summary>Requires an optional integer to be positive when provided.</summary>
    /// <param name="value">The optional value.</param>
    /// <param name="paramName">The parameter name.</param>
    public static void OptionalPositive(int? value, string paramName)
    {
        if (value is <= 0)
        {
            throw new ArgumentOutOfRangeException(paramName, $"'{paramName}' must be positive.");
        }
    }

    /// <summary>Requires an optional integer to be non-negative when provided.</summary>
    /// <param name="value">The optional value.</param>
    /// <param name="paramName">The parameter name.</param>
    public static void OptionalNonNegative(int? value, string paramName)
    {
        if (value is < 0)
        {
            throw new ArgumentOutOfRangeException(paramName, $"'{paramName}' must be non-negative.");
        }
    }

    /// <summary>Requires a finite non-negative single-precision value.</summary>
    /// <param name="value">The value.</param>
    /// <param name="paramName">The parameter name.</param>
    public static void RequireFiniteNonNegative(float value, string paramName)
    {
        if (!float.IsFinite(value) || value < 0)
        {
            throw new ArgumentOutOfRangeException(paramName, $"'{paramName}' must be a finite non-negative number.");
        }
    }

    /// <summary>Requires a finite probability in <c>[0, 1]</c>.</summary>
    /// <param name="value">The value.</param>
    /// <param name="paramName">The parameter name.</param>
    public static void RequireProbability(double value, string paramName)
    {
        if (!double.IsFinite(value) || value is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(paramName, $"'{paramName}' must be between 0 and 1.");
        }
    }

    /// <summary>Requires a non-null reference argument.</summary>
    /// <typeparam name="T">The argument type.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="paramName">The parameter name.</param>
    public static void RequireNotNull<T>(T? value, string paramName)
        where T : class
    {
        if (value is null)
        {
            throw new ArgumentException($"'{paramName}' is required.", paramName);
        }
    }

    /// <summary>Requires an enum value to be a defined member.</summary>
    /// <typeparam name="TEnum">The enum type.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="paramName">The parameter name.</param>
    public static void RequireDefinedEnum<TEnum>(TEnum value, string paramName)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentException($"'{paramName}' is not a valid value.", paramName);
        }
    }
}
