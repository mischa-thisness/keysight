using System.Globalization;
using System.Text;

namespace KeySightWin.Engine;

public enum JsoncKind { Object, Array, String, Number, True, False, Null }

/// <summary>A JSONC value and where it sits in the source text (<c>[Start, End)</c>).</summary>
public sealed class JsoncNode
{
    public JsoncKind Kind { get; init; }
    public int Start { get; init; }
    public int End { get; internal set; }
    /// <summary>Decoded value of a string node.</summary>
    public string? StringValue { get; init; }
    public List<JsoncMember> Members { get; } = new();
    public List<JsoncNode> Items { get; } = new();

    /// <summary>The member called <paramref name="name"/> (the last one wins, as in JSON parsers), or null.</summary>
    public JsoncMember? Member(string name)
    {
        for (int i = Members.Count - 1; i >= 0; i--)
            if (Members[i].Name == name) return Members[i];
        return null;
    }

    public JsoncNode? Get(string name) => Member(name)?.Value;

    public string? GetString(string name) => Get(name) is { Kind: JsoncKind.String } n ? n.StringValue : null;
}

/// <summary>An object member; <see cref="Start"/> is where its quoted name begins.</summary>
public sealed class JsoncMember
{
    public string Name { get; init; } = "";
    public int Start { get; init; }
    public JsoncNode Value { get; init; } = null!;
}

/// <summary>
/// JSONC (JSON with // and /* */ comments and trailing commas, as used by VS Code and Windows Terminal)
/// parsing with source positions, plus edits that change only the bytes they must. Rewriting another app's
/// settings file through a JSON serializer would drop the user's comments and reformat the whole file; these
/// edits keep every comment, blank line and the existing indentation and line endings.
/// Each edit returns new text; re-parse it before the next edit.
/// </summary>
public static class JsoncText
{
    // ---- Parsing ----

    /// <summary>Parses <paramref name="text"/>; throws <see cref="FormatException"/> when it is not valid JSONC.</summary>
    public static JsoncNode Parse(string text)
    {
        int i = 0;
        SkipTrivia(text, ref i);
        var root = ParseValue(text, ref i, 0);
        SkipTrivia(text, ref i);
        if (i != text.Length) throw Error(text, i, "unexpected content after the top-level value");
        return root;
    }

    public static bool TryParse(string text, out JsoncNode? root)
    {
        try { root = Parse(text); return true; }
        catch (FormatException) { root = null; return false; }
    }

    /// <summary>True when the text holds nothing but whitespace and comments (an empty settings file).</summary>
    public static bool IsBlank(string text)
    {
        int i = 0;
        try { SkipTrivia(text, ref i); }
        catch (FormatException) { return false; }
        return i == text.Length;
    }

    private static FormatException Error(string text, int pos, string what)
    {
        int line = 1;
        for (int k = 0; k < pos && k < text.Length; k++) if (text[k] == '\n') line++;
        return new FormatException($"Invalid JSONC at line {line}: {what}.");
    }

    private static void SkipTrivia(string text, ref int i)
    {
        while (i < text.Length)
        {
            char c = text[i];
            if (c is ' ' or '\t' or '\r' or '\n' or '﻿') { i++; continue; }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n') i++;
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0) throw Error(text, i, "unterminated block comment");
                i = close + 2;
                continue;
            }
            break;
        }
    }

    private static JsoncNode ParseValue(string text, ref int i, int depth)
    {
        if (depth > 256) throw Error(text, i, "nesting is too deep");
        if (i >= text.Length) throw Error(text, i, "unexpected end of file");
        char c = text[i];
        int start = i;
        switch (c)
        {
            case '{':
            {
                var node = new JsoncNode { Kind = JsoncKind.Object, Start = start };
                i++;
                SkipTrivia(text, ref i);
                while (true)
                {
                    if (i >= text.Length) throw Error(text, i, "unterminated object");
                    if (text[i] == '}') { i++; break; }
                    if (text[i] != '"') throw Error(text, i, "expected a quoted property name");
                    int nameStart = i;
                    string name = ParseString(text, ref i);
                    SkipTrivia(text, ref i);
                    if (i >= text.Length || text[i] != ':') throw Error(text, i, "expected ':'");
                    i++;
                    SkipTrivia(text, ref i);
                    var value = ParseValue(text, ref i, depth + 1);
                    node.Members.Add(new JsoncMember { Name = name, Start = nameStart, Value = value });
                    SkipTrivia(text, ref i);
                    if (i < text.Length && text[i] == ',') { i++; SkipTrivia(text, ref i); continue; }
                    if (i < text.Length && text[i] == '}') { i++; break; }
                    throw Error(text, i, "expected ',' or '}'");
                }
                node.End = i;
                return node;
            }
            case '[':
            {
                var node = new JsoncNode { Kind = JsoncKind.Array, Start = start };
                i++;
                SkipTrivia(text, ref i);
                while (true)
                {
                    if (i >= text.Length) throw Error(text, i, "unterminated array");
                    if (text[i] == ']') { i++; break; }
                    node.Items.Add(ParseValue(text, ref i, depth + 1));
                    SkipTrivia(text, ref i);
                    if (i < text.Length && text[i] == ',') { i++; SkipTrivia(text, ref i); continue; }
                    if (i < text.Length && text[i] == ']') { i++; break; }
                    throw Error(text, i, "expected ',' or ']'");
                }
                node.End = i;
                return node;
            }
            case '"':
            {
                string s = ParseString(text, ref i);
                return new JsoncNode { Kind = JsoncKind.String, Start = start, End = i, StringValue = s };
            }
            case 't': return Literal(text, ref i, "true", JsoncKind.True);
            case 'f': return Literal(text, ref i, "false", JsoncKind.False);
            case 'n': return Literal(text, ref i, "null", JsoncKind.Null);
            default:
                if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber(text, ref i);
                throw Error(text, i, $"unexpected character '{c}'");
        }
    }

    private static JsoncNode Literal(string text, ref int i, string word, JsoncKind kind)
    {
        if (string.CompareOrdinal(text, i, word, 0, word.Length) != 0) throw Error(text, i, "unknown literal");
        int start = i;
        i += word.Length;
        return new JsoncNode { Kind = kind, Start = start, End = i };
    }

    private static JsoncNode ParseNumber(string text, ref int i)
    {
        int start = i;
        if (text[i] == '-') i++;
        if (i >= text.Length || !char.IsAsciiDigit(text[i])) throw Error(text, i, "invalid number");
        if (text[i] == '0') i++;
        else while (i < text.Length && char.IsAsciiDigit(text[i])) i++;
        if (i < text.Length && text[i] == '.')
        {
            i++;
            if (i >= text.Length || !char.IsAsciiDigit(text[i])) throw Error(text, i, "invalid number");
            while (i < text.Length && char.IsAsciiDigit(text[i])) i++;
        }
        if (i < text.Length && text[i] is 'e' or 'E')
        {
            i++;
            if (i < text.Length && text[i] is '+' or '-') i++;
            if (i >= text.Length || !char.IsAsciiDigit(text[i])) throw Error(text, i, "invalid number");
            while (i < text.Length && char.IsAsciiDigit(text[i])) i++;
        }
        return new JsoncNode { Kind = JsoncKind.Number, Start = start, End = i };
    }

    private static string ParseString(string text, ref int i)
    {
        var sb = new StringBuilder();
        i++; // opening quote
        while (true)
        {
            if (i >= text.Length) throw Error(text, i, "unterminated string");
            char c = text[i++];
            if (c == '"') return sb.ToString();
            if (c < 0x20) throw Error(text, i - 1, "control character in string");
            if (c != '\\') { sb.Append(c); continue; }
            if (i >= text.Length) throw Error(text, i, "unterminated string");
            char e = text[i++];
            switch (e)
            {
                case '"': sb.Append('"'); break;
                case '\\': sb.Append('\\'); break;
                case '/': sb.Append('/'); break;
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case 'u':
                    if (i + 4 > text.Length || !int.TryParse(text.AsSpan(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int cp))
                        throw Error(text, i, "invalid \\u escape");
                    sb.Append((char)cp);
                    i += 4;
                    break;
                default: throw Error(text, i - 1, "invalid escape");
            }
        }
    }

    // ---- Writing values ----

    /// <summary>A JSON string literal. Only quotes, backslashes and control characters are escaped,
    /// so key chords such as <c>ctrl+k</c> stay readable (no <c>+</c>).</summary>
    public static string Quote(string s)
    {
        var sb = new StringBuilder(s.Length + 2);
        sb.Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    /// <summary>The source text of <paramref name="node"/>.</summary>
    public static string Raw(string text, JsoncNode node) => text.Substring(node.Start, node.End - node.Start);

    // ---- Minimal edits ----

    /// <summary>Replaces the value <paramref name="node"/> with <paramref name="json"/>.</summary>
    public static string ReplaceValue(string text, JsoncNode node, string json) =>
        string.Concat(text.AsSpan(0, node.Start), json, text.AsSpan(node.End));

    /// <summary>Appends <paramref name="json"/> as the last element of <paramref name="array"/>.</summary>
    public static string AppendItem(string text, JsoncNode array, string json)
    {
        if (array.Kind != JsoncKind.Array) throw new ArgumentException("Not an array.", nameof(array));
        var spans = array.Items.Select(n => (n.Start, n.End)).ToList();
        return AppendChild(text, array, spans, json);
    }

    /// <summary>Appends the member <c>"name": json</c> as the last member of <paramref name="obj"/>.</summary>
    public static string AppendMember(string text, JsoncNode obj, string name, string json)
    {
        if (obj.Kind != JsoncKind.Object) throw new ArgumentException("Not an object.", nameof(obj));
        var spans = obj.Members.Select(m => (m.Start, m.Value.End)).ToList();
        return AppendChild(text, obj, spans, $"{Quote(name)}: {json}");
    }

    /// <summary>Sets member <paramref name="name"/> of <paramref name="obj"/> to <paramref name="json"/>,
    /// replacing its value when present and appending it otherwise.</summary>
    public static string SetMember(string text, JsoncNode obj, string name, string json)
    {
        var existing = obj.Member(name);
        return existing != null ? ReplaceValue(text, existing.Value, json) : AppendMember(text, obj, name, json);
    }

    /// <summary>Removes element <paramref name="index"/> of an array, or member <paramref name="index"/> of an object,
    /// with its separating comma (and its whole line when it sits on a line of its own).</summary>
    public static string RemoveAt(string text, JsoncNode container, int index)
    {
        var spans = container.Kind switch
        {
            JsoncKind.Array => container.Items.Select(n => (n.Start, n.End)).ToList(),
            JsoncKind.Object => container.Members.Select(m => (m.Start, m.Value.End)).ToList(),
            _ => throw new ArgumentException("Not a container.", nameof(container))
        };
        var (s, e) = spans[index];
        var removals = new List<(int Start, int End)>();
        int next = NextSignificant(text, e);
        if (next < text.Length && text[next] == ',')
        {
            int afterComma = next + 1;
            int eol = WhitespaceToEol(text, afterComma);
            int ls = LineStart(text, s);
            if (eol >= 0 && OnlyBlanks(text, ls, s))
                removals.Add((ls, SkipNewline(text, eol)));
            else
            {
                int end = afterComma;
                while (end < text.Length && text[end] is ' ' or '\t') end++;
                removals.Add((s, end));
            }
        }
        else
        {
            // The last child: the comma to drop is the one after the previous child.
            int comma = -1;
            if (index > 0)
            {
                int c = NextSignificant(text, spans[index - 1].End);
                if (c < text.Length && text[c] == ',') comma = c;
            }
            int eol = WhitespaceToEol(text, e);
            int ls = LineStart(text, s);
            if (eol >= 0 && OnlyBlanks(text, ls, s))
            {
                if (comma >= 0) removals.Add((comma, comma + 1));
                removals.Add((ls, SkipNewline(text, eol)));
            }
            else if (comma >= 0 && OnlyBlanks(text, comma + 1, s))
                removals.Add((comma, e));
            else
            {
                if (comma >= 0) removals.Add((comma, comma + 1));
                removals.Add((s, e));
            }
        }
        var sb = new StringBuilder(text);
        foreach (var (rs, re) in removals.OrderByDescending(r => r.Start))
            sb.Remove(rs, re - rs);
        return sb.ToString();
    }

    private static string AppendChild(string text, JsoncNode container, List<(int Start, int End)> children, string child)
    {
        string nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        int close = container.End - 1;

        if (children.Count == 0)
        {
            int ls = LineStart(text, container.Start);
            string baseIndent = LeadingBlanks(text, ls);
            string unit = baseIndent.Contains('\t') ? "\t" : "    ";
            string inner = text.Substring(container.Start + 1, close - container.Start - 1);
            if (inner.Trim().Length == 0)
                return string.Concat(text.AsSpan(0, container.Start + 1), nl + baseIndent + unit + child + nl + baseIndent, text.AsSpan(close));
            // Comments inside an empty container: keep them and add the child before the closing bracket.
            int closeLine = LineStart(text, close);
            if (inner.Contains('\n') && OnlyBlanks(text, closeLine, close))
                return text.Insert(closeLine, baseIndent + unit + child + nl);
            return text.Insert(close, " " + child + " ");
        }

        var (lastStart, lastEnd) = children[^1];
        int next = NextSignificant(text, lastEnd);
        bool trailingComma = next < text.Length && text[next] == ',';
        int afterLast = trailingComma ? next + 1 : lastEnd;
        int lastLine = LineStart(text, lastStart);
        bool ownLine = OnlyBlanks(text, lastLine, lastStart) && lastLine > container.Start;
        if (ownLine)
        {
            int eol = TriviaToEol(text, afterLast);
            if (eol >= 0)
            {
                string indent = text.Substring(lastLine, lastStart - lastLine);
                string result = text.Insert(eol, nl + indent + child + (trailingComma ? "," : ""));
                return trailingComma ? result : result.Insert(lastEnd, ",");
            }
        }
        return trailingComma ? text.Insert(afterLast, " " + child + ",") : text.Insert(lastEnd, ", " + child);
    }

    private static int NextSignificant(string text, int i)
    {
        try { SkipTrivia(text, ref i); } catch (FormatException) { }
        return i;
    }

    private static int LineStart(string text, int pos)
    {
        int nl = pos > 0 ? text.LastIndexOf('\n', pos - 1) : -1;
        return nl + 1;
    }

    private static bool OnlyBlanks(string text, int from, int to)
    {
        for (int k = from; k < to; k++) if (text[k] is not (' ' or '\t' or '﻿')) return false;
        return true;
    }

    private static string LeadingBlanks(string text, int lineStart)
    {
        int k = lineStart;
        while (k < text.Length && text[k] is ' ' or '\t') k++;
        return text.Substring(lineStart, k - lineStart);
    }

    /// <summary>Index of the line break after <paramref name="pos"/> when only spaces and tabs come before it, else -1.</summary>
    private static int WhitespaceToEol(string text, int pos)
    {
        int k = pos;
        while (k < text.Length && text[k] is ' ' or '\t') k++;
        if (k == text.Length) return k;
        if (text[k] == '\n') return k;
        if (text[k] == '\r' && k + 1 < text.Length && text[k + 1] == '\n') return k;
        return -1;
    }

    /// <summary>Index of the line break after <paramref name="pos"/> when only blanks and comments come before it, else -1.</summary>
    private static int TriviaToEol(string text, int pos)
    {
        int k = pos;
        while (k < text.Length)
        {
            char c = text[k];
            if (c is ' ' or '\t') { k++; continue; }
            if (c == '\n') return k;
            if (c == '\r' && k + 1 < text.Length && text[k + 1] == '\n') return k;
            if (c == '/' && k + 1 < text.Length && text[k + 1] == '/')
            {
                int nl = text.IndexOf('\n', k);
                if (nl < 0) return text.Length;
                return nl > 0 && text[nl - 1] == '\r' ? nl - 1 : nl;
            }
            if (c == '/' && k + 1 < text.Length && text[k + 1] == '*')
            {
                int close = text.IndexOf("*/", k + 2, StringComparison.Ordinal);
                if (close < 0 || text.IndexOf('\n', k, close - k) >= 0) return -1;
                k = close + 2;
                continue;
            }
            return -1;
        }
        return text.Length;
    }

    private static int SkipNewline(string text, int eol)
    {
        if (eol < text.Length && text[eol] == '\r') eol++;
        if (eol < text.Length && text[eol] == '\n') eol++;
        return eol;
    }
}
