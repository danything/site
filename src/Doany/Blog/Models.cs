using Doany.Corp;

namespace Doany.Blog;

// Pages/Blog/*.cshtml に渡すもの

/// <summary>一覧・アーカイブの記事 1 本。Comments はコメントの数 (取れていなければ null)</summary>
public sealed record Card(Post Post, int? Comments);

/// <summary>一覧 (/blog/)</summary>
public sealed record ListModel(CorpPage Page, BlogText T, IReadOnlyList<Card> Cards);

/// <summary>アーカイブ (/blog/archive/)。Filter は絞り込み (tag か category と値。無ければ全部)</summary>
public sealed record ArchiveModel(CorpPage Page, BlogText T, IReadOnlyList<Card> Cards, IReadOnlyList<(string Name, int Count)> Tags,
    IReadOnlyList<(string Name, int Count)> Categories, (string Kind, string Value)? Filter);

/// <summary>記事。Html は GitHub カードを差し込んだ本文。Preview は下書きを鍵で見ているとき。Comments はコメント欄 (下書きとコメントを止めているときは null)</summary>
public sealed record PostModel(CorpPage Page, BlogText T, Post Post, string Html, IReadOnlyList<Post> Related, Post? Newer, Post? Older,
    bool Outdated, bool HasOther, string OgImage, bool Preview, Doany.Comments.CommentsModel? Comments);

/// <summary>検索 (/blog/search/?q=)。Hits は q が無ければ null</summary>
public sealed record SearchModel(CorpPage Page, BlogText T, string Query, IReadOnlyList<Hit>? Hits);

/// <summary>プロフィール (/blog/about/)</summary>
public sealed record AboutModel(CorpPage Page, BlogText T, About About);


/// <summary>ブログのページの頭 (一覧・アーカイブ・プロフィール・検索の切り替えと検索の欄)</summary>
public sealed record BlogNavModel(CorpPage Page, BlogText T, string? Query = null);

/// <summary>一覧・アーカイブ・関連記事の 1 件</summary>
public sealed record CardModel(CorpPage Page, BlogText T, Card Card, string? Snippet = null);
