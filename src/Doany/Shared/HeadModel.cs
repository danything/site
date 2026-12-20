namespace Doany;

/// <summary>
/// どのページでも同じ &lt;head&gt; の中身 (Pages/Head.cshtml)。題・説明・正規の URL・言語ごとの URL (hreflang)・OGP・明暗のスクリプト・アイコン
/// </summary>
/// <param name="Origin">https://doany.io のような、サイトのオリジン</param>
/// <param name="Path">ページのパス (言語の部分も含む)</param>
/// <param name="SpeculationRules">先読みの決まり (JSON)</param>
/// <param name="JsonLd">検索エンジン向けの情報 (JSON)。無ければ出さない</param>
/// <param name="Langs">このページがある言語 (hreflang)。無ければ全部</param>
/// <param name="OgType">website か article</param>
/// <param name="Feed">RSS のパス (自動検出)。無ければ出さない</param>
public sealed record HeadModel(Lang Lang, string Origin, string Path, string SiteName, string Title, string Description, bool NoIndex,
    string OgImage, string SpeculationRules, string? JsonLd, IReadOnlyList<Lang>? Langs = null, string OgType = "website", string? Feed = null)
{
    public string Canonical => Origin + Path;

    public IReadOnlyList<Lang> Available => Langs ?? Doany.Langs.All;

    public string Alternate(Lang lang) => Origin + Doany.Langs.LocaleUrl(Doany.Langs.StripLang(Path), lang);
}
