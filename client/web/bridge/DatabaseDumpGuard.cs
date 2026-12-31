// <copyright file="DatabaseDumpGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HNMO.Web;

/// <summary>
/// Checks the database part of a backup before it is restored: it may only hold the kinds of statements which a dump of an
/// HNMO database consists of. Everything else is refused, whatever it is, so nothing has to be known about it.
/// One instance checks one database section.
/// </summary>
internal sealed class DatabaseDumpGuard
{
    /// <summary>The text when a backup is refused.</summary>
    internal const string RefusedMessage =
        "This backup holds a database command which HNMO never writes, so nothing was restored and nothing was changed. Only restore backups of your own server. / Bản sao lưu này có lệnh cơ sở dữ liệu mà HNMO không bao giờ ghi, nên chưa khôi phục và chưa thay đổi gì. Chỉ khôi phục bản sao lưu của chính máy chủ của bạn.";

    private const int MaximumStatementBytes = 4 * 1024 * 1024;

    private const string Name = "(?:\"|[a-z_][a-z0-9_$]*)(?: \\. (?:\"|[a-z_][a-z0-9_$]*))?";

    private const string Role = "(?:\"|[a-z_][a-z0-9_$]*)";

    /// <summary>Statements which are complete with their pattern: quoted names are <c>"</c>, texts <c>'</c>, numbers <c>0</c>.</summary>
    private static readonly Regex WholeStatement = new(
        "^(?:"
        + "set (?:statement_timeout|lock_timeout|idle_in_transaction_session_timeout|transaction_timeout|check_function_bodies|xmloption|client_min_messages|row_security|default_tablespace|default_table_access_method) = (?:'|0|[a-z]+)"
        + "|select pg_catalog \\. setval \\( ' , 0 , (?:true|false) \\)"
        + "|create schema " + Role
        + "|alter (?:schema|table|table only|sequence) " + Name + " owner to " + Role
        + "|alter function " + Name + " \\( \\) owner to " + Role
        + "|alter sequence " + Name + " owned by " + Role + " \\. " + Role + "(?: \\. " + Role + ")?"
        + "|comment on (?:schema|table|column|index|sequence) " + Name + "(?: \\. " + Role + ")? is (?:'|null)"
        + "|(?:grant|revoke) (?:grant option for )?[a-z]+(?: , [a-z]+)* on (?:schema|table|sequence|database) " + Name + " (?:to|from) " + Role + "(?: with grant option)?"
        + "|alter default privileges for role " + Role + "(?: in schema " + Role + ")? (?:grant|revoke) [a-z]+(?: , [a-z]+)* on (?:tables|sequences) (?:to|from) " + Role
        + ")$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Statements which go on with columns or values; <see cref="CallsOnlyKnownFunctions"/> checks what follows.</summary>
    private static readonly Regex WithExpressions = new(
        "^(?:"
        + "create (?:unlogged )?table " + Name + " \\("
        + "|create (?:unlogged )?sequence " + Name + " "
        + "|create (?:unique )?index " + Role + " on (?:only )?" + Name + " using (?:btree|gin|gist|hash) \\("
        + "|alter table (?:only )?" + Name + " add constraint " + Role + " (?:primary key|unique|foreign key|check) "
        + "|alter table (?:only )?" + Name + " alter column " + Role + " (?:set default|add generated) "
        + "|insert into " + Name + " (?:\\(|values \\()"
        + ")",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Copy = new(
        "^copy " + Name + " \\( " + Role + "(?: , " + Role + ")* \\) from stdin$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>The words which may stand before a bracket: parts of the language, types, and functions of the HNMO indexes.</summary>
    private static readonly HashSet<string> BeforeBracket = new(StringComparer.Ordinal)
    {
        "varying", "character", "char", "varchar", "numeric", "decimal", "timestamp", "time", "interval", "bit",
        "key", "unique", "check", "default", "identity", "include", "where", "and", "or", "not", "in", "any", "all", "null",
        "btree", "gin", "gist", "hash", "values", "is", "then", "when", "else", "case", "between",
        "lower", "upper", "string_to_array", "nextval", "coalesce", "length", "char_length", "btrim", "now", "gen_random_uuid",
    };

    private static readonly HashSet<string> NeverInExpressions = new(StringComparer.Ordinal)
    {
        "select", "copy", "execute", "program", "call", "do", "function", "procedure", "language", "trigger", "rule", "extension", "server",
    };

    /// <summary>The few statements with a text of their own: the guards of the admin panel's audit log, and two fixed settings.</summary>
    private static readonly HashSet<string> Exact = new(
        new[]
        {
            "SET client_encoding = 'UTF8'",
            "SET standard_conforming_strings = on",
            "SELECT pg_catalog.set_config('search_path', '', false)",
            """
            CREATE FUNCTION admin."AdminAuditEntryAppendOnly"() RETURNS trigger
                LANGUAGE plpgsql
                AS $$
            BEGIN
                IF OLD."EntryHash" <> '' OR OLD."ChainSequence" <> 0 THEN
                    RAISE EXCEPTION 'admin audit entries are append-only: a sealed entry cannot change or be deleted' USING ERRCODE = 'insufficient_privilege';
                END IF;
                IF TG_OP = 'DELETE' THEN
                    RETURN OLD;
                END IF;
                RETURN NEW;
            END;
            $$
            """,
            """
            CREATE FUNCTION admin."AdminAuditEntryNoTruncate"() RETURNS trigger
                LANGUAGE plpgsql
                AS $$
            BEGIN
                RAISE EXCEPTION 'admin audit entries are append-only: the audit table cannot be truncated' USING ERRCODE = 'insufficient_privilege';
            END;
            $$
            """,
            """CREATE TRIGGER "AdminAuditEntryAppendOnly" BEFORE DELETE OR UPDATE ON admin."AdminAuditEntry" FOR EACH ROW EXECUTE FUNCTION admin."AdminAuditEntryAppendOnly"()""",
            """CREATE TRIGGER "AdminAuditEntryNoTruncate" BEFORE TRUNCATE ON admin."AdminAuditEntry" FOR EACH STATEMENT EXECUTE FUNCTION admin."AdminAuditEntryNoTruncate"()""",
        }.Select(WithSingleSpaces),
        StringComparer.Ordinal);

    private readonly List<string> _tokens = [];
    private readonly StringBuilder _text = new();
    private readonly MemoryStream _line = new();
    private State _state;
    private long _lineNumber = 1;
    private bool _isFirstLine = true;

    private enum State
    {
        Statement,
        InText,
        InName,
        InBody,
        CopyRows,
    }

    /// <summary>Checks the next bytes of the section.</summary>
    /// <param name="bytes">The bytes; they may end anywhere.</param>
    /// <exception cref="InvalidDataException">The backup is refused.</exception>
    public void Add(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Contains((byte)0))
        {
            this.Refuse();
        }

        while (!bytes.IsEmpty)
        {
            var end = bytes.IndexOf((byte)'\n');
            var part = end < 0 ? bytes : bytes[..end];

            // Rows of a table can be long and are not looked at: only a line which is the end mark counts.
            var room = this._state == State.CopyRows ? Math.Max(0, 8 - (int)this._line.Length) : MaximumStatementBytes - (int)this._line.Length;
            if (part.Length > room && this._state != State.CopyRows)
            {
                this.Refuse();
            }

            this._line.Write(part[..Math.Min(part.Length, room)]);
            if (end < 0)
            {
                return;
            }

            this.EndLine();
            bytes = bytes[(end + 1)..];
        }
    }

    /// <summary>Tells that the section ends here.</summary>
    /// <exception cref="InvalidDataException">The section ends within a statement or a table.</exception>
    public void EndSection()
    {
        if (this._line.Length > 0)
        {
            this.EndLine();
        }

        if (this._state != State.Statement || this._tokens.Count > 0)
        {
            this.Refuse();
        }
    }

    private static string WithSingleSpaces(string text) => Regex.Replace(text.Trim(), "\\s+", " ");

    private static bool IsWordStart(char c) => char.IsAsciiLetter(c) || c == '_';

    private static bool IsWordPart(char c) => char.IsAsciiLetterOrDigit(c) || c is '_' or '$';

    private static bool IsNameToken(string token) => token == "\"" || IsWordStart(token[0]);

    private void EndLine()
    {
        var line = Encoding.Latin1.GetString(this._line.GetBuffer(), 0, (int)this._line.Length);
        this._line.SetLength(0);
        if (this._isFirstLine)
        {
            this._isFirstLine = false;
            if (line.StartsWith("\u00EF\u00BB\u00BF", StringComparison.Ordinal))
            {
                line = line[3..];
            }
        }

        if (this._state == State.CopyRows)
        {
            if (line is "\\." or "\\.\r")
            {
                this._state = State.Statement;
            }
        }
        else
        {
            this.ReadLine(line.EndsWith('\r') ? line[..^1] : line);
        }

        this._lineNumber++;
    }

    private void ReadLine(string line)
    {
        // The marks which newer versions of pg_dump put around a dump; the restore leaves them out.
        if (this._state == State.Statement && this._tokens.Count == 0 && IsRestrictMark(line))
        {
            return;
        }

        if (this._text.Length + line.Length > MaximumStatementBytes)
        {
            this.Refuse();
        }

        var start = 0;
        var i = 0;
        while (i < line.Length)
        {
            var c = line[i];
            if (c == '\\')
            {
                this.Refuse();
            }

            switch (this._state)
            {
                case State.InText or State.InName:
                    if (c == (this._state == State.InText ? '\'' : '"'))
                    {
                        if (i + 1 < line.Length && line[i + 1] == c)
                        {
                            i++;
                        }
                        else
                        {
                            this._state = State.Statement;
                        }
                    }

                    i++;
                    continue;
                case State.InBody:
                    if (c == '$' && i + 1 < line.Length && line[i + 1] == '$')
                    {
                        this._state = State.Statement;
                        i++;
                    }

                    i++;
                    continue;
            }

            if (c is ' ' or '\t')
            {
                i++;
            }
            else if (c == '-' && i + 1 < line.Length && line[i + 1] == '-')
            {
                if (line.AsSpan(i).Contains('\\'))
                {
                    this.Refuse();
                }

                line = line[..i];
            }
            else if (c == ';')
            {
                this._text.Append(line, start, i - start);
                this.EndStatement();
                i++;
                start = i;
                if (this._state == State.CopyRows)
                {
                    if (!string.IsNullOrWhiteSpace(line[i..]))
                    {
                        this.Refuse();
                    }

                    return;
                }
            }
            else if (c is '\'' or '"')
            {
                this._tokens.Add(c.ToString());
                this._state = c == '\'' ? State.InText : State.InName;
                i++;
            }
            else if (c == '$' && i + 1 < line.Length && line[i + 1] == '$')
            {
                this._tokens.Add("$$");
                this._state = State.InBody;
                i += 2;
            }
            else if (IsWordStart(c) || char.IsAsciiDigit(c))
            {
                var from = i;
                var isWord = IsWordStart(c);
                while (i < line.Length && (isWord ? IsWordPart(line[i]) : char.IsAsciiDigit(line[i]) || line[i] == '.'))
                {
                    i++;
                }

                this._tokens.Add(isWord ? line[from..i].ToLowerInvariant() : "0");
            }
            else if (c == ':' && i + 1 < line.Length && line[i + 1] == ':')
            {
                this._tokens.Add("::");
                i += 2;
            }
            else if ("(),.=<>!+-*/[]|~%".Contains(c, StringComparison.Ordinal) && !(c == '/' && i + 1 < line.Length && line[i + 1] == '*'))
            {
                this._tokens.Add(c.ToString());
                i++;
            }
            else
            {
                this.Refuse();
            }
        }

        this._text.Append(line, start, line.Length - start).Append('\n');
        if (this._state == State.Statement && this._tokens.Count == 0)
        {
            this._text.Clear();
        }
    }

    private static bool IsRestrictMark(string line)
    {
        foreach (var mark in new[] { "\\restrict ", "\\unrestrict " })
        {
            if (line.StartsWith(mark, StringComparison.Ordinal))
            {
                var key = line[mark.Length..];
                return key.Length > 0 && key.All(char.IsAsciiLetterOrDigit);
            }
        }

        return false;
    }

    private void EndStatement()
    {
        var shape = string.Join(' ', this._tokens);
        if (Copy.IsMatch(shape))
        {
            this._state = State.CopyRows;
        }
        else if (!WholeStatement.IsMatch(shape)
                 && !(WithExpressions.IsMatch(shape) && this.CallsOnlyKnownFunctions())
                 && !Exact.Contains(WithSingleSpaces(this._text.ToString())))
        {
            this.Refuse();
        }

        this._tokens.Clear();
        this._text.Clear();
    }

    private bool CallsOnlyKnownFunctions()
    {
        var depth = 0;
        for (var i = 0; i < this._tokens.Count; i++)
        {
            var token = this._tokens[i];
            if (NeverInExpressions.Contains(token) || token == "$$")
            {
                return false;
            }

            if (token == ")" && --depth < 0)
            {
                return false;
            }

            if (token != "(")
            {
                continue;
            }

            depth++;
            if (i == 0 || !IsNameToken(this._tokens[i - 1]))
            {
                continue;
            }

            // "schema.name (" is a list of columns only directly after the words which name a table.
            var start = i - 1;
            if (start >= 2 && this._tokens[start - 1] == "." && IsNameToken(this._tokens[start - 2]))
            {
                start -= 2;
            }

            var isTable = start > 0 && this._tokens[start - 1] is "table" or "references" or "into";
            var isKnown = start == i - 1 && BeforeBracket.Contains(this._tokens[start]);
            if (!isTable && !isKnown)
            {
                return false;
            }
        }

        return depth == 0;
    }

    private void Refuse() => throw new InvalidDataException($"{RefusedMessage} ({this._lineNumber})");
}
