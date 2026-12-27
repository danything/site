using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Doany.Tests;

/// <summary>ブログ (/blog/) と旧 URL の転送 (docs/blog.md)。記事はリポジトリの blog/ を読む</summary>
public sealed partial class AppTests
{
    const string OldHost = "b.doany.io";

    /// <summary>旧 URL の一覧: b.doany.io のサイトマップ (2026-12) と Caddyfile の転送・410、doany.io の旧パス</summary>
    static readonly string[] OldUrls =
    [
        "/", "/2/", "/about/", "/archive/", "/en/", "/en/2/", "/en/about/", "/en/archive/",
        .. new[] { "audi-coding", "guiubuntunet", "hlsrate", "mstripe", "ntg-ssd", "number", "oss-transfer", "rdsecsdump", "renewal", "svelte-bun-sqlite", "truck" }
            .SelectMany(s => new[] { $"/posts/{s}/", $"/en/posts/{s}/", $"/posts/{s}", $"/blog/{s}", $"/og/{s}.png", $"/og/en/{s}.png" }),
        "/rss.xml", "/en/rss.xml", "/feed.xml", "/posts/hello/", "/posts/hello", "/blog/hello", "/projects", "/projects/", "/tags", "/tags/", "/tags/Astro", "/tags/%E8%BB%8A", "/blog/archive", "/en/blog/about", "/static/images/x-card.png", "/static/images/avatar.jpg",
        "/blog", "/blog/", "/blog/page/2", "/posts/wpdevenv/", "/en/posts/wpdevenv/", "/blog/wpdevenv", "/archive/?tag=Astro", "/posts/renewal/?utm_source=x",
    ];

    Task<HttpResponseMessage> GetOld(HttpClient http, string path) => Get(http, path, ("Host", OldHost));

    /// <summary>転送先 (https://doany.io/...) を手元のアプリで開く</summary>
    async Task<HttpResponseMessage> Follow(HttpClient http, Uri location)
    {
        Assert.AreEqual("https://doany.io", location.GetLeftPart(UriPartial.Authority));
        return await Get(http, location.PathAndQuery);
    }

    [TestMethod]
    public async Task 旧ブログのURLは1回の転送で200か410に着く()
    {
        using var http = await Start();
        foreach (var url in OldUrls)
        {
            using var res = await GetOld(http, url);
            if (res.StatusCode == HttpStatusCode.Gone) continue;
            Assert.AreEqual(HttpStatusCode.MovedPermanently, res.StatusCode, url);
            var location = res.Headers.Location!;
            Assert.Contains("from=b", location.Query, url);
            using var next = await Follow(http, location);
            Assert.IsTrue(next.StatusCode is HttpStatusCode.OK or HttpStatusCode.Gone, $"{url} → {location} → {(int)next.StatusCode}");
        }
    }

    [TestMethod]
    [DataRow("/", "https://doany.io/blog/?from=b")]
    [DataRow("/en/2/", "https://doany.io/en/blog/?from=b")]
    [DataRow("/posts/renewal", "https://doany.io/blog/blog-on-dotnet/?from=b")]
    [DataRow("/posts/truck", "https://doany.io/blog/truck/?from=b")]
    [DataRow("/en/posts/hello/", "https://doany.io/en/blog/blog-on-dotnet/?from=b")]
    [DataRow("/en/posts/renewal/?utm=x", "https://doany.io/en/blog/blog-on-dotnet/?utm=x&from=b")]
    [DataRow("/tags/Astro", "https://doany.io/blog/archive/?tag=Astro&from=b")]
    [DataRow("/og/en/renewal.png", "https://doany.io/blog/og/en/blog-on-dotnet.png?from=b")]
    [DataRow("/og/truck.png", "https://doany.io/blog/og/truck.png?from=b")]
    [DataRow("/tags/%E8%BB%8A", "https://doany.io/blog/archive/?tag=%E8%BB%8A&from=b")]
    [DataRow("/blog/renewal/", "https://doany.io/blog/blog-on-dotnet/?from=b")]
    [DataRow("/posts/svelte-bun-sqlite/", "https://doany.io/blog/dotnet-aot-sqlite/?from=b")]
    [DataRow("/og/svelte-bun-sqlite.png", "https://doany.io/blog/og/dotnet-aot-sqlite.png?from=b")]
    [DataRow("/blog/archive", "https://doany.io/blog/archive/?from=b")]
    [DataRow("/tags/a%26b", "https://doany.io/blog/archive/?tag=a%26b&from=b")]
    [DataRow("/static/images/og.png", "https://doany.io/static/images/og.png?from=b")]
    public async Task 旧ブログの転送先(string path, string location)
    {
        using var http = await Start();
        using var res = await GetOld(http, path);
        Assert.AreEqual(HttpStatusCode.MovedPermanently, res.StatusCode);
        Assert.AreEqual(location, res.Headers.Location!.OriginalString);
    }

    [TestMethod]
    [DataRow("/posts/renewal/?utm=x", "https://doany.io/blog/blog-on-dotnet/?utm=x")]
    [DataRow("/blog/renewal/", "https://doany.io/blog/blog-on-dotnet/")]
    [DataRow("/en/blog/renewal/", "https://doany.io/en/blog/blog-on-dotnet/")]
    [DataRow("/blog/svelte-bun-sqlite/", "https://doany.io/blog/dotnet-aot-sqlite/")]
    [DataRow("/en/blog/svelte-bun-sqlite/", "https://doany.io/en/blog/dotnet-aot-sqlite/")]
    [DataRow("/en/posts/truck/", "https://doany.io/en/blog/truck/")]
    [DataRow("/about/", "https://doany.io/profile/")]
    [DataRow("/blog/about/", "https://doany.io/profile/")]
    [DataRow("/en/blog/about/?x=1", "https://doany.io/en/profile/?x=1")]
    [DataRow("/blog/truck", "/blog/truck/")]
    [DataRow("/2/", "https://doany.io/blog/")]
    [DataRow("/blog/search", "/blog/search/")]
    public async Task 旧パスはdoanyioでも1回で着く(string path, string location)
    {
        using var http = await Start();
        using var res = await Get(http, path);
        Assert.AreEqual(HttpStatusCode.MovedPermanently, res.StatusCode);
        Assert.AreEqual(location, res.Headers.Location!.OriginalString);
        using var next = await Get(http, new Uri(new Uri("https://doany.io"), location).PathAndQuery);
        Assert.AreEqual(HttpStatusCode.OK, next.StatusCode);
    }

    [TestMethod]
    public async Task 折りたたみの後の行番号は続きから()
    {
        using var http = await Start();
        using var res = await Get(http, "/blog/audi-coding/");
        var html = await Text(res);
        Assert.Contains("<details class=\"code-fold\"><summary>11 行を折りたたみ</summary><pre tabindex=\"0\" style=\"counter-set:line 5\">", html);
        Assert.Contains("</details><pre tabindex=\"0\" style=\"counter-set:line 16\">", html);
    }

    [TestMethod]
    public async Task 消した記事は410で知らないパスは404()
    {
        using var http = await Start();
        using var gone = await Get(http, "/blog/wpdevenv/");
        Assert.AreEqual(HttpStatusCode.Gone, gone.StatusCode);
        Assert.Contains("noindex", await Text(gone));
        using var missing = await Get(http, "/%E3%81%82/");
        Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
        using var old = await GetOld(http, "/nope/");
        Assert.AreEqual(HttpStatusCode.NotFound, old.StatusCode);
        var oldHtml = await Text(old);
        Assert.Contains("href=\"https://doany.io/assets/", oldHtml);
        Assert.Contains("href=\"#main-404\"", oldHtml);
        Assert.DoesNotContain("<script", oldHtml);
        Assert.Contains("<script", await Text(missing));
        Assert.Contains("href=\"/en/\" hreflang=\"en\"", await Text(missing));
        using var oldGone = await GetOld(http, "/posts/wpdevenv/");
        Assert.AreEqual(HttpStatusCode.Gone, oldGone.StatusCode);
        Assert.Contains("href=\"https://doany.io/assets/", await Text(oldGone));
    }

    [TestMethod]
    public async Task 旧ホストはrobotsと旧URLのサイトマップを返す()
    {
        using var http = await Start();
        using var robots = await GetOld(http, "/robots.txt");
        Assert.AreEqual("User-agent: *\nAllow: /\n\nSitemap: https://b.doany.io/sitemap-index.xml\n", await Text(robots));
        using var sitemap = await GetOld(http, "/sitemap-0.xml");
        var xml = await Text(sitemap);
        Assert.Contains("<loc>https://b.doany.io/posts/renewal/</loc>", xml);
        Assert.Contains("<loc>https://b.doany.io/en/posts/renewal/</loc>", xml);
        using var index = await GetOld(http, "/sitemap-index.xml");
        Assert.Contains("https://b.doany.io/sitemap-0.xml", await Text(index));
    }

    [TestMethod]
    public async Task 一覧と記事()
    {
        using var http = await Start();
        var list = await Text(await Get(http, "/blog/"));
        Assert.Contains("href=\"/blog/blog-on-dotnet/\"", list);
        Assert.Contains("application/rss+xml", list);
        var post = await Text(await Get(http, "/blog/blog-on-dotnet/"));
        Assert.Contains("<link rel=\"canonical\" href=\"https://doany.io/blog/blog-on-dotnet/\"", post);
        Assert.Contains("hreflang=\"en\" href=\"https://doany.io/en/blog/blog-on-dotnet/\"", post);
        Assert.Contains("\"@type\":\"BlogPosting\"", post);
        // コメントは COMMENTS_DB があるときだけ (Comments/CommentApiTests)
        Assert.DoesNotContain("id=\"yosegaki\"", post);
        Assert.Contains("class=\"code", post);
        Assert.Contains("class=\"toc\"", post);
        var en = await Text(await Get(http, "/en/blog/blog-on-dotnet/"));
        Assert.Contains("hreflang=\"ja\"", en);
        // 記事の下は シェア (とライセンスの 1 行) → 書き手 (Ko-fi 付き。狭い画面用)。広い画面用の書き手は目次の下。題・URL・日付を並べ直したカードは置かない
        foreach (var (html, note) in new[] { (post, "この記事は <a"), (en, "This post is licensed under <a") })
        {
            var foot = html[html.IndexOf("<footer class=\"post-foot\">", StringComparison.Ordinal)..];
            Assert.Contains("class=\"share\"", foot);
            Assert.IsLessThan(foot.IndexOf("class=\"author\"", StringComparison.Ordinal), foot.IndexOf("class=\"share\"", StringComparison.Ordinal));
            var side = html[html.IndexOf("class=\"post-side\"", StringComparison.Ordinal)..html.IndexOf("class=\"prose\"", StringComparison.Ordinal)];
            Assert.Contains("class=\"toc\"", side);
            Assert.IsLessThan(side.IndexOf("class=\"author\"", StringComparison.Ordinal), side.IndexOf("class=\"toc\"", StringComparison.Ordinal));
            foreach (var part in new[] { side, foot }) Assert.Contains("https://ko-fi.com/", part);
            // 印は全部スプライトにある
            var sprite = await Text(await Get(http, Regex.Match(html, "href=\"(/assets/img/icons[^\"#]+)#").Groups[1].Value));
            foreach (Match m in Regex.Matches(html, "/assets/img/icons[^\"#]+#([^\"]+)\"")) Assert.Contains($"id=\"{m.Groups[1].Value}\"", sprite);
            Assert.Contains(note, foot);
            Assert.Contains("rel=\"license\"", foot);
            Assert.DoesNotContain("license-title", foot);
        }
        Assert.Contains("\"license\":\"https://creativecommons.org/licenses/by-nc-sa/4.0/\"", post);
    }

    [TestMethod]
    [DataRow("/blog/truck/")]
    [DataRow("/en/blog/truck/")]
    public async Task 関連記事に前後の記事は出さない(string path)
    {
        using var http = await Start();
        var html = await Text(await Get(http, path));
        var related = Regex.Match(html, "<section class=\"related\".*?</section>", RegexOptions.Singleline).Value;
        var neighbors = Regex.Matches(html, "class=\"(?:newer|older)\" href=\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
        Assert.IsNotEmpty(neighbors);
        foreach (var n in neighbors) Assert.DoesNotContain($"href=\"{n}\"", related, n);
    }

    [TestMethod]
    public async Task アーカイブはタグとカテゴリで絞る()
    {
        using var http = await Start();
        var all = await Text(await Get(http, "/blog/archive/"));
        var tag = Regex.Match(all, "\\?tag=([^\"]+)\"").Groups[1].Value;
        Assert.IsNotEmpty(tag);
        using var res = await Get(http, "/blog/archive/?tag=" + tag);
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode);
        var filtered = await Text(res);
        Assert.IsLessThan(Regex.Count(all, "<li><time"), Regex.Count(filtered, "<li><time") + 1);
        Assert.Contains("aria-current=\"page\">#", filtered);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("/en")]
    public async Task 画像のある記事はheroと一覧のサムネイル(string lang)
    {
        using var http = await Start();
        var post = await Text(await Get(http, $"{lang}/blog/truck/"));
        var hero = Regex.Match(post, "<div class=\"post-hero\">\\s*<img ([^>]+)>\\s*<h1>", RegexOptions.Singleline);
        Assert.IsTrue(hero.Success, "hero が無い");
        foreach (var a in new[] { "fetchpriority=\"high\"", "decoding=\"async\"", "width=\"", "height=\"", "srcset=\"/static/images/blog/br90-400w.webp 400w" })
            Assert.Contains(a, hero.Groups[1].Value);
        Assert.DoesNotContain("post-hero", await Text(await Get(http, $"{lang}/blog/dotnet-aot-sqlite/")));

        var list = await Text(await Get(http, $"{lang}/blog/"));
        var thumbs = Regex.Matches(list, "<img class=\"post-thumb\" ([^>]+)>");
        Assert.HasCount(1, thumbs);
        Assert.Contains("src=\"/static/images/blog/br90.webp\"", thumbs[0].Value);
        Assert.Contains("loading=\"lazy\"", thumbs[0].Value);
        Assert.Contains("alt=\"\"", thumbs[0].Value);
        Assert.DoesNotContain("/blog/og/", list);
    }

    [TestMethod]
    public async Task 検索はサーバーで探す()
    {
        using var http = await Start();
        using var res = await Get(http, "/blog/search/?q=SvelteKit");
        Assert.AreEqual(HttpStatusCode.OK, res.StatusCode);
        var html = await Text(res);
        Assert.Contains("noindex", html);
        Assert.Contains("<mark>", html);
        Assert.Contains("href=\"/blog/dotnet-aot-sqlite/\"", html);
        var none = await Text(await Get(http, "/blog/search/?q=zzzzzzzz"));
        Assert.DoesNotContain("class=\"post-card\"", none);
    }

    [TestMethod]
    public async Task RSSとサイトマップ()
    {
        using var http = await Start();
        var rss = XDocument.Parse(await Text(await Get(http, "/blog/rss.xml")));
        var items = rss.Descendants("item").ToList();
        Assert.IsNotEmpty(items);
        var guid = items.Select(i => i.Element("guid")!).Single(g => g.Value == "https://b.doany.io/posts/dotnet-aot-sqlite/");
        Assert.AreEqual("false", guid.Attribute("isPermaLink")!.Value);
        Assert.Contains("https://doany.io/blog/dotnet-aot-sqlite/", items.Select(i => i.Element("link")!.Value));
        var en = XDocument.Parse(await Text(await Get(http, "/en/blog/rss.xml")));
        Assert.Contains("https://doany.io/en/blog/dotnet-aot-sqlite/", en.Descendants("link").Select(l => l.Value));
        var sitemap = await Text(await Get(http, "/sitemap-0.xml"));
        Assert.Contains("<loc>https://doany.io/blog/dotnet-aot-sqlite/</loc>", sitemap);
        Assert.Contains("<loc>https://doany.io/blog/</loc>", sitemap);
        Assert.Contains("<lastmod>", sitemap);
    }

    [TestMethod]
    public async Task 同じものはETagで304()
    {
        using var http = await Start();
        using var first = await Get(http, "/blog/dotnet-aot-sqlite/");
        var etag = first.Headers.ETag!.ToString();
        using var second = await Get(http, "/blog/dotnet-aot-sqlite/", ("If-None-Match", etag));
        Assert.AreEqual(HttpStatusCode.NotModified, second.StatusCode);
    }
}
