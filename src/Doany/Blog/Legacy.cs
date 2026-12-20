using System.Text.RegularExpressions;
using Doany.Corp;

namespace Doany.Blog;

/// <summary>旧 URL の行き先。Location は https://doany.io からの絶対 URL (Gone なら 410)</summary>
public sealed record LegacyResult(string? Location)
{
    public bool Gone => Location is null;
}

/// <summary>
/// 旧ブログの URL (b.doany.io・ブログが doany.io にあったころ・旧 Next.js 版) を、1 回で新 URL へ送る (docs/blog.md の「転送」)。
/// 行き先のページが無いもの (知らない slug) は送らない (null。呼ぶ側で 404)
/// </summary>
public static partial class Legacy
{
    public const string OldHost = "b.doany.io";
    /// <summary>旧コメントサーバー (yosegaki)。コメントは記事の中に移ったので、どのパスもブログのトップへ送る</summary>
    public const string OldCommentsHost = "yk.doany.io";

    public static void HandleOldComments(HttpContext http)
    {
        http.Response.StatusCode = 301;
        http.Response.Headers.Location = Corp.Site.Origin + Corp.Site.Blog;
        http.Response.Headers.CacheControl = "public, max-age=3600";
    }

    /// <summary>意図して消した記事。旧 URL でも新 URL でも 410</summary>
    public static readonly HashSet<string> Gone = new(StringComparer.Ordinal)
    {
        "wpdevenv", "hhvmlaravel", "wpgit", "ec-ajax", "paypalmeetup", "doodcron", "zabbixifttt", "mstdn", "bbdhdeploy",
        "dockerzabbix", "kadouhyou", "worklog-from-logs", "slack-search-read", "ubuntulxdnet", "op25b",
    };

    /// <summary>
    /// 書き直して別の slug にした記事 (旧 slug → 新 slug)。旧 URL でも新 URL でも新しい記事へ送る。
    /// hello は旧 Next.js のご挨拶、renewal は Astro のころの構成の記事 (2026-12 に blog-on-dotnet に置き換えた)、
    /// svelte-bun-sqlite は SvelteKit + Bun のころのアプリの構成の記事 (2026-12 に dotnet-aot-sqlite に置き換えた)
    /// </summary>
    public static readonly Dictionary<string, string> Moved = new(StringComparer.Ordinal)
    {
        ["hello"] = "blog-on-dotnet",
        ["renewal"] = "blog-on-dotnet",
        ["svelte-bun-sqlite"] = "dotnet-aot-sqlite",
    };

    /// <summary>b.doany.io のころにあった記事 (旧サイトマップに載せる。2026-12 の時点)</summary>
    public static readonly string[] OldSlugs =
        ["audi-coding", "guiubuntunet", "hlsrate", "mstripe", "ntg-ssd", "number", "oss-transfer", "rdsecsdump", "renewal", "svelte-bun-sqlite", "truck"];

    [GeneratedRegex(@"^/og/(en/)?([a-z0-9-]+)\.png$")]
    private static partial Regex Og();

    /// <param name="oldHost">b.doany.io で受けたか (false は doany.io)</param>
    /// <param name="path">リクエストのパス (デコード前)</param>
    /// <param name="query">"?a=b" か ""</param>
    /// <param name="exists">新しい記事があるか (日本語・英語どちらでも)</param>
    public static LegacyResult? Resolve(bool oldHost, string path, string query, Func<string, Lang, bool> exists)
    {
        if (Og().Match(path) is { Success: true } og)
        {
            var (en, s) = (og.Groups[1].Success, og.Groups[2].Value);
            s = Moved.GetValueOrDefault(s, s);
            return exists(s, en ? Lang.En : Lang.Ja) ? To(oldHost, path, en ? $"/blog/og/en/{s}.png" : $"/blog/og/{s}.png", query) : null;
        }
        if (oldHost && path.StartsWith("/static/", StringComparison.Ordinal)) return To(oldHost, path, path, query);

        var t = path.Length > 1 ? path.TrimEnd('/') : path;
        var lang = Lang.Ja;
        if (t == "/en" || t.StartsWith("/en/", StringComparison.Ordinal))
        {
            lang = Lang.En;
            t = t[3..];
        }
        string L(string p) => Langs.LocaleUrl(p, lang);
        var parts = t.Split('/', StringSplitOptions.RemoveEmptyEntries);

        // 一覧 (トップ・ページ送り)。doany.io の / と /en/ は corp のトップなので、トップだけ b.doany.io に限る
        if (parts.Length == 0)
            return oldHost ? To(oldHost, path, L("/blog/"), query) : null;
        if (parts.Length == 1 && parts[0].All(char.IsAsciiDigit))
            return To(oldHost, path, L("/blog/"), query);
        switch (parts)
        {
            case ["blog"]:
            case ["blog", "page", var n] when n.All(char.IsAsciiDigit):
                return To(oldHost, path, L("/blog/"), query);
            // プロフィールは doany.io の /profile/ にまとめた (2026-12-20。/blog/about/ もここから送る)
            case ["about" or "projects"] or ["blog", "about"]:
                return To(oldHost, path, L(Site.Profile), query);
            case ["posts" or "blog", var moved] when Moved.TryGetValue(moved, out var to):
                return To(oldHost, path, L($"/blog/{to}/"), query);
            case ["posts" or "blog", var slug]:
                if (Gone.Contains(slug)) return new(null);
                if (exists(slug, lang)) return To(oldHost, path, L($"/blog/{slug}/"), query);
                // b.doany.io の /blog/archive/・/blog/rss.xml など、新しい所と同じパス
                return oldHost && parts[0] == "blog" ? To(oldHost, path, Slash(path), query) : null;
            case ["archive" or "tags"]:
                return To(oldHost, path, L("/blog/archive/"), query);
            case ["tags", var tag]:
                return To(oldHost, path, L("/blog/archive/") + "?tag=" + Uri.EscapeDataString(Uri.UnescapeDataString(tag)), query);
            case ["rss.xml" or "feed.xml"]:
                return To(oldHost, path, L("/blog/rss.xml"), query);
            case ["blog", ..] when oldHost:
                // b.doany.io の /blog/og/… など、新しい所と同じパス
                return To(oldHost, path, Slash(path), query);
        }
        return null;
    }

    /// <summary>ページのパス (最後の部分に拡張子が無い) なら末尾に / を足す (新しい所でもう 1 回転送されないように)</summary>
    static string Slash(string path) =>
        path.EndsWith('/') || path[(path.LastIndexOf('/') + 1)..].Contains('.') ? path : path + "/";

    /// <summary>
    /// 新 URL へ。今の corp が知らないパスを b.doany.io の同じパスへ期限なしの 301 で送っているので、
    /// b.doany.io からの転送には全部 ?from=b を付け、ブラウザに残った今の corp・旧 Caddy の 301 と別の URL にする (ループを避ける)
    /// </summary>
    static LegacyResult To(bool oldHost, string from, string target, string query)
    {
        var q = query;
        var hash = target.IndexOf('?', StringComparison.Ordinal);
        if (hash >= 0)
        {
            q = target[hash..] + (query.Length > 1 ? "&" + query[1..] : "");
            target = target[..hash];
        }
        if (oldHost) q = q.Length > 1 ? q + "&from=b" : "?from=b";
        return new("https://doany.io" + target + q);
    }
}
