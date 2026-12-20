using System.Text.Encodings.Web;
using System.Text.Json;
using Doany.Corp;

namespace Doany.Comments;

/// <summary>
/// コメント欄の文言 (日本語・英語)。サーバーで描くもの (Pages/Blog/BlogComments.cshtml) と、画面 (web/comments.ts) が後から書くものの両方。
/// 画面へは <see cref="Script"/> の JSON で渡す ({n}・{name} は画面が埋める)
/// </summary>
public sealed record CommentText
{
    public required string Count0 { get; init; }
    public required string Count1 { get; init; }
    public required string CountN { get; init; }
    public required string NoComments { get; init; }
    public required string Name { get; init; }
    public required string Email { get; init; }
    public required string Website { get; init; }
    public required string NotifyReply { get; init; }
    public required string Placeholder { get; init; }
    public required string ReplyPlaceholder { get; init; }
    public required string Preview { get; init; }
    public required string Write { get; init; }
    public required string Submit { get; init; }
    public required string Sending { get; init; }
    public required string Verifying { get; init; }
    public required string Save { get; init; }
    public required string Cancel { get; init; }
    public required string Reply { get; init; }
    public required string Edit { get; init; }
    public required string Delete { get; init; }
    public required string ConfirmDelete { get; init; }
    public required string Approve { get; init; }
    public required string Pending { get; init; }
    public required string PendingNote { get; init; }
    public required string Admin { get; init; }
    public required string Deleted { get; init; }
    public required string Edited { get; init; }
    public required string LoadMore { get; init; }
    public required string Like { get; init; }
    public required string Newest { get; init; }
    public required string Oldest { get; init; }
    public required string Popular { get; init; }
    public required string Notifications { get; init; }
    public required string TabRecent { get; init; }
    public required string TabReplies { get; init; }
    public required string TabMine { get; init; }
    public required string TabPending { get; init; }
    public required string TabSearch { get; init; }
    public required string EmptyRecent { get; init; }
    public required string EmptyReplies { get; init; }
    public required string EmptyMine { get; init; }
    public required string EmptyPending { get; init; }
    public required string EmptySearch { get; init; }
    public required string SearchPlaceholder { get; init; }
    public required string Login { get; init; }
    public required string LoginAs { get; init; }
    public required string Logout { get; init; }
    public required string Failed { get; init; }
    public required string PreviewEmpty { get; init; }
    public required string VerifyFailed { get; init; }
    public required string Noscript { get; init; }

    public string Count(long n) => n switch { 0 => Count0, 1 => Count1, _ => CountN.Replace("{n}", n.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal) };

    public static CommentText Of(Lang lang) => lang == Lang.En ? En : Ja;

    static readonly CommentText Ja = new()
    {
        Count0 = "コメント",
        Count1 = "1 件のコメント",
        CountN = "{n} 件のコメント",
        NoComments = "まだコメントはありません",
        Name = "名前",
        Email = "メール (任意・非公開)",
        Website = "サイト (任意)",
        NotifyReply = "返信をメールで受け取る",
        Placeholder = "コメントを書く (Markdown が使えます)",
        ReplyPlaceholder = "{name} さんへ返信",
        Preview = "プレビュー",
        Write = "書く",
        Submit = "送信",
        Sending = "送信中…",
        Verifying = "確認中…",
        Save = "保存",
        Cancel = "キャンセル",
        Reply = "返信",
        Edit = "編集",
        Delete = "削除",
        ConfirmDelete = "このコメントを削除しますか？",
        Approve = "承認",
        Pending = "承認待ち",
        PendingNote = "管理者が承認すると表示されます",
        Admin = "管理者",
        Deleted = "削除されたコメント",
        Edited = "(編集済み)",
        LoadMore = "もっと見る",
        Like = "いいね",
        Newest = "新しい順",
        Oldest = "古い順",
        Popular = "人気順",
        Notifications = "通知",
        TabRecent = "最近",
        TabReplies = "返信",
        TabMine = "自分",
        TabPending = "承認待ち",
        TabSearch = "検索",
        EmptyRecent = "まだコメントはありません",
        EmptyReplies = "あなた宛ての返信はありません",
        EmptyMine = "まだ書き込んでいません",
        EmptyPending = "承認待ちはありません",
        EmptySearch = "該当するコメントはありません",
        SearchPlaceholder = "本文・名前・メール・URL で検索",
        Login = "Microsoft でログイン",
        LoginAs = "{name} としてログイン中",
        Logout = "ログアウト",
        Failed = "失敗しました",
        PreviewEmpty = "(何も書かれていません)",
        VerifyFailed = "人間であることの確認に失敗しました。もう一度送ってください",
        Noscript = "コメントを書くには JavaScript を有効にしてください。",
    };

    static readonly CommentText En = new()
    {
        Count0 = "Comments",
        Count1 = "1 comment",
        CountN = "{n} comments",
        NoComments = "No comments yet",
        Name = "Name",
        Email = "Email (optional, private)",
        Website = "Website (optional)",
        NotifyReply = "Email me when someone replies",
        Placeholder = "Write a comment (Markdown supported)",
        ReplyPlaceholder = "Reply to {name}",
        Preview = "Preview",
        Write = "Write",
        Submit = "Post",
        Sending = "Posting…",
        Verifying = "Verifying…",
        Save = "Save",
        Cancel = "Cancel",
        Reply = "Reply",
        Edit = "Edit",
        Delete = "Delete",
        ConfirmDelete = "Delete this comment?",
        Approve = "Approve",
        Pending = "Pending",
        PendingNote = "Shown once an admin approves it",
        Admin = "Admin",
        Deleted = "Deleted comment",
        Edited = "(edited)",
        LoadMore = "Load more",
        Like = "Like",
        Newest = "Newest",
        Oldest = "Oldest",
        Popular = "Popular",
        Notifications = "Notifications",
        TabRecent = "Recent",
        TabReplies = "Replies",
        TabMine = "Mine",
        TabPending = "Pending",
        TabSearch = "Search",
        EmptyRecent = "No comments yet",
        EmptyReplies = "No replies to you yet",
        EmptyMine = "You have not posted yet",
        EmptyPending = "Nothing pending",
        EmptySearch = "No matching comments",
        SearchPlaceholder = "Search body, name, email or URL",
        Login = "Sign in with Microsoft",
        LoginAs = "Signed in as {name}",
        Logout = "Sign out",
        Failed = "Something went wrong",
        PreviewEmpty = "(nothing to preview)",
        VerifyFailed = "Could not verify you are human. Please try again",
        Noscript = "Enable JavaScript to write a comment.",
    };

    /// <summary>画面 (comments.ts) が後から書く文言。&lt;script type="application/json"&gt; に置くので &lt; は逃がす</summary>
    public string Script()
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            foreach (var (k, v) in new (string, string)[]
            {
                ("count0", Count0), ("count1", Count1), ("countN", CountN), ("replyPlaceholder", ReplyPlaceholder),
                ("preview", Preview), ("write", Write), ("submit", Submit), ("sending", Sending), ("verifying", Verifying), ("save", Save),
                ("confirmDelete", ConfirmDelete), ("pendingNote", PendingNote), ("failed", Failed), ("previewEmpty", PreviewEmpty),
                ("verifyFailed", VerifyFailed), ("loginAs", LoginAs), ("deleted", Deleted),
                ("emptyRecent", EmptyRecent), ("emptyReplies", EmptyReplies), ("emptyMine", EmptyMine), ("emptyPending", EmptyPending), ("emptySearch", EmptySearch),
            })
                w.WriteString(k, v);
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray()).Replace("<", "\\u003c", StringComparison.Ordinal);
    }
}
