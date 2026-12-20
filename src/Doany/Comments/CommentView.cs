using System.Globalization;
using Doany.Corp;

namespace Doany.Comments;

// Pages/Blog/BlogComments.cshtml・BlogComment.cshtml に渡すもの

/// <summary>記事のコメント欄。List はだれでもない人に見える一覧 (承認済みと、返信の残っている墓標)</summary>
public sealed record CommentsModel(CorpPage Page, CommentText T, string ThreadKey, CommentList List, CommentOptions Options);

/// <summary>画面に渡す設定。TurnstileSiteKey は Turnstile を使わないなら null</summary>
public sealed record CommentOptions(string? TurnstileSiteKey, bool AdminEnabled, bool NotifyByEmail, int MaxLength);

/// <summary>
/// コメント 1 件 (返信は根の下に平らに並べる)。Comment が null なら画面が写す &lt;template&gt; の中身で、出し入れする部品を全部持つ
/// </summary>
public sealed record CommentModel(CommentText T, PublicComment? Comment, bool Root, IReadOnlyList<PublicComment> Replies);

public static class CommentView
{
    static readonly TimeSpan Jst = TimeSpan.FromHours(9);

    /// <summary>JavaScript が無いときに見せる時刻 (日本時間。画面は「3 分前」などに書き換える)</summary>
    public static string Time(string iso) =>
        DateTimeOffset.Parse(iso, CultureInfo.InvariantCulture).ToOffset(Jst).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>根の一覧と、根ごとの返信</summary>
    public static IEnumerable<(PublicComment Root, List<PublicComment> Replies)> Threads(CommentList list) =>
        list.Comments.Where(c => c.RootId is null).Select(r => (r, list.Comments.Where(c => c.RootId == r.Id).ToList()));

    public static string Classes(PublicComment c, bool root) =>
        string.Join(' ', new[]
        {
            "ysg-comment", root ? "ysg-root" : "ysg-reply",
            c.Status == "pending" ? "ysg-pending" : null, c.Status == "deleted" ? "ysg-deleted" : null, c.IsMine ? "ysg-mine" : null,
        }.OfType<string>());
}
