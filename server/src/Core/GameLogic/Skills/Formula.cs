// <copyright file="Formula.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

/// <summary>
/// A stored formula, such as the one for the value of a master skill. It can have numbers, variables, brackets, the operators
/// + - * / ^ and comparisons, and a few functions such as <c>if(condition, then, else)</c>.
/// </summary>
/// <remarks>
/// Unconfirmed: the specs only show the two formulas for the experience. They have <c>if</c>, <c>==</c>, <c>&lt;</c>, + - * and brackets.
/// The rest are the usual signs.
/// </remarks>
internal sealed class Formula
{
    private const int MaximumDepth = 100;

    private static readonly ConcurrentDictionary<string, Formula?> Known = new(StringComparer.Ordinal);

    private static readonly Dictionary<string, (int Arguments, Func<double[], double> Calculate)> Functions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["if"] = (3, x => x[0] != 0 ? x[1] : x[2]),
        ["min"] = (2, x => Math.Min(x[0], x[1])),
        ["max"] = (2, x => Math.Max(x[0], x[1])),
        ["floor"] = (1, x => Math.Floor(x[0])),
        ["ceil"] = (1, x => Math.Ceiling(x[0])),
        ["abs"] = (1, x => Math.Abs(x[0])),
        ["sqrt"] = (1, x => Math.Sqrt(x[0])),
    };

    private static readonly (string Sign, Func<double, double, double> Calculate)[][] Operators =
    [
        [
            ("==", (x, y) => x == y ? 1 : 0),
            ("!=", (x, y) => x != y ? 1 : 0),
            ("<=", (x, y) => x <= y ? 1 : 0),
            (">=", (x, y) => x >= y ? 1 : 0),
            ("<", (x, y) => x < y ? 1 : 0),
            (">", (x, y) => x > y ? 1 : 0),
        ],
        [("+", (x, y) => x + y), ("-", (x, y) => x - y)],
        [("*", (x, y) => x * y), ("/", (x, y) => x / y)],
    ];

    private readonly string _text;
    private int _position;
    private int _depth;
    private Func<IReadOnlyDictionary<string, double>, double> _root = _ => 0;

    private Formula(string text) => this._text = text;

    /// <summary>Calculates a formula.</summary>
    /// <param name="text">The formula.</param>
    /// <param name="variables">The variables.</param>
    /// <returns>The result; <c>null</c> if the formula can't be read, has another variable or gives no number.</returns>
    public static double? Calculate(string text, IReadOnlyDictionary<string, double> variables)
    {
        if (Known.GetOrAdd(text, Parse) is not { } formula)
        {
            return null;
        }

        try
        {
            var result = formula._root(variables);
            return double.IsFinite(result) ? result : null;
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    private static Formula? Parse(string text)
    {
        var result = new Formula(text);
        try
        {
            result._root = result.ReadOperators(0);
            return result.SkipSpaces() == text.Length ? result : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    [DoesNotReturn]
    private static void Fail() => throw new FormatException();

    private Func<IReadOnlyDictionary<string, double>, double> ReadOperators(int level)
    {
        if (level == Operators.Length)
        {
            return this.ReadSigned();
        }

        var result = this.ReadOperators(level + 1);
        while (Array.Find(Operators[level], x => this.TrySkip(x.Sign)) is { Sign: not null } found)
        {
            var (left, right) = (result, this.ReadOperators(level + 1));
            result = x => found.Calculate(left(x), right(x));
        }

        return result;
    }

    private Func<IReadOnlyDictionary<string, double>, double> ReadSigned()
    {
        if (++this._depth > MaximumDepth)
        {
            Fail();
        }

        Func<IReadOnlyDictionary<string, double>, double> result;
        if (this.TrySkip("-"))
        {
            var value = this.ReadSigned();
            result = x => -value(x);
        }
        else
        {
            result = this.ReadValue();
            if (this.TrySkip("^"))
            {
                var (value, power) = (result, this.ReadSigned());
                result = x => Math.Pow(value(x), power(x));
            }
        }

        this._depth--;
        return result;
    }

    private Func<IReadOnlyDictionary<string, double>, double> ReadValue()
    {
        if (this.TrySkip("("))
        {
            var result = this.ReadOperators(0);
            this.Skip(")");
            return result;
        }

        var start = this.SkipSpaces();
        while (this._position < this._text.Length && (char.IsAsciiLetterOrDigit(this._text[this._position]) || this._text[this._position] is '.' or '_'))
        {
            this._position++;
        }

        var word = this._text[start..this._position];
        if (double.TryParse(word, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
        {
            return _ => number;
        }

        if (word.Length == 0 || !char.IsAsciiLetter(word[0]))
        {
            Fail();
        }

        return this.TrySkip("(") ? this.ReadFunction(word) : x => x[word];
    }

    private Func<IReadOnlyDictionary<string, double>, double> ReadFunction(string name)
    {
        if (!Functions.TryGetValue(name, out var function))
        {
            Fail();
        }

        var arguments = new List<Func<IReadOnlyDictionary<string, double>, double>>();
        do
        {
            arguments.Add(this.ReadOperators(0));
        }
        while (this.TrySkip(",") || this.TrySkip(";"));

        this.Skip(")");
        if (arguments.Count != function.Arguments)
        {
            Fail();
        }

        return x => function.Calculate([.. arguments.Select(argument => argument(x))]);
    }

    private void Skip(string sign)
    {
        if (!this.TrySkip(sign))
        {
            Fail();
        }
    }

    private bool TrySkip(string sign)
    {
        if (string.CompareOrdinal(this._text, this.SkipSpaces(), sign, 0, sign.Length) != 0)
        {
            return false;
        }

        this._position += sign.Length;
        return true;
    }

    private int SkipSpaces()
    {
        while (this._position < this._text.Length && char.IsWhiteSpace(this._text[this._position]))
        {
            this._position++;
        }

        return this._position;
    }
}
