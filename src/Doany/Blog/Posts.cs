using System.Globalization;
using System.Security.Cryptography;

namespace Doany.Blog;

/// <summary>記事 1 本 (1 つの言語)</summary>
/// <param name="SourceHash">英訳: 頭の sourceHash。日本語: 原文ファイルの SHA-256 の先頭 16 文字 (英訳が追いついているかを見る)</param>
/// <param name="ImageInfo">Image の縦横と srcset (wwwroot に無い画像は null)</param>
public sealed record Post(string Slug, Lang Lang, string Title, DateOnly Published, DateOnly? Updated, bool Draft, string Description,
    string? Image, string[] Tags, string? Category, string? SourceHash, Rendered Body, int Words, ImageInfo? ImageInfo)
{
    /// <summary>新 URL のパス (/blog/x/・/en/blog/x/)</summary>
    public string Path => Langs.LocaleUrl($"/blog/{Slug}/", Lang);

    /// <summary>一覧に出す説明 (無ければ最初の段落)</summary>
    public string Summary => Description.Length > 0 ? Description : Body.Excerpt;

    /// <summary>読む分数 (1 分 200 語。今のブログと同じ)</summary>
    public int Minutes => Math.Max(1, (int)Math.Round(Words / 200.0));

    public DateOnly LastModified => Updated ?? Published;

    /// <summary>コメントのスレッドの鍵。ブログが doany.io にあったころの URL のまま (yosegaki の DB を引き継ぐ)</summary>
    public string ThreadKey => $"https://doany.io{Langs.LocaleUrl($"/posts/{Slug}/", Lang)}";

    /// <summary>RSS の guid。b.doany.io のころの URL のまま (購読者に新着で出直さないように)</summary>
    public string Guid => $"https://b.doany.io{Langs.LocaleUrl($"/posts/{Slug}/", Lang)}";
}

/// <summary>プロフィール (about.md・about-en.md)</summary>
public sealed record About(Lang Lang, Rendered Body);

/// <summary>
/// リポジトリ直下の blog/ (posts/・posts-en/・about.md・about-en.md) を起動時に全部読む。
/// 名前は日本語版と英訳で同じ。使えない slug・知らない言語のコード・読めない頭は起動時に落とす
/// </summary>
public sealed class Posts
{
    /// <summary>slug に使えない名前 (ブログのページと、転送・410 で使う名前)</summary>
    public static readonly HashSet<string> Reserved = new(StringComparer.Ordinal) { "archive", "search", "about", "og", "rss.xml", "page" };

    public IReadOnlyList<Post> All { get; }
    public IReadOnlyDictionary<Lang, About> Abouts { get; }

    public Posts(string root, Markdown markdown)
    {
        var all = new List<Post>();
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (dir, lang) in new[] { ("posts", Lang.Ja), ("posts-en", Lang.En) })
            foreach (var file in Directory.GetFiles(Path.Combine(root, dir), "*.md").Order(StringComparer.Ordinal))
            {
                var slug = Path.GetFileNameWithoutExtension(file);
                if (Reserved.Contains(slug) || Legacy.Gone.Contains(slug) || Legacy.Moved.ContainsKey(slug) || slug.All(char.IsAsciiDigit) || !slug.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
                    throw new InvalidDataException($"使えない slug: {file}");
                var raw = File.ReadAllBytes(file);
                if (lang == Lang.Ja) hashes[slug] = Hash(raw);
                try { all.Add(Read(slug, lang, System.Text.Encoding.UTF8.GetString(raw), markdown)); }
                catch (Exception e) when (e is FormatException or InvalidDataException) { throw new InvalidDataException($"{file}: {e.Message}", e); }
            }
        foreach (var en in all.Where(p => p.Lang == Lang.En))
            if (!hashes.ContainsKey(en.Slug)) throw new InvalidDataException($"原文の無い英訳: {en.Slug}");
        All = all.Select(p => p.Lang == Lang.Ja ? p with { SourceHash = hashes[p.Slug] } : p)
            .OrderByDescending(p => p.Published).ThenBy(p => p.Slug, StringComparer.Ordinal).ToList();
        Abouts = new Dictionary<Lang, About>
        {
            [Lang.Ja] = new(Lang.Ja, markdown.Render(Frontmatter.Split(File.ReadAllText(Path.Combine(root, "about.md"))).Body, Lang.Ja)),
            [Lang.En] = new(Lang.En, markdown.Render(Frontmatter.Split(File.ReadAllText(Path.Combine(root, "about-en.md"))).Body, Lang.En)),
        };
    }

    /// <summary>載せる記事 (下書きを除く。新しい順)</summary>
    public IEnumerable<Post> Published(Lang lang) => All.Where(p => p.Lang == lang && !p.Draft);

    public Post? Find(string slug, Lang lang) => All.FirstOrDefault(p => p.Slug == slug && p.Lang == lang);

    /// <summary>英訳が原文に追いついていない (原文が訳したあとに変わった)</summary>
    public bool Outdated(Post en) => en.Lang == Lang.En && Find(en.Slug, Lang.Ja) is { } ja && ja.SourceHash != en.SourceHash;

    /// <summary>前後の記事 (同じ言語の公開済みの中で。Newer は 1 つ新しい記事)</summary>
    public (Post? Newer, Post? Older) Neighbors(Post post)
    {
        var list = Published(post.Lang).ToList();
        var i = list.FindIndex(p => p.Slug == post.Slug);
        if (i < 0) return (null, null);
        return (i > 0 ? list[i - 1] : null, i + 1 < list.Count ? list[i + 1] : null);
    }

    /// <summary>関連記事: タグの重なりの数 → 同じカテゴリ → 新しい順で 3 本 (重なりもカテゴリも無いものは出さない)。
    /// すぐ下に出る前後の記事は除く</summary>
    public IReadOnlyList<Post> Related(Post post)
    {
        var (newer, older) = Neighbors(post);
        return Published(post.Lang)
            .Where(p => p.Slug != post.Slug && p.Slug != newer?.Slug && p.Slug != older?.Slug)
            .Select(p => (Post: p, Tags: p.Tags.Intersect(post.Tags, StringComparer.Ordinal).Count(), Same: p.Category is not null && p.Category == post.Category))
            .Where(x => x.Tags > 0 || x.Same)
            .OrderByDescending(x => x.Tags).ThenByDescending(x => x.Same).ThenByDescending(x => x.Post.Published)
            .Take(3).Select(x => x.Post).ToList();
    }

    /// <summary>原文ファイル全体の SHA-256 の先頭 16 文字 (翻訳の CI と同じ)</summary>
    public static string Hash(byte[] raw) => Convert.ToHexStringLower(SHA256.HashData(raw))[..16];

    static Post Read(string slug, Lang lang, string raw, Markdown markdown)
    {
        var (head, body) = Frontmatter.Split(raw);
        var title = head["title"] ?? throw new FormatException("title が無い");
        var rendered = markdown.Render(body, lang);
        return new(slug, lang, title, Date(head["published"]) ?? throw new FormatException("published が無い"), Date(head["updated"]),
            head["draft"] == "true", head["description"] ?? "", head["image"] is { Length: > 0 } image ? image : null,
            head.List("tags"), head["category"] is { Length: > 0 } c ? c : null, head["sourceHash"], rendered, Words.Count(rendered.Text),
            head["image"] is { Length: > 0 } src ? markdown.Images.Get(src) : null);
    }

    static DateOnly? Date(string? s) => string.IsNullOrEmpty(s) ? null : DateOnly.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
