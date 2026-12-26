using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Doany.Corp;

/// <summary>doany.io の &lt;head&gt; (Pages/Head.cshtml に渡すもの)</summary>
public static class CorpHead
{
    /// <summary>
    /// ページの先読みは sutto.js がする。sutto が普通の移動にするリンク (お問い合わせと、言語の違うページ) だけは、
    /// ブラウザの Speculation Rules で HTML を先に取っておく
    /// </summary>
    const string SpeculationRules = """{"prefetch":[{"source":"document","where":{"selector_matches":["[data-no-sutto]","[hreflang]"]},"eagerness":"eager"}]}""";

    public static HeadModel Of(LayoutModel m)
    {
        var p = m.Page;
        var title = m.Title is { } t ? $"{t} | {Site.Name}" : $"{Site.Name} | {p.T.Home.Title}";
        var h = m.Head;
        return new(p.Lang, Site.Origin, p.Path, Site.Name, title, m.Description ?? p.T.SiteDescription, m.NoIndex,
            h?.OgImage ?? Site.OgImage, SpeculationRules, h?.JsonLd ?? (p.BasePath == "/" ? JsonLd(p) : null), h?.Langs, h?.OgType ?? "website", h?.Feed);
    }

    /// <summary>検索エンジン向けの事業者の情報 (トップだけ)。JSON.stringify と同じく日本語はそのまま書く</summary>
    static string JsonLd(CorpPage p)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            var en = p.Lang == Lang.En;
            w.WriteStartObject();
            w.WriteString("@context", "https://schema.org");
            w.WriteString("@type", "Organization");
            w.WriteString("name", Site.Name);
            w.WriteString("url", Site.Origin + p.L("/"));
            w.WriteString("logo", Site.Origin + "/static/favicons/apple-touch-icon.png");
            w.WriteString("email", Site.Email);
            w.WriteString("foundingDate", Site.FoundingDate);
            w.WriteStartObject("founder");
            w.WriteString("@type", "Person");
            w.WriteString("name", PersonName(p));
            w.WriteString("url", Site.Origin + p.L(Site.Profile));
            w.WriteEndObject();
            w.WriteStartObject("address");
            w.WriteString("@type", "PostalAddress");
            w.WriteString("addressLocality", en ? "Atsugi" : "厚木市");
            w.WriteString("addressRegion", en ? "Kanagawa" : "神奈川県");
            w.WriteString("addressCountry", "JP");
            w.WriteEndObject();
            w.WriteStartArray("sameAs");
            foreach (var s in Site.Social) w.WriteStringValue(s.Url);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Escape(buffer);
    }

    /// <summary>代表のプロフィール (/profile/) の ProfilePage</summary>
    public static string Person(CorpPage p)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("@context", "https://schema.org");
            w.WriteString("@type", "ProfilePage");
            w.WriteStartObject("mainEntity");
            w.WriteString("@type", "Person");
            w.WriteString("name", PersonName(p));
            w.WriteString("url", Site.Origin + p.L(Site.Profile));
            w.WriteString("image", Site.Origin + "/static/images/avatar.webp");
            w.WriteStartArray("sameAs");
            foreach (var s in Site.Social) w.WriteStringValue(s.Url);
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return Escape(buffer);
    }

    /// <summary>代表の名前 (日本語の読みの括弧は除く)</summary>
    static string PersonName(CorpPage p)
    {
        var name = p.T.Company.RepresentativeName;
        return name.IndexOf('（', StringComparison.Ordinal) is var i and >= 0 ? name[..i] : name;
    }

    // UnsafeRelaxedJsonEscaping は < を逃がさないので、</script> で抜けないようにする
    static string Escape(MemoryStream buffer) => Encoding.UTF8.GetString(buffer.ToArray()).Replace("<", "\\u003c", StringComparison.Ordinal);
}
