using System.Text;

namespace Doany.Blog;

/// <summary>検索の当たり 1 つ。Snippet は本文の抜粋 (エスケープ済み・語に &lt;mark&gt;)</summary>
public sealed record Hit(Post Post, string Snippet);

/// <summary>
/// サーバーでの検索 (/blog/search/?q=)。題・説明・タグ・カテゴリ・本文を、空白で区切った語の全部を含むもので探す (AND)。
/// 大文字と小文字・全角と半角の英数字は区別しない。並びは題 > タグ・カテゴリ > 説明 > 本文に当たった語の数、同じなら新しい順
/// </summary>
public static class Search
{
    public const int MaxQuery = 100;

    public static IReadOnlyList<string> Terms(string q) =>
        Fold(q.Length > MaxQuery ? q[..MaxQuery] : q).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.Ordinal).Take(10).ToList();

    public static IReadOnlyList<Hit> Find(IEnumerable<Post> posts, IReadOnlyList<string> terms)
    {
        if (terms.Count == 0) return [];
        var hits = new List<(Hit Hit, int Score)>();
        foreach (var p in posts)
        {
            var title = Fold(p.Title);
            var tags = Fold(string.Join(' ', p.Tags.Append(p.Category ?? "")));
            var description = Fold(p.Description);
            var body = Fold(p.Body.Text);
            var score = 0;
            var all = true;
            foreach (var t in terms)
            {
                var s = (title.Contains(t, StringComparison.Ordinal) ? 8 : 0) + (tags.Contains(t, StringComparison.Ordinal) ? 4 : 0)
                    + (description.Contains(t, StringComparison.Ordinal) ? 2 : 0) + (body.Contains(t, StringComparison.Ordinal) ? 1 : 0);
                if (s == 0) { all = false; break; }
                score += s;
            }
            if (all) hits.Add((new(p, Snippet(p.Body.Text, body, terms)), score));
        }
        return hits.OrderByDescending(h => h.Score).ThenByDescending(h => h.Hit.Post.Published).Select(h => h.Hit).ToList();
    }

    /// <summary>本文で最初に当たった語のまわり (前 40 字・後ろ 80 字)。当たらなければ頭から</summary>
    static string Snippet(string text, string folded, IReadOnlyList<string> terms)
    {
        var at = terms.Select(t => folded.IndexOf(t, StringComparison.Ordinal)).Where(i => i >= 0).DefaultIfEmpty(0).Min();
        var start = Math.Max(0, at - 40);
        var end = Math.Min(text.Length, at + 80);
        // 印を付ける範囲 (語が重なれば 1 つに)
        var marks = new bool[end - start];
        foreach (var t in terms)
            for (var i = folded.IndexOf(t, start, StringComparison.Ordinal); i >= 0 && i < end; i = folded.IndexOf(t, i + 1, StringComparison.Ordinal))
                for (var j = i; j < Math.Min(end, i + t.Length); j++) marks[j - start] = true;
        var sb = new StringBuilder(start > 0 ? "…" : "");
        var open = false;
        for (var i = start; i < end; i++)
        {
            var m = marks[i - start];
            if (m != open) { sb.Append(m ? "<mark>" : "</mark>"); open = m; }
            var ch = text[i];
            if (ch is '\n' or '\r' or '\t') ch = ' ';
            Highlighter.Escape(sb, ch.ToString());
        }
        if (open) sb.Append("</mark>");
        if (end < text.Length) sb.Append('…');
        return sb.ToString();
    }

    /// <summary>全角の英数字・記号と全角の空白を半角に、英字を小文字に (1 字は 1 字のままなので、位置は元の字と同じ)</summary>
    public static string Fold(string s) => string.Create(s.Length, s, static (span, src) =>
    {
        for (var i = 0; i < src.Length; i++)
        {
            var c = src[i];
            if (c is >= '\uFF01' and <= '\uFF5E') c = (char)(c - 0xFEE0);
            else if (c == '\u3000') c = ' ';
            span[i] = char.ToLowerInvariant(c);
        }
    });
}
