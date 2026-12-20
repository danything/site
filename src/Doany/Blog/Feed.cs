using System.Globalization;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace Doany.Blog;

/// <summary>
/// RSS 2.0 (/blog/rss.xml・/en/blog/rss.xml)。本文は記事ページと同じ HTML を全部入れ、
/// "/…" の src・href は絶対 URL に、画像の縮めた版 (srcset・sizes) と script・style は外す。
/// guid は b.doany.io のころの URL のまま (<see cref="Post.Guid"/>)
/// </summary>
public static partial class Feed
{
    [GeneratedRegex(@"<(script|style)\b[\s\S]*?</\1\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex Drop();

    [GeneratedRegex(@" (?:srcset|sizes)=""[^""]*""")]
    private static partial Regex SrcSet();

    [GeneratedRegex(@" (src|href)=""(/[^/""][^""]*|/)""")]
    private static partial Regex Relative();

    [GeneratedRegex(@"[\x00-\x08\x0B\x0C\x0E-\x1F\x7F-\x9F\uFDD0-\uFDEF\uFFFE\uFFFF]")]
    private static partial Regex Invalid();

    public static string Html(string html, string origin) =>
        Invalid().Replace(Relative().Replace(SrcSet().Replace(Drop().Replace(html, ""), ""), m => $" {m.Groups[1].Value}=\"{origin}{m.Groups[2].Value}\""), "");

    public static string Rss(string origin, Lang lang, string title, string description, IEnumerable<(Post Post, string Html)> items)
    {
        var sb = new StringBuilder("""<?xml version="1.0" encoding="UTF-8"?><rss version="2.0" xmlns:content="http://purl.org/rss/1.0/modules/content/" xmlns:atom="http://www.w3.org/2005/Atom"><channel>""");
        sb.Append("<title>").Append(SecurityElement.Escape(title)).Append("</title><description>").Append(SecurityElement.Escape(description))
            .Append("</description><link>").Append(origin).Append(Langs.LocaleUrl("/blog/", lang)).Append("</link>")
            .Append("<atom:link href=\"").Append(origin).Append(Langs.LocaleUrl("/blog/rss.xml", lang)).Append("\" rel=\"self\" type=\"application/rss+xml\"/>")
            .Append("<language>").Append(lang.Code()).Append("</language>");
        foreach (var (post, html) in items)
        {
            sb.Append("<item><title>").Append(SecurityElement.Escape(post.Title)).Append("</title><link>").Append(origin).Append(post.Path)
                .Append("</link><guid isPermaLink=\"false\">").Append(post.Guid).Append("</guid><description>").Append(SecurityElement.Escape(post.Description))
                .Append("</description><pubDate>").Append(post.Published.ToDateTime(TimeOnly.MinValue).ToString("ddd, dd MMM yyyy HH:mm:ss 'GMT'", CultureInfo.InvariantCulture))
                .Append("</pubDate><content:encoded>").Append(SecurityElement.Escape(Html(html, origin))).Append("</content:encoded></item>");
        }
        return sb.Append("</channel></rss>").ToString();
    }
}
