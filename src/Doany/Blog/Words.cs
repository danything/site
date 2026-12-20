namespace Doany.Blog;

/// <summary>
/// 語数 (今のブログと同じ数え方。もとは reading-time 1.5)。CJK の文字は 1 文字を 1 語、それ以外は空白で区切ったものを 1 語。
/// CJK の文字の直後の記号と空白は数えない
/// </summary>
public static class Words
{
    static bool In(char c, ReadOnlySpan<(int Lo, int Hi)> ranges)
    {
        foreach (var (lo, hi) in ranges)
            if (lo <= c && c <= hi) return true;
        return false;
    }

    // ひらがな・CJK 統合漢字・ハングル (カタカナは入れない。reading-time と同じ)
    static bool Cjk(char c) => In(c, [(0x3040, 0x309f), (0x4e00, 0x9fff), (0xac00, 0xd7a3)]);
    static bool Bound(char c) => c is ' ' or '\n' or '\r' or '\t';
    static bool Punctuation(char c) => In(c, [(0x21, 0x2f), (0x3a, 0x40), (0x5b, 0x60), (0x7b, 0x7e), (0x3000, 0x303f), (0xff00, 0xffef)]);

    public static int Count(string text)
    {
        var words = 0;
        var start = 0;
        var end = text.Length - 1;
        while (start < text.Length && Bound(text[start])) start++;
        while (end >= 0 && Bound(text[end])) end--;
        var s = text + "\n";
        for (var i = start; i <= end; i++)
        {
            if (Cjk(s[i]) || (!Bound(s[i]) && (Bound(s[i + 1]) || Cjk(s[i + 1])))) words++;
            if (Cjk(s[i]))
                while (i <= end && (Punctuation(s[i + 1]) || Bound(s[i + 1]))) i++;
        }
        return words;
    }
}
