namespace Doany.Comments;

/// <summary>
/// 投稿を公開するか承認待ちにするか。管理者は常に公開。
/// bot の遮断は Turnstile とハニーポットの仕事で、ここは人間の投稿の振り分け
/// </summary>
public static class Spam
{
    public static string DecideStatus(string bodyHtml, bool admin, CommentSettings rules)
    {
        if (admin) return "approved";
        if (rules.Moderation == "all") return "pending";
        if (rules.Moderation == "links" && CommentMarkdown.CountLinks(bodyHtml) > rules.MaxLinks) return "pending";
        return "approved";
    }
}
