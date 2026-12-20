using System.Text;

namespace Doany.Blog;

/// <summary>
/// 記事の頭の YAML (--- で挟んだ所)。書いているのは平らな「名前: 値」だけなので、その形だけを読む。
/// 値は引用符 ("…" と '…') の有無を問わない文字列か、[ "a", "b" ] の配列。配列は次の行 (字下げ) に続けてよい
/// </summary>
public sealed class Frontmatter
{
    readonly Dictionary<string, object> values = new(StringComparer.Ordinal);

    public string? this[string key] => values.TryGetValue(key, out var v) ? v as string : null;

    public string[] List(string key) => values.TryGetValue(key, out var v) ? v as string[] ?? (v is "" ? [] : [(string)v]) : [];

    /// <summary>頭と本文に分ける。頭が無ければ空の頭</summary>
    public static (Frontmatter Head, string Body) Split(string raw)
    {
        raw = raw.Replace("\r\n", "\n", StringComparison.Ordinal);
        var head = new Frontmatter();
        if (!raw.StartsWith("---\n", StringComparison.Ordinal)) return (head, raw);
        var end = raw.IndexOf("\n---\n", 3, StringComparison.Ordinal);
        if (end < 0) throw new FormatException("頭の --- が閉じていない");
        string? key = null;
        var value = new StringBuilder();
        foreach (var line in raw[4..end].Split('\n'))
        {
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t'))
            {
                value.Append(' ').Append(line.Trim());
                continue;
            }
            if (key is not null) head.values[key] = Value(value.ToString().Trim());
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#')) { key = null; continue; }
            if (colon <= 0) throw new FormatException($"読めない行: {line}");
            key = line[..colon].Trim();
            value.Clear().Append(line[(colon + 1)..]);
        }
        if (key is not null) head.values[key] = Value(value.ToString().Trim());
        return (head, raw[(end + 5)..]);
    }

    static object Value(string v)
    {
        if (v.StartsWith('[') && v.EndsWith(']'))
        {
            var items = new List<string>();
            var i = 1;
            while (i < v.Length - 1)
            {
                if (v[i] is ' ' or ',') { i++; continue; }
                var (item, next) = Scalar(v, i, ",]");
                items.Add(item);
                i = next;
            }
            return items.ToArray();
        }
        return v.Length == 0 ? "" : Scalar(v, 0, "").Value;
    }

    /// <summary>引用符つき・無しの文字列 1 つ。stops は引用符の無いときに切る字</summary>
    static (string Value, int Next) Scalar(string s, int i, string stops)
    {
        var sb = new StringBuilder();
        if (s[i] == '"')
        {
            for (i++; i < s.Length && s[i] != '"'; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length) i++;
                sb.Append(s[i]);
            }
            return (sb.ToString(), i + 1);
        }
        if (s[i] == '\'')
        {
            for (i++; i < s.Length; i++)
            {
                if (s[i] == '\'')
                {
                    if (i + 1 < s.Length && s[i + 1] == '\'') { sb.Append('\''); i++; continue; }
                    break;
                }
                sb.Append(s[i]);
            }
            return (sb.ToString(), i + 1);
        }
        var start = i;
        while (i < s.Length && (stops.Length == 0 || !stops.Contains(s[i], StringComparison.Ordinal))) i++;
        var raw = s[start..i];
        // 行末のコメント ( #…) は外す
        var hash = raw.IndexOf(" #", StringComparison.Ordinal);
        return ((hash >= 0 ? raw[..hash] : raw).Trim(), i);
    }
}
