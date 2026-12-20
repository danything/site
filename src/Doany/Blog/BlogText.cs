namespace Doany.Blog;

/// <summary>ブログの文言 (日本語・英語)。書き手の情報は今のブログの config.ts と同じ</summary>
public sealed record BlogText
{
    public required string Name { get; init; }
    public required string Subtitle { get; init; }
    public required string Description { get; init; }
    public required string Author { get; init; }
    public required string Posts { get; init; }
    public required string Archive { get; init; }
    public required string About { get; init; }
    public required string Search { get; init; }
    public required string SearchLabel { get; init; }
    public required Func<string, int, string> SearchResult { get; init; }
    public required string SearchEmpty { get; init; }
    public required string Tags { get; init; }
    public required string Categories { get; init; }
    public required string All { get; init; }
    public required Func<int, string> PostCount { get; init; }
    public required Func<int, string> Minutes { get; init; }
    public required Func<int, string> Words { get; init; }
    public required Func<int, string> Comments { get; init; }
    public required string Published { get; init; }
    public required string Updated { get; init; }
    public required string Toc { get; init; }
    public required string Translated { get; init; }
    public required string ReadOriginal { get; init; }
    public required string Outdated { get; init; }
    /// <summary>記事の下のライセンスの 1 行。{link} に CC BY-NC-SA 4.0 のリンクが入る</summary>
    public required string LicenseNote { get; init; }
    public required string Share { get; init; }
    public required string CopyUrl { get; init; }
    public required string Copied { get; init; }
    public required string Kofi { get; init; }
    public required string KofiText { get; init; }
    public required string KofiButton { get; init; }
    public required string Related { get; init; }
    public required string Newer { get; init; }
    public required string Older { get; init; }
    public required string BackToTop { get; init; }
    public required string CopyCode { get; init; }
    public required string Close { get; init; }
    public required string Draft { get; init; }

    public static BlogText Of(Lang lang) => lang == Lang.En ? En : Ja;

    static readonly BlogText Ja = new()
    {
        Name = "ブログ",
        Subtitle = "気ままな備忘録",
        Description = "Linux やネットワーク、Web アプリ開発から、車のコーディングや登録手続きまで、実際に試して分かったことを書き留めている備忘録です。",
        Author = "丸山 竜輝",
        Posts = "記事",
        Archive = "アーカイブ",
        About = "プロフィール",
        Search = "検索",
        SearchLabel = "記事を検索",
        SearchResult = (q, n) => $"「{q}」の検索結果: {n} 件",
        SearchEmpty = "当てはまる記事はありませんでした。",
        Tags = "タグ",
        Categories = "カテゴリ",
        All = "すべて",
        PostCount = n => $"{n} 件の投稿",
        Minutes = n => $"{n} 分",
        Words = n => $"{n} 文字",
        Comments = n => $"コメント {n} 件",
        Published = "公開日",
        Updated = "更新日",
        Toc = "目次",
        Translated = "",
        ReadOriginal = "",
        Outdated = "",
        LicenseNote = "この記事は {link} で公開しています。",
        Share = "シェア",
        CopyUrl = "URL をコピー",
        Copied = "コピーしました",
        Kofi = "応援",
        KofiText = "記事が役に立ったら応援していただけると励みになります。",
        KofiButton = "Ko-fi で支援する",
        Related = "関連する記事",
        Newer = "新しい記事",
        Older = "古い記事",
        BackToTop = "ページの先頭へ",
        CopyCode = "コードをコピー",
        Close = "閉じる",
        Draft = "下書き (公開していません)",
    };

    static readonly BlogText En = Ja with
    {
        Name = "Blog",
        Subtitle = "A casual notebook",
        Description = "Notes on things I've actually tried and figured out — from Linux, networking, and web app development to car coding and vehicle registration paperwork in Japan.",
        Author = "Ryuki Maruyama",
        Posts = "Posts",
        Archive = "Archive",
        About = "About",
        Search = "Search",
        SearchLabel = "Search posts",
        SearchResult = (q, n) => $"{n} result{(n == 1 ? "" : "s")} for “{q}”",
        SearchEmpty = "No posts matched.",
        Tags = "Tags",
        Categories = "Categories",
        All = "All",
        PostCount = n => $"{n} post{(n == 1 ? "" : "s")}",
        Minutes = n => $"{n} min",
        Words = n => $"{n} words",
        Comments = n => $"{n} comment{(n == 1 ? "" : "s")}",
        Published = "Published",
        Updated = "Updated",
        Toc = "Contents",
        Translated = "This post was translated from the Japanese original with AI.",
        ReadOriginal = "Read the original (Japanese)",
        Outdated = "The Japanese original has been updated since this translation.",
        LicenseNote = "This post is licensed under {link}.",
        Share = "Share",
        CopyUrl = "Copy URL",
        Copied = "Copied",
        Kofi = "Support",
        KofiText = "If a post helped you out, your support keeps me going.",
        KofiButton = "Support me on Ko-fi",
        Related = "Related posts",
        Newer = "Newer post",
        Older = "Older post",
        BackToTop = "Back to top",
        CopyCode = "Copy code",
        Close = "Close",
        Draft = "Draft (not published)",
    };
}
