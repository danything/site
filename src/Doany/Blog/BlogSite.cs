using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Doany.Comments;
using Doany.Corp;
using Doany.Pages.Blog;
using RazorSlices;

namespace Doany.Blog;

/// <summary>
/// ブログ (doany.io/blog/・/en/blog/) と、旧 URL の転送 (b.doany.io と doany.io の旧パス。Legacy.cs)。docs/blog.md
/// <list type="bullet">
/// <item>記事・一覧・アーカイブ (絞り込みごと)・プロフィール・RSS は起動時に描いてメモリに持つ。コメントか GitHub カードが変わったら描き直す</item>
/// <item>記事のコメント欄 (Comments/) はだれでもない人に見える一覧をここで描く。書き込みがあれば <see cref="CommentsChanged"/> で描き直す</item>
/// <item>検索 (?q=) と下書きのプレビュー (?preview=&lt;鍵&gt;) はリクエストごとに描く</item>
/// </list>
/// </summary>
public sealed class BlogSite
{
    const string RedirectCache = "public, max-age=3600";

    readonly Assets assets;
    readonly Posts posts;
    readonly Live live;
    readonly CorpSite corp;
    readonly string? previewToken;
    readonly CommentStore? comments;
    readonly CommentOptions? commentOptions;
    /// <summary>描き直しを 1 本ずつにする (コメントの書き込みと GitHub カードの取り直しが重なっても)</summary>
    readonly SemaphoreSlim renderLock = new(1, 1);
    int dirty;
    Dictionary<string, long> counts = new(StringComparer.Ordinal);
    /// <summary>スレッドの鍵 → 記事 (公開している記事だけ。コメントはここにある記事にだけ書ける)</summary>
    readonly Dictionary<string, Post> threads;
    readonly Dictionary<string, Served> og = new(StringComparer.Ordinal);
    readonly HashSet<string> missingOg = new(StringComparer.Ordinal);
    readonly Dictionary<string, Served> oldHost = new(StringComparer.Ordinal);
    volatile Rendered pages = new([], []);

    /// <summary>描いたもの。Pages はパス → 中身、Archive は (言語, 絞り込み) → 中身</summary>
    sealed record Rendered(Dictionary<string, Served> Pages, Dictionary<(Lang, string, string), Served> Archive);

    BlogSite(Assets assets, Posts posts, Live live, CorpSite corp, string? previewToken, string webRoot, CommentStore? comments, CommentOptions? commentOptions)
    {
        this.comments = comments;
        this.commentOptions = commentOptions;
        threads = Langs.All.SelectMany(posts.Published).ToDictionary(p => p.ThreadKey, StringComparer.Ordinal);
        this.assets = assets;
        this.posts = posts;
        this.live = live;
        this.corp = corp;
        this.previewToken = previewToken;
        var ogDir = Path.Combine(webRoot, "blog", "og");
        if (Directory.Exists(ogDir))
            foreach (var file in Directory.EnumerateFiles(ogDir, "*.png", SearchOption.AllDirectories))
                og["/blog/og/" + Path.GetRelativePath(ogDir, file).Replace('\\', '/')] = new(File.ReadAllBytes(file), "image/png", Cache.Week);
        // OG 画像を置いていない記事 (テスト・手元のビルド) は既定の OG 画像を同じ URL で返す (旧 URL /og/<記事>.png の転送先が 404 にならないように)
        var fallback = Path.Combine(webRoot, "static", "images", "og.png");
        if (File.Exists(fallback))
        {
            var bytes = File.ReadAllBytes(fallback);
            foreach (var p in Langs.All.SelectMany(posts.Published))
            {
                var ogPath = p.Lang == Lang.En ? $"/blog/og/en/{p.Slug}.png" : $"/blog/og/{p.Slug}.png";
                if (og.TryAdd(ogPath, new(bytes, "image/png", Cache.Week))) missingOg.Add(ogPath);
            }
        }

        oldHost["/robots.txt"] = new(Encoding.UTF8.GetBytes($"User-agent: *\nAllow: /\n\nSitemap: https://{Legacy.OldHost}/sitemap-index.xml\n"), "text/plain; charset=utf-8", Cache.Revalidate);
        oldHost["/sitemap-index.xml"] = new(Encoding.UTF8.GetBytes(Sitemap.Index("https://" + Legacy.OldHost)), "application/xml", Cache.Revalidate);
        var oldUrls = Langs.All.SelectMany(lang => new[] { "/", "/about/", "/archive/" }.Concat(Legacy.OldSlugs.Select(s => $"/posts/{s}/")).Select(p => $"https://{Legacy.OldHost}{Langs.LocaleUrl(p, lang)}"));
        oldHost["/sitemap-0.xml"] = new(Encoding.UTF8.GetBytes(Sitemap.Plain(oldUrls)), "application/xml", Cache.Revalidate);
    }

    /// <summary>記事を読んで全部描く (コードの色の CSS も assets に足す)</summary>
    public static async Task<BlogSite> Create(Assets assets, Posts posts, Highlighter highlighter, Live live, CorpSite corp, string? previewToken, string webRoot,
        CommentStore? comments = null, CommentOptions? commentOptions = null)
    {
        assets.Add("blog-code.css", Encoding.UTF8.GetBytes(highlighter.Css()));
        var site = new BlogSite(assets, posts, live, corp, previewToken, webRoot, comments, commentOptions);
        site.pages = await site.RenderAll();
        return site;
    }

    /// <summary>サイトマップに載せるブログのページ (corp のサイトマップに足す)</summary>
    public static IEnumerable<SitemapEntry> SitemapEntries(Posts posts)
    {
        var last = posts.All.Where(p => !p.Draft).Select(p => p.LastModified).DefaultIfEmpty().Max();
        yield return new("/blog/", Langs.All, last);
        yield return new("/blog/archive/", Langs.All, last);
        yield return new("/blog/about/", Langs.All);
        foreach (var ja in posts.Published(Lang.Ja))
            yield return new($"/blog/{ja.Slug}/", posts.Find(ja.Slug, Lang.En) is { Draft: false } ? Langs.All : [Lang.Ja], ja.LastModified);
    }

    /// <summary>GitHub カードの数字を 1 時間ごとに取り直し、変わったら描き直す。止めるまで回る</summary>
    public async Task Refresh(CancellationToken ct)
    {
        var repos = posts.All.SelectMany(p => p.Body.Repos).Distinct(StringComparer.Ordinal).ToList();
        if (repos.Count == 0) return;
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try
                {
                    if (await live.RefreshRepos(repos, ct)) await Rerender();
                }
                catch (Exception e) when (!ct.IsCancellationRequested)
                {
                    // 思わぬ値などで止まらないよう、ログに出して次の回へ (前の値のまま)
                    live.Logger.LogError(e, "ブログの取り直しに失敗した");
                }
            } while (await timer.WaitForNextTickAsync(ct));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 止めるとき
        }
    }

    /// <summary>
    /// コメントが変わった (書いた・直した・消した・承認した・いいね)。裏で全部を描き直す (記事のコメント欄と、一覧・アーカイブの数)。
    /// 描き直しの間に来たものはまとめてもう 1 回。返す Task は描き終えたら終わる (テストが待つ)
    /// </summary>
    public Task CommentsChanged()
    {
        Interlocked.Exchange(ref dirty, 1);
        return Task.Run(async () =>
        {
            await renderLock.WaitAsync();
            try
            {
                if (Interlocked.Exchange(ref dirty, 0) == 1) pages = await RenderAllLocked();
            }
            catch (Exception e)
            {
                live.Logger.LogError(e, "コメントの描き直しに失敗した");
            }
            finally
            {
                renderLock.Release();
            }
        });
    }

    /// <summary>コメントを書ける記事のスレッド (下書きは無い)</summary>
    public CommentThread? FindThread(string key) =>
        threads.TryGetValue(key, out var p) ? new CommentThread(p.ThreadKey, p.Title, Site.Origin + p.Path) : null;

    async Task Rerender()
    {
        await renderLock.WaitAsync();
        try
        {
            pages = await RenderAllLocked();
        }
        finally
        {
            renderLock.Release();
        }
    }

    async Task<Rendered> RenderAll()
    {
        await renderLock.WaitAsync();
        try
        {
            return await RenderAllLocked();
        }
        finally
        {
            renderLock.Release();
        }
    }

    async Task<Rendered> RenderAllLocked()
    {
        counts = comments?.Counts([.. threads.Keys]) ?? new(StringComparer.Ordinal);
        var result = new Rendered(new(StringComparer.Ordinal), []);
        foreach (var lang in Langs.All)
        {
            var t = BlogText.Of(lang);
            var cards = posts.Published(lang).Select(Card).ToList();
            result.Pages[Langs.LocaleUrl("/blog/", lang)] = Served.Html(await Render(BlogList.Create(new(Page(lang, "/blog/"), t, cards))));
            result.Pages[Langs.LocaleUrl("/blog/about/", lang)] = Served.Html(await Render(BlogAbout.Create(new(Page(lang, "/blog/about/"), t, posts.Abouts[lang]))));

            var tags = Count(cards.SelectMany(c => c.Post.Tags));
            var categories = Count(cards.Where(c => c.Post.Category is not null).Select(c => c.Post.Category!));
            var archive = Page(lang, "/blog/archive/");
            result.Pages[archive.Path] = Served.Html(await Render(BlogArchive.Create(new(archive, t, cards, tags, categories, null))));
            foreach (var (name, _) in tags)
                result.Archive[(lang, "tag", name)] = Served.Html(await Render(BlogArchive.Create(new(archive, t, cards.Where(c => c.Post.Tags.Contains(name)).ToList(), tags, categories, ("tag", name)))));
            foreach (var (name, _) in categories)
                result.Archive[(lang, "category", name)] = Served.Html(await Render(BlogArchive.Create(new(archive, t, cards.Where(c => c.Post.Category == name).ToList(), tags, categories, ("category", name)))));

            var feed = new List<(Post, string)>();
            foreach (var post in posts.Published(lang))
            {
                var html = Body(post);
                result.Pages[post.Path] = Served.Html(await Render(BlogPost.Create(Model(post, html, preview: false))));
                feed.Add((post, html));
            }
            result.Pages[Langs.LocaleUrl("/blog/rss.xml", lang)] = new(Encoding.UTF8.GetBytes(Feed.Rss(Site.Origin, lang, $"{Site.Name} {t.Name}", t.Subtitle, feed)),
                "application/rss+xml; charset=utf-8", Cache.Revalidate);
        }
        return result;
    }

    static List<(string Name, int Count)> Count(IEnumerable<string> names) =>
        names.GroupBy(n => n, StringComparer.Ordinal).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();

    Card Card(Post p) => new(p, comments is not null && counts.TryGetValue(p.ThreadKey, out var n) ? (int)n : null);

    CorpPage Page(Lang lang, string basePath) => new(lang, Langs.LocaleUrl(basePath, lang), assets);

    string Body(Post post) => GitHubCards.Fill(post.Body.Html, live.Repos, post.Body.Repos);

    PostModel Model(Post post, string html, bool preview)
    {
        var (newer, older) = posts.Neighbors(post);
        var other = posts.Find(post.Slug, post.Lang == Lang.En ? Lang.Ja : Lang.En);
        var ogPath = post.Lang == Lang.En ? $"/blog/og/en/{post.Slug}.png" : $"/blog/og/{post.Slug}.png";
        var page = Page(post.Lang, $"/blog/{post.Slug}/");
        // 下書きのプレビューにはコメント欄を出さない (スレッドは公開してから)
        var section = preview || comments is null || commentOptions is null ? null
            : new CommentsModel(page, CommentText.Of(post.Lang), post.ThreadKey, comments.ListPage(post.ThreadKey, Sort.Newest, 50, 0, Viewer.Public), commentOptions);
        return new(page, BlogText.Of(post.Lang), post, html, posts.Related(post), newer, older,
            posts.Outdated(post), other is { Draft: false }, og.ContainsKey(ogPath) && !missingOg.Contains(ogPath) ? ogPath : Site.OgImage, preview, section);
    }

    /// <summary>doany.io のリクエスト。ブログのもの (と旧パス) でなければ false (corp が受ける)</summary>
    public async Task<bool> Handle(HttpContext http)
    {
        var req = http.Request;
        if (!HttpMethods.IsGet(req.Method) && !HttpMethods.IsHead(req.Method)) return false;
        var path = req.Path.Value ?? "/";
        var lang = Langs.FromPath(path);
        var basePath = Langs.StripLang(path);
        var query = req.QueryString.Value is { Length: > 1 } q ? q : "";
        var current = pages;

        if (basePath == "/blog" || basePath.StartsWith("/blog/", StringComparison.Ordinal))
        {
            if (basePath == "/blog/archive/" && Filter(req) is { } filter && current.Archive.TryGetValue((lang, filter.Kind, filter.Value), out var filtered))
            {
                await filtered.Write(http);
                return true;
            }
            if (current.Pages.TryGetValue(path, out var page) || (lang == Lang.Ja && og.TryGetValue(path, out page)))
            {
                await page.Write(http);
                return true;
            }
            if (basePath == "/blog/search/")
            {
                await Search(http, lang);
                return true;
            }
            var slug = basePath.Split('/', StringSplitOptions.RemoveEmptyEntries) is ["blog", var s] ? s : null;
            if (slug is not null && path.EndsWith('/') && req.Query["preview"] is [{ } token] && previewToken is { Length: > 0 }
                && CryptographicEquals(token, previewToken) && posts.Find(slug, lang) is { Draft: true } draft)
            {
                var model = Model(draft, Body(draft), preview: true);
                await Served.Html(await Render(BlogPost.Create(model)), "private, no-store").Write(http);
                return true;
            }
            if (slug is not null && Legacy.Gone.Contains(slug))
            {
                http.Response.StatusCode = 410;
                await corp.NotFound(http, lang, gone: true);
                return true;
            }
            if (!path.EndsWith('/') && (current.Pages.ContainsKey(path + "/") || basePath == "/blog/search"))
            {
                Redirect(http, req.Path.ToUriComponent() + "/" + query);
                return true;
            }
        }
        return await Old(http, oldHost: false, req.Path.ToUriComponent(), query, lang);
    }

    /// <summary>b.doany.io のリクエスト。転送・410・robots.txt・旧 URL のサイトマップだけを返し、ほかは 404</summary>
    public async Task HandleOld(HttpContext http)
    {
        var req = http.Request;
        var path = req.Path.Value ?? "/";
        if (!HttpMethods.IsGet(req.Method) && !HttpMethods.IsHead(req.Method))
        {
            http.Response.StatusCode = 405;
            http.Response.Headers.Allow = "GET, HEAD";
            return;
        }
        if (oldHost.TryGetValue(path, out var file))
        {
            await file.Write(http);
            return;
        }
        var query = req.QueryString.Value is { Length: > 1 } q ? q : "";
        if (await Old(http, oldHost: true, req.Path.ToUriComponent(), query, Langs.FromPath(path))) return;
        http.Response.StatusCode = 404;
        await corp.NotFound(http, Langs.FromPath(path), gone: false, oldHost: true);
    }

    async Task<bool> Old(HttpContext http, bool oldHost, string path, string query, Lang lang)
    {
        if (Legacy.Resolve(oldHost, path, query, (slug, l) => posts.Find(slug, l) is { Draft: false }) is not { } r) return false;
        if (r.Gone)
        {
            http.Response.StatusCode = 410;
            await corp.NotFound(http, lang, gone: true, oldHost);
        }
        else Redirect(http, r.Location!);
        return true;
    }

    async Task Search(HttpContext http, Lang lang)
    {
        var q = ((string?)http.Request.Query["q"] ?? "").Trim();
        if (q.Length > Blog.Search.MaxQuery) q = q[..Blog.Search.MaxQuery];
        var terms = Blog.Search.Terms(q);
        var hits = terms.Count == 0 ? null : Blog.Search.Find(posts.Published(lang), terms);
        await Served.Html(await Render(BlogSearch.Create(new(Page(lang, "/blog/search/"), BlogText.Of(lang), q, hits))), "private, no-cache").Write(http);
    }

    static (string Kind, string Value)? Filter(HttpRequest req) =>
        req.Query["tag"] is [{ } tag] ? ("tag", tag) : req.Query["category"] is [{ } c] ? ("category", c) : null;

    static bool CryptographicEquals(string a, string b) =>
        System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    static void Redirect(HttpContext http, string location)
    {
        http.Response.StatusCode = 301;
        http.Response.Headers.Location = location;
        http.Response.Headers.CacheControl = RedirectCache;
    }

    static async Task<string> Render(RazorSlice slice)
    {
        var sb = new StringBuilder();
        await slice.RenderAsync(sb, App.Html);
        return sb.ToString();
    }

    /// <summary>記事のライセンス (記事の下の 1 行と JSON-LD)</summary>
    public const string LicenseUrl = "https://creativecommons.org/licenses/by-nc-sa/4.0/";

    /// <summary>JSON-LD (記事は BlogPosting)。日本語はそのまま書く</summary>
    public static string JsonLd(PostModel m)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            var p = m.Post;
            w.WriteStartObject();
            w.WriteString("@context", "https://schema.org");
            w.WriteString("@type", "BlogPosting");
            w.WriteString("headline", p.Title);
            w.WriteString("description", p.Summary);
            w.WriteString("inLanguage", p.Lang.Code());
            w.WriteString("datePublished", p.Published.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            w.WriteString("dateModified", p.LastModified.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            w.WriteString("mainEntityOfPage", Site.Origin + p.Path);
            w.WriteString("image", Site.Origin + m.OgImage);
            w.WriteStartObject("author");
            w.WriteString("@type", "Person");
            w.WriteString("name", m.T.Author);
            w.WriteString("url", Site.Origin + Langs.LocaleUrl("/blog/about/", p.Lang));
            w.WriteEndObject();
            w.WriteString("license", LicenseUrl);
            if (p.Tags.Length > 0)
            {
                w.WriteStartArray("keywords");
                foreach (var tag in p.Tags) w.WriteStringValue(tag);
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        // </script> で head が切れないように < だけ逃がす
        return Encoding.UTF8.GetString(buffer.ToArray()).Replace("<", "\\u003c", StringComparison.Ordinal);
    }
}
