using System.Globalization;
using System.Security;
using System.Text;

namespace Doany;

/// <summary>サイトマップに載せるページ 1 つ。BasePath は言語の部分を除いたパス、Langs はそのページがある言語、LastMod は更新日 (無ければ出さない)</summary>
public sealed record SitemapEntry(string BasePath, IReadOnlyList<Lang> Langs, DateOnly? LastMod = null);

/// <summary>
/// サイトマップ (sitemap-index.xml と sitemap-0.xml)。日本語版と英語版 (/en/ を除いて同じパス) が両方あるページには hreflang の対応を付け、
/// 既定 (x-default) は日本語版にする (ページの &lt;head&gt; と同じ)
/// </summary>
public static class Sitemap
{
    const string Head = """<?xml version="1.0" encoding="UTF-8"?>""";

    public static string Index(string origin) =>
        $"""{Head}<sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9"><sitemap><loc>{origin}/sitemap-0.xml</loc></sitemap></sitemapindex>""";

    public static string Urls(string origin, IEnumerable<SitemapEntry> entries)
    {
        var sb = new StringBuilder(Head).Append("""<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">""");
        var pages = entries.SelectMany(e => e.Langs.Select(lang => (Url: Langs.LocaleUrl(e.BasePath, lang), Entry: e))).OrderBy(x => x.Url, StringComparer.Ordinal);
        foreach (var (url, e) in pages)
        {
            sb.Append("<url><loc>").Append(SecurityElement.Escape(origin + url)).Append("</loc>");
            if (e.LastMod is { } d) sb.Append("<lastmod>").Append(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("</lastmod>");
            if (e.Langs.Count > 1)
            {
                foreach (var lang in e.Langs)
                    Link(sb, lang.Code(), origin + Langs.LocaleUrl(e.BasePath, lang));
                Link(sb, "x-default", origin + e.BasePath);
            }
            sb.Append("</url>");
        }
        return sb.Append("</urlset>").ToString();
    }

    /// <summary>旧 URL だけを並べた一覧 (b.doany.io に残す。Google が転送を早く拾うため)</summary>
    public static string Plain(IEnumerable<string> urls)
    {
        var sb = new StringBuilder(Head).Append("""<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">""");
        foreach (var u in urls) sb.Append("<url><loc>").Append(SecurityElement.Escape(u)).Append("</loc></url>");
        return sb.Append("</urlset>").ToString();
    }

    static void Link(StringBuilder sb, string lang, string href) =>
        sb.Append("<xhtml:link rel=\"alternate\" hreflang=\"").Append(lang).Append("\" href=\"").Append(SecurityElement.Escape(href)).Append("\"/>");
}
