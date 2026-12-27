using System.Text;
using System.Text.RegularExpressions;
using Doany.Pages.Corp;
using RazorSlices;

namespace Doany.Corp;

/// <summary>
/// doany.io。ページは起動時に言語ごとに一度だけ描いて持ち、ほかに次のことをする
/// <list type="bullet">
/// <item>POST /api/contact: 問い合わせフォーム (Contact.cs)。/api/ の下のほかは JSON の 404</item>
/// <item>GET /: 日本語より英語などを好む人を /en/ へ 302 (Shared/Lang.cs)</item>
/// <item>無くなったページ (/business/) はトップの節へ 301</item>
/// <item>ページのパスに / が無ければ / 付きへ 301 (/contact → /contact/)</item>
/// <item>どれでもないパス: 404 (旧ブログの URL はこの前に Blog/BlogSite.cs が受ける)。
/// 足すページの名前は、旧ブログのパス (/about/・/archive/・/posts/ など。Blog/Legacy.cs) とぶつけないこと</item>
/// </list>
/// GET と HEAD のほかは 405。判定はページと静的なファイルの一覧だけで決め、ファイルシステムには触らない
/// </summary>
public sealed partial class CorpSite
{

    /// <summary>
    /// 無くなったページの移り先。事業内容 (/business/) はトップの節にした。/ で終わる形と終わらない形の両方を受け、クエリは残す。
    /// 移り先の # (節) は、元の URL の # より先に効く (# はサーバーに届かないので、元の # を引き継ぐ形にはできない)
    /// </summary>
    public static readonly Dictionary<string, (string Path, string Hash)> Moved = new()
    {
        ["/business/"] = ("/", "#business"),
        ["/en/business/"] = ("/en/", "#business"),
    };

    /// <summary>言語ごとのページ (言語の部分を除いたパス)。/contact/thanks/ は検索に出さないのでサイトマップに入れない</summary>
    static readonly string[] PagePaths = ["/", "/works/", "/company/", "/profile/", "/privacy/", "/contact/", "/contact/thanks/"];

    readonly Assets assets;
    readonly Contact contact;
    readonly string turnstileSiteKey;
    readonly Dictionary<string, Served> files = new(StringComparer.Ordinal);
    readonly Dictionary<(Lang, bool, bool), Served> missing = [];

    CorpSite(Assets assets, Contact contact, string turnstileSiteKey)
    {
        this.assets = assets;
        this.contact = contact;
        this.turnstileSiteKey = turnstileSiteKey;
    }

    /// <param name="sitemap">ほかの所 (ブログ) のサイトマップの項目</param>
    public static async Task<CorpSite> Create(Assets assets, Contact contact, string turnstileSiteKey, IEnumerable<SitemapEntry>? sitemap = null)
    {
        var site = new CorpSite(assets, contact, turnstileSiteKey);
        foreach (var lang in Langs.All)
            foreach (var path in PagePaths)
            {
                var page = new CorpPage(lang, Langs.LocaleUrl(path, lang), assets);
                site.files[page.Path] = Served.Html(await Render(site.Slice(page)));
            }
        foreach (var lang in Langs.All)
            foreach (var gone in new[] { false, true })
            {
                var html = await Render(Doany.Pages.NotFound.Create(new(new CorpPage(lang, Langs.LocaleUrl("/404/", lang), assets), gone)));
                site.missing[(lang, gone, false)] = Served.Html(html, "no-store");
                site.missing[(lang, gone, true)] = Served.Html(ForOldHost(html), "no-store");
            }
        site.files["/robots.txt"] = new(Encoding.UTF8.GetBytes($"User-agent: *\nAllow: /\nDisallow: /api/\n\nSitemap: {Site.Origin}/sitemap-index.xml"), "text/plain; charset=utf-8", Cache.Revalidate);
        site.files["/sitemap-index.xml"] = new(Encoding.UTF8.GetBytes(Sitemap.Index(Site.Origin)), "application/xml", Cache.Revalidate);
        site.files["/sitemap-0.xml"] = new(Encoding.UTF8.GetBytes(Sitemap.Urls(Site.Origin, PagePaths.Where(p => p != "/contact/thanks/").Select(p => new SitemapEntry(p, Langs.All)).Concat(sitemap ?? []))), "application/xml", Cache.Revalidate);
        return site;
    }

    RazorSlice Slice(CorpPage page) => page.BasePath switch
    {
        "/" => Home.Create(page),
        "/works/" => Works.Create(page),
        "/company/" => Company.Create(page),
        "/profile/" => Profile.Create(page),
        "/privacy/" => Privacy.Create(page),
        "/contact/" => ContactPage.Create(new(page, turnstileSiteKey)),
        _ => Thanks.Create(page),
    };

    static async Task<string> Render(RazorSlice slice)
    {
        var sb = new StringBuilder();
        await slice.RenderAsync(sb, App.Html);
        return sb.ToString();
    }

    /// <summary>パスがページ・ファイルにあるか (ページは /contact/ の形)</summary>
    bool Has(string path) => files.ContainsKey(path) || assets.TryGet(path, out _);

    public async Task Handle(HttpContext http)
    {
        var req = http.Request;
        var res = http.Response;
        var path = req.Path.Value ?? "/";

        if (path == "/api/contact")
        {
            if (!HttpMethods.IsPost(req.Method))
            {
                res.StatusCode = 405;
                res.Headers.Allow = "POST";
                res.ContentType = "application/json; charset=utf-8";
                await res.WriteAsync("""{"ok":false,"error":"method_not_allowed"}""");
                return;
            }
            await contact.Handle(http, async (lang, state, status) =>
            {
                var page = new CorpPage(lang, Langs.LocaleUrl("/contact/", lang), assets);
                res.StatusCode = status;
                await Served.Html(await Render(ContactPage.Create(new(page, turnstileSiteKey, state))), "no-store").Write(http);
            });
            return;
        }
        if (path.StartsWith("/api/", StringComparison.Ordinal))
        {
            res.StatusCode = 404;
            res.ContentType = "application/json; charset=utf-8";
            await res.WriteAsync("""{"ok":false,"error":"not_found"}""");
            return;
        }
        if (!HttpMethods.IsGet(req.Method) && !HttpMethods.IsHead(req.Method))
        {
            res.StatusCode = 405;
            res.Headers.Allow = "GET, HEAD";
            res.ContentType = "text/plain; charset=utf-8";
            await res.WriteAsync("Method Not Allowed\n");
            return;
        }

        // クエリ。"?" だけのときは無いのと同じ (URL の search と同じ)
        var search = req.QueryString.Value is { Length: > 1 } q ? q : "";

        // トップは言語で振り分ける。答えは Cookie と Accept-Language で変わるので Vary を付ける
        // (Referer は付けない。HTML は共有のキャッシュに持たせない (private) ので、ほかの人の答えを使い回すことは無い)
        if (path == "/")
        {
            if (Langs.ShouldRedirectToEnglish(req))
            {
                res.StatusCode = 302;
                res.Headers.Location = "/en/" + search;
                res.Headers.Vary = Langs.TopVary;
                res.Headers.CacheControl = "private, no-cache";
                return;
            }
            await files["/"].Write(http, Langs.TopVary);
            return;
        }

        var key = path.EndsWith('/') ? path : path + "/";
        if (Moved.TryGetValue(key, out var moved))
        {
            // nosemgrep: csharp_endpoint_rule-UnvalidatedRedirect -- 行き先は Moved の固定の表のパス
            Redirect(res, moved.Path + search + moved.Hash);
            return;
        }
        if (path.EndsWith('/') ? files.TryGetValue(path, out var page) : files.TryGetValue(path, out page) || assets.TryGet(path, out page))
        {
            await page.Write(http);
            return;
        }
        if (!path.EndsWith('/') && Has(path + "/"))
        {
            // nosemgrep: csharp_endpoint_rule-UnvalidatedRedirect -- 同じホストの既知のページへ末尾の / を足すだけ (パスは既知のページに限る)
            Redirect(res, req.Path.ToUriComponent() + "/" + search);
            return;
        }
        res.StatusCode = 404;
        await NotFound(http, Langs.FromPath(path), gone: false);
    }

    /// <summary>見つからない (404)・消した (410) のページ。状態のコードは呼ぶ側が置く。起動時に描いておいたものを返す</summary>
    /// <summary>
    /// 旧ブログのホスト (b.doany.io) で返す版。CSS・画像・リンクは doany.io を指し (# のものは残す)、
    /// スクリプト (別のオリジンの module は CORS で読めない) と先読みの決まりは外す
    /// </summary>
    static string ForOldHost(string html)
    {
        html = OldHostScript().Replace(html, "");
        return html.Replace("href=\"/", $"href=\"{Site.Origin}/", StringComparison.Ordinal).Replace("src=\"/", $"src=\"{Site.Origin}/", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"<script\b[^>]*>.*?</script>", RegexOptions.Singleline)]
    private static partial Regex OldHostScript();

    /// <param name="oldHost">b.doany.io で返すか (相対の URL を doany.io に向ける)</param>
    public Task NotFound(HttpContext http, Lang lang, bool gone, bool oldHost = false) => missing[(lang, gone, oldHost)].Write(http);

    static void Redirect(HttpResponse res, string location)
    {
        res.StatusCode = 301;
        res.Headers.Location = location;
    }
}
