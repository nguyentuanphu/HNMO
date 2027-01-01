// <copyright file="HardcodedUiTextScanner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Localization;

using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// Finds English text which is written straight into a Razor file (text between tags, and the <c>title</c>,
/// <c>placeholder</c>, <c>aria-label</c> and <c>alt</c> attributes and the caption parameters of components),
/// or which a component's code gives straight to a toast or a status, error or notice field, instead of taking it
/// from the resources or a bilingual helper like <c>L("English", "Tiếng Việt")</c>.
/// </summary>
/// <remarks>
/// It is a guard, not a Razor compiler: Razor expressions (<c>@x</c>, <c>@(…)</c>, <c>@{…}</c>, <c>@if (…)</c>),
/// comments, scripts, styles and <c>@code</c> blocks are left out of the text, and C# statements inside the markup
/// are recognised by their punctuation. Technical words (ports, units, game abbreviations, product names) are in
/// <see cref="AllowedWords"/>; sample values and other deliberate single places are in <see cref="AllowedTexts"/>.
/// </remarks>
internal static partial class HardcodedUiTextScanner
{
    /// <summary>Words which are the same in English and Vietnamese: abbreviations, units, product and game terms.</summary>
    internal static readonly IReadOnlySet<string> AllowedWords = new HashSet<string>(StringComparer.Ordinal)
    {
        // Product, brand, protocols, units and formats.
        "HNMO", "PostgreSQL", "Discord", "PayOS", "UTC", "VND", "KB", "MB", "CSV", "QR", "2FA", "ID", "URL", "Ctrl+K",
        "ftp", "https", "http", "Sydney", "EN", "VI", "English",

        // Game terms which the Vietnamese texts keep as they are.
        "Zen", "VIP", "PK", "GM", "EXP", "Exp", "Reset", "reset", "Relife", "relife", "WCoinC", "WCoinP",
        "Season", "STR", "AGI", "VIT", "ENE", "CMD", "Lv", "Lv.", "Lv0", "Lv1", "Lv2", "Lv3", "Lv4", "Lv5", "Lv10", "+Lv", "+Exp", "+Zen",
        "RX", "RY", "RZ",

        // Host settings which are the names of the settings in hnmo-settings.json.
        "WebRoot", "DataPath", "VendorPath", "PostgresPath", "SavePath", "ServerPath", "ServerProgram",
    };

    /// <summary>Exact texts which are deliberately not translated: sample values, commands, language names.</summary>
    internal static readonly IReadOnlySet<string> AllowedTexts = new HashSet<string>(StringComparer.Ordinal)
    {
        // The language switches show each language in its own language.
        "Language", "Switch interface to English",

        // Names: a payment product and a game currency.
        "Stripe Checkout", "Goblin Points",

        // Sample values in placeholders.
        "Ann, Bob", "HeroName", "castle_winner", "Lorencia", "s2-phoenix", "World 2 — Phoenix", "hnmo_world_2",
        "C:\\MuServer", "Server=localhost;Database=GameDb;Trusted_Connection=True;", "BANK-20261116-001", "970xxx",
        "/images/banner.jpg", "https://", "https://discord.gg/…", "https://discord.com/api/webhooks/...", "mailto:admin@hnmo.local",
        "{\"payload\": \"...\", \"signature\": \"...\"}",

        // Chat commands, a logging package, technical fields, realm editions kept verbatim, and the folder name of a world.
        "/discord link", "/link code", "ftp://", "/guildchat create", "/guildchat bind", "Serilog.Settings.Configuration", "SendId: | Digest:",
        "World", "Classic 0.97d", "stun:stun.l.google.com:19302",

        // The command which resets the admin password, with the name of the system it is for.
        "Windows:", "\"Start HNMO.bat\" --reset-admin-password", "Linux:", "./start-hnmo.sh --reset-admin-password",
    };

    private const string VietnameseLetters = "àáảãạăằắẳẵặâầấẩẫậđèéẻẽẹêềếểễệìíỉĩịòóỏõọôồốổỗộơờớởỡợùúủũụưừứửữựỳýỷỹỵ";

    private static readonly HashSet<string> CaptionAttributes = new(StringComparer.Ordinal)
    {
        "title", "placeholder", "aria-label", "alt", "label",
        "Title", "Caption", "Text", "Label", "Placeholder", "Description", "Header", "Tooltip", "ConfirmText", "ButtonText", "Message", "Hint",
    };

    private static readonly HashSet<string> ControlKeywords = new(StringComparer.Ordinal) { "if", "foreach", "for", "while", "switch", "using", "lock" };

    /// <summary>A text found in a file.</summary>
    /// <param name="Line">The line number, from 1.</param>
    /// <param name="Kind">Where it was found: <c>text</c>, <c>attr:name</c> or <c>code</c>.</param>
    /// <param name="Text">The text.</param>
    internal sealed record Finding(int Line, string Kind, string Text)
    {
        /// <inheritdoc />
        public override string ToString() => $"{this.Line}: [{this.Kind}] {this.Text}";
    }

    /// <summary>Scans the markup of a Razor file and the C# of its <c>@code</c> blocks.</summary>
    /// <param name="razor">The content of the .razor file.</param>
    /// <returns>The hardcoded English texts.</returns>
    internal static IReadOnlyList<Finding> ScanRazor(string razor)
    {
        var findings = new List<Finding>();
        var (markup, codeBlocks) = Preprocess(razor.ReplaceLineEndings("\n"));
        ScanMarkup(markup, findings);
        ScanTernaries(markup, findings);
        ScanSameTextPairs(markup, findings);
        foreach (var (offset, code) in codeBlocks)
        {
            ScanCode(code, markup, offset, findings);
        }

        return findings.OrderBy(f => f.Line).ToList();
    }

    /// <summary>Scans a code-behind file (.razor.cs) or another C# file whose texts reach the admin panel.</summary>
    /// <param name="csharp">The C# code.</param>
    /// <returns>The hardcoded English texts given to toasts and status, error or notice fields.</returns>
    internal static IReadOnlyList<Finding> ScanCSharp(string csharp)
    {
        var code = csharp.ReplaceLineEndings("\n");
        var findings = new List<Finding>();
        ScanCode(code, code, 0, findings);
        ScanSameTextPairs(code, findings);
        return findings;
    }

    /// <summary>Tells whether a text needs a translation: it has English words which aren't allowed technical words.</summary>
    /// <param name="text">The visible text, without Razor expressions.</param>
    /// <returns><c>true</c> if it is English text for people.</returns>
    internal static bool IsEnglishText(string text)
    {
        var plain = Entity().Replace(text, " ");
        plain = Whitespace().Replace(plain, " ").Trim();
        if (plain.Length == 0 || !EnglishWord().IsMatch(plain) || AllowedTexts.Contains(plain))
        {
            return false;
        }

        if (IsVietnamese(plain))
        {
            // Vietnamese text (or a language name written in its own language).
            return false;
        }

        var words = Token().Matches(plain).Select(m => m.Value.TrimEnd('.', ':', ',')).Where(w => w.Length > 0).ToList();
        return words.Any(w => !AllowedWords.Contains(w) && EnglishWord().IsMatch(w));
    }

    private static (string Markup, List<(int Offset, string Code)> Code) Preprocess(string text)
    {
        var builder = new StringBuilder(text);
        void Blank(int start, int end)
        {
            for (var i = start; i < end && i < builder.Length; i++)
            {
                if (builder[i] != '\n')
                {
                    builder[i] = ' ';
                }
            }
        }

        foreach (Match match in RazorComment().Matches(text))
        {
            Blank(match.Index, match.Index + match.Length);
        }

        foreach (Match match in HtmlComment().Matches(text))
        {
            Blank(match.Index, match.Index + match.Length);
        }

        foreach (Match match in ScriptOrStyle().Matches(text))
        {
            Blank(match.Index, match.Index + match.Length);
        }

        foreach (Match match in Directive().Matches(text))
        {
            Blank(match.Index, match.Index + match.Length);
        }

        var code = new List<(int, string)>();
        var current = builder.ToString();
        foreach (Match match in CodeBlock().Matches(current))
        {
            var open = match.Index + match.Length - 1;
            var end = Balanced(current, open, '{', '}');
            code.Add((open, current[open..end]));
            Blank(match.Index, end);
        }

        return (builder.ToString(), code);
    }

    private static void ScanMarkup(string text, List<Finding> findings)
    {
        var buffer = new StringBuilder();
        var bufferStart = 0;
        void Flush()
        {
            var lines = buffer.ToString().Split('\n');
            var lineNumber = LineOf(text, bufferStart);
            foreach (var raw in lines)
            {
                var line = Entity().Replace(raw, " ").Trim().Trim('{', '}').Trim();
                if (line.Length > 0 && !CodeLine().IsMatch(line) && IsEnglishText(line))
                {
                    findings.Add(new Finding(lineNumber, "text", Whitespace().Replace(line, " ")));
                }

                lineNumber++;
            }

            buffer.Clear();
        }

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '<' && i + 1 < text.Length && (char.IsLetter(text[i + 1]) || text[i + 1] is '/' or '!'))
            {
                Flush();
                var end = ParseTag(text, i, (offset, name, value) =>
                {
                    if (value is not null && CaptionAttributes.Contains(name) && !AllowedTexts.Contains(value) && IsEnglishText(StripExpressions(value)))
                    {
                        findings.Add(new Finding(LineOf(text, offset), "attr:" + name, value));
                    }
                });
                i = end;
                bufferStart = i;
                continue;
            }

            if (c == '@')
            {
                var end = RazorExpressionEnd(text, i);
                foreach (var ch in text.AsSpan(i, end - i))
                {
                    buffer.Append(ch == '\n' ? '\n' : ' ');
                }

                i = end;
                continue;
            }

            buffer.Append(c);
            i++;
        }

        Flush();
    }

    private static int ParseTag(string t, int i, Action<int, string, string?> onAttribute)
    {
        var j = i + 1;
        j += TagName().Match(t, j).Length;
        while (j < t.Length)
        {
            var c = t[j];
            if (c == '>')
            {
                return j + 1;
            }

            if (char.IsWhiteSpace(c) || c == '/')
            {
                j++;
                continue;
            }

            if (c == '@' && j + 1 < t.Length && t[j + 1] is '(' or '{')
            {
                j = RazorExpressionEnd(t, j);
                continue;
            }

            var name = AttributeName().Match(t, j);
            if (!name.Success || name.Index != j)
            {
                j++;
                continue;
            }

            var start = j;
            j += name.Length;
            var k = j;
            while (k < t.Length && char.IsWhiteSpace(t[k]))
            {
                k++;
            }

            if (k < t.Length && t[k] == '=')
            {
                k++;
                while (k < t.Length && char.IsWhiteSpace(t[k]))
                {
                    k++;
                }

                if (k < t.Length && t[k] is '"' or '\'')
                {
                    var end = QuotedEnd(t, k);
                    onAttribute(start, name.Value, t[(k + 1)..Math.Max(k + 1, end - 1)]);
                    j = end;
                }
                else if (k < t.Length && t[k] == '@')
                {
                    var end = RazorExpressionEnd(t, k);
                    onAttribute(start, name.Value, t[k..end]);
                    j = end;
                }
                else
                {
                    var end = k;
                    while (end < t.Length && !char.IsWhiteSpace(t[end]) && t[end] != '>')
                    {
                        end++;
                    }

                    onAttribute(start, name.Value, t[k..end]);
                    j = end;
                }
            }
            else
            {
                onAttribute(start, name.Value, null);
            }
        }

        return t.Length;
    }

    private static int QuotedEnd(string t, int j)
    {
        var quote = t[j];
        var k = j + 1;
        while (k < t.Length && t[k] != quote)
        {
            k = t[k] == '@' ? Math.Max(RazorExpressionEnd(t, k), k + 1) : k + 1;
        }

        return Math.Min(k + 1, t.Length);
    }

    private static string StripExpressions(string value)
    {
        var builder = new StringBuilder();
        var i = 0;
        while (i < value.Length)
        {
            if (value[i] == '@')
            {
                i = RazorExpressionEnd(value, i);
                builder.Append(' ');
                continue;
            }

            builder.Append(value[i]);
            i++;
        }

        return builder.ToString();
    }

    private static int RazorExpressionEnd(string s, int i)
    {
        if (i + 1 >= s.Length)
        {
            return i + 1;
        }

        switch (s[i + 1])
        {
            case '(':
                return Balanced(s, i + 1, '(', ')');
            case '{':
                return Balanced(s, i + 1, '{', '}');
            case '@':
                return i + 2;
        }

        var identifier = Identifier().Match(s, i + 1);
        if (!identifier.Success || identifier.Index != i + 1)
        {
            return i + 1;
        }

        var j = i + 1 + identifier.Length;
        if (ControlKeywords.Contains(identifier.Value))
        {
            var k = j;
            while (k < s.Length && s[k] is ' ' or '\t')
            {
                k++;
            }

            return k < s.Length && s[k] == '(' ? Balanced(s, k, '(', ')') : j;
        }

        while (j < s.Length)
        {
            if (s[j] == '(')
            {
                j = Balanced(s, j, '(', ')');
            }
            else if (s[j] == '[')
            {
                j = Balanced(s, j, '[', ']');
            }
            else if (s[j] is '?' or '!' && j + 1 < s.Length && s[j + 1] is '.' or '[')
            {
                j++;
            }
            else if (s[j] == '.' && j + 1 < s.Length && (char.IsLetter(s[j + 1]) || s[j + 1] == '_'))
            {
                j += 1 + Identifier().Match(s, j + 1).Length;
            }
            else
            {
                break;
            }
        }

        return j;
    }

    /// <summary>Returns the index after the bracket which closes the one at <paramref name="i"/>; C# strings, chars and comments are skipped.</summary>
    private static int Balanced(string s, int i, char open, char close)
    {
        var depth = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                var end = s.IndexOf('\n', i);
                i = end < 0 ? s.Length : end;
                continue;
            }

            if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
            {
                var end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? s.Length : end + 2;
                continue;
            }

            if (c is '"' or '$' or '@' && StringLiteralEnd(s, i) is { } stringEnd)
            {
                i = stringEnd.End;
                continue;
            }

            if (c == '\'' && CharLiteral().Match(s, i) is { Success: true } character && character.Index == i)
            {
                i += character.Length;
                continue;
            }

            if (c == open)
            {
                depth++;
            }
            else if (c == close)
            {
                depth--;
                if (depth == 0)
                {
                    return i + 1;
                }
            }

            i++;
        }

        return s.Length;
    }

    /// <summary>Reads a C# string literal starting at <paramref name="i"/> (regular, verbatim, interpolated or raw).</summary>
    private static (int End, string Content, bool Interpolated)? StringLiteralEnd(string s, int i)
    {
        var k = i;
        var interpolated = false;
        var verbatim = false;
        while (k < s.Length && s[k] is '$' or '@')
        {
            interpolated |= s[k] == '$';
            verbatim |= s[k] == '@';
            k++;
        }

        if (k >= s.Length || s[k] != '"' || k - i > 3)
        {
            return null;
        }

        if (string.CompareOrdinal(s, k, "\"\"\"", 0, 3) == 0)
        {
            var close = s.IndexOf("\"\"\"", k + 3, StringComparison.Ordinal);
            var end = close < 0 ? s.Length : close + 3;
            return (end, s[(k + 3)..Math.Max(k + 3, end - 3)], interpolated);
        }

        var j = k + 1;
        var depth = 0;
        while (j < s.Length)
        {
            var c = s[j];
            if (interpolated && c == '{')
            {
                if (depth == 0 && j + 1 < s.Length && s[j + 1] == '{')
                {
                    j += 2;
                    continue;
                }

                depth++;
            }
            else if (interpolated && c == '}' && depth > 0)
            {
                depth--;
            }
            else if (depth > 0 && c is '"' or '$' or '@' && StringLiteralEnd(s, j) is { } nested)
            {
                j = nested.End;
                continue;
            }
            else if (depth == 0 && c == '"')
            {
                if (verbatim && j + 1 < s.Length && s[j + 1] == '"')
                {
                    j += 2;
                    continue;
                }

                break;
            }
            else if (c == '\\' && !verbatim)
            {
                j++;
            }
            else if (c == '\n' && !verbatim)
            {
                break;
            }

            j++;
        }

        return (Math.Min(j + 1, s.Length), s[(k + 1)..Math.Min(j, s.Length)], interpolated);
    }

    /// <summary>
    /// Checks the C# string literals which go straight to the person: the argument of a toast, and the value given to
    /// a status, error, notice or message field. Texts inside a call with a Vietnamese text (a bilingual helper) are fine.
    /// </summary>
    private static void ScanCode(string code, string lineSource, int offset, List<Finding> findings)
    {
        foreach (Match match in UiSink().Matches(code))
        {
            var start = match.Index + match.Length;
            while (start < code.Length && char.IsWhiteSpace(code[start]))
            {
                start++;
            }

            if (StringLiteralEnd(code, start) is not { } literal)
            {
                continue;
            }

            // A ternary or a concatenation goes on: "a" + b, cond ? "a" : "b" are still checked by the first literal.
            var text = literal.Interpolated ? WithoutHoles(literal.Content) : literal.Content;
            if (text.TrimStart().StartsWith('{') || text.TrimStart().StartsWith('['))
            {
                // JSON for a script or an answer, not a text.
                continue;
            }

            if (IsEnglishText(text.Replace("\\n", " ", StringComparison.Ordinal).Replace("\\\"", "\"", StringComparison.Ordinal)))
            {
                findings.Add(new Finding(LineOf(lineSource, offset + start), "code", literal.Content));
            }
        }
    }

    /// <summary>The literal text of an interpolated string, with a space for each hole (holes may hold braces).</summary>
    private static string WithoutHoles(string content)
    {
        var builder = new StringBuilder();
        var depth = 0;
        for (var i = 0; i < content.Length; i++)
        {
            var c = content[i];
            if (c == '{' && depth == 0 && i + 1 < content.Length && content[i + 1] == '{')
            {
                builder.Append('{');
                i++;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}' && depth > 0)
            {
                depth--;
                if (depth == 0)
                {
                    builder.Append(' ');
                }
            }
            else if (depth == 0)
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Checks the string literals of a conditional in the markup (<c>@(cond ? "Text" : "Other")</c>): an English text of
    /// two or more words is a finding, unless the other branch is Vietnamese (a bilingual choice).
    /// </summary>
    private static void ScanTernaries(string markup, List<Finding> findings)
    {
        foreach (Match match in TernaryLiterals().Matches(markup))
        {
            var first = WithoutHoles(match.Groups["a"].Value);
            var second = WithoutHoles(match.Groups["b"].Value);
            if (IsVietnamese(first) || IsVietnamese(second))
            {
                continue;
            }

            foreach (var group in new[] { match.Groups["a"], match.Groups["b"] })
            {
                var plain = WithoutHoles(group.Value);
                if (WordCount(plain) >= 2 && IsEnglishText(plain))
                {
                    findings.Add(new Finding(LineOf(markup, group.Index), "ternary", group.Value));
                }
            }
        }
    }

    /// <summary>A bilingual helper given the same English text twice (<c>L("Save all", "Save all")</c>) isn't translated.</summary>
    private static void ScanSameTextPairs(string text, List<Finding> findings)
    {
        foreach (Match match in SameTextPair().Matches(text))
        {
            var value = match.Groups["a"].Value;
            var plain = WithoutHoles(value);
            if (value == match.Groups["b"].Value && WordCount(plain) >= 2 && IsEnglishText(plain))
            {
                findings.Add(new Finding(LineOf(text, match.Index), "same-pair", value));
            }
        }
    }

    private static bool IsVietnamese(string text) =>
        text.Any(c => VietnameseLetters.Contains(char.ToLowerInvariant(c), StringComparison.Ordinal));

    /// <summary>
    /// Counts the words of a text separated by spaces. CSS classes, ids and other lowercase tokens with dashes or
    /// underscores (<c>bg-success</c>, <c>col-md-4</c>) don't count, so a class choice isn't read as English.
    /// </summary>
    private static int WordCount(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Count(word => EnglishWord().IsMatch(word) && !CssLikeToken().IsMatch(word));

    private static int LineOf(string text, int index)
    {
        var line = 1;
        for (var i = 0; i < index && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    [GeneratedRegex(@"@\*.*?\*@", RegexOptions.Singleline)]
    private static partial Regex RazorComment();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex HtmlComment();

    [GeneratedRegex(@"<(script|style)\b.*?</\1\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptOrStyle();

    [GeneratedRegex(@"^[ \t]*@(using|inject|page|attribute|inherits|implements|typeparam|layout|namespace|rendermode|preservewhitespace)\b.*$", RegexOptions.Multiline)]
    private static partial Regex Directive();

    [GeneratedRegex(@"@(code|functions)\s*\{")]
    private static partial Regex CodeBlock();

    [GeneratedRegex(@"(;|=>|==|!=|&&|\|\||^//|^[?:]\s|^\.?[A-Za-z_][\w.]*\(|^(else\b|case\b|default\s*:|break\b|var\b|return\b|(if|foreach|for|while|switch|using|lock)\s*\())")]
    private static partial Regex CodeLine();

    [GeneratedRegex(@"&[a-zA-Z]+;|&#\d+;")]
    private static partial Regex Entity();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex("[A-Za-z]{2,}")]
    private static partial Regex EnglishWord();

    [GeneratedRegex(@"[+]?[A-Za-z0-9][A-Za-z0-9.+#/_:-]*")]
    private static partial Regex Token();

    [GeneratedRegex(@"[/!]?[\w:.-]*")]
    private static partial Regex TagName();

    [GeneratedRegex(@"@?[\w:.\-]+")]
    private static partial Regex AttributeName();

    [GeneratedRegex(@"[A-Za-z_]\w*")]
    private static partial Regex Identifier();

    [GeneratedRegex(@"'(\\.|[^'\\\n]){1,8}'")]
    private static partial Regex CharLiteral();

    [GeneratedRegex(@"(\bShow(Success|Error|Warning|Info)\w*\s*\(|\b_?(status|error|errors|message|notice|warning|info|result)\w*\s*(=(?!=|>)|\.Add\s*\()|\b\w*(Message|Status|Error|Notice)\s*=(?!=|>))", RegexOptions.IgnoreCase)]
    private static partial Regex UiSink();

    [GeneratedRegex(@"\?\s*\$?""(?<a>[^""\\\n]*)""\s*:\s*\$?""(?<b>[^""\\\n]*)""")]
    private static partial Regex TernaryLiterals();

    [GeneratedRegex(@"^[a-z0-9]+([-_][a-z0-9]+)+$")]
    private static partial Regex CssLikeToken();

    [GeneratedRegex(@"\b(L|T|L4|Text)\s*\(\s*\$?""(?<a>[^""\\\n]*)""\s*,\s*\$?""(?<b>[^""\\\n]*)""")]
    private static partial Regex SameTextPair();
}
