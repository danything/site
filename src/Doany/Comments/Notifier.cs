using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Doany.Comments;

/// <summary>新着のメール (SMTP_HOST があるとき)。管理者への新着と、返信を待っている投稿者への知らせ。裏で送り、待たない</summary>
public sealed class Notifier(CommentSettings settings, CommentStore comments, ILogger logger)
{
    const string SiteName = "doany.io";

    static string Link(CommentRow row) => row.PageUrl != "" ? $"{row.PageUrl}#ysg-{row.Id}" : row.PageKey;

    static string Excerpt(CommentRow row) => row.BodyMd.Length > 400 ? $"{row.BodyMd[..400]}…" : row.BodyMd;

    /// <summary>テストが差し替える (既定は SMTP で送る)</summary>
    internal Func<MimeMessage, Task>? Sender { get; init; }

    async Task Send(string to, string subject, string text)
    {
        if ((settings.Smtp.Host == "" && Sender is null) || to == "") return;
        try
        {
            var message = new MimeMessage();
            message.From.Add(MailboxAddress.Parse(settings.Smtp.From));
            message.To.Add(MailboxAddress.Parse(to));
            message.Subject = subject;
            message.Body = new TextPart("plain") { Text = text };
            if (Sender is { } send)
            {
                await send(message);
                return;
            }
            // 相手が黙ったときに裏の送信がいつまでも残らないよう、既定の 2 分より短く切る
            using var smtp = new SmtpClient { Timeout = 30_000 };
            // 相手が対応していれば STARTTLS (クラスタの中の中継は TLS なし)
            await smtp.ConnectAsync(settings.Smtp.Host, settings.Smtp.Port, SecureSocketOptions.StartTlsWhenAvailable);
            if (settings.Smtp.User != "") await smtp.AuthenticateAsync(settings.Smtp.User, settings.Smtp.Pass);
            await smtp.SendAsync(message);
            await smtp.DisconnectAsync(true);
        }
        catch (Exception e)
        {
            logger.LogError(e, "コメントのメールを送れなかった");
        }
    }

    /// <summary>親の投稿者に返信を知らせる。通知を希望していて、自分自身への返信でないとき</summary>
    async Task NotifyParent(CommentRow row)
    {
        if (row.ParentId is not { } parentId) return;
        var parent = comments.GetComment(parentId, new Viewer(null, true));
        if (parent is not { Notify: true, Email: { } email }) return;
        if (parent.VisitorHash is not null && parent.VisitorHash == row.VisitorHash) return;
        var title = row.PageTitle != "" ? row.PageTitle : row.PageKey;
        await Send(email,
            $"[{SiteName}] {row.Name} さんから返信があります",
            $"「{title}」へのあなたのコメントに {row.Name} さんが返信しました。\n\n{Excerpt(row)}\n\n{Link(row)}\n");
    }

    void Background(IEnumerable<Task> tasks) =>
        _ = Task.WhenAll(tasks).ContinueWith(t => logger.LogError(t.Exception, "コメントの知らせに失敗した"), TaskContinuationOptions.OnlyOnFaulted);

    /// <summary>投稿の直後</summary>
    public void OnCreated(CommentRow row)
    {
        var title = row.PageTitle != "" ? row.PageTitle : row.PageKey;
        var tasks = new List<Task>();
        if (!row.IsAdmin && settings.AdminEmail != "")
        {
            var state = row.Status == "pending" ? "承認待ち" : "公開済み";
            tasks.Add(Send(settings.AdminEmail,
                $"[{SiteName}] 新しいコメント ({state}): {row.Name}",
                $"{title}\n{Link(row)}\n\n{row.Name}{(row.Email is { } e ? $" <{e}>" : "")}\n\n{Excerpt(row)}\n"));
        }
        if (row.Status == "approved") tasks.Add(NotifyParent(row));
        Background(tasks);
    }

    public void OnApproved(CommentRow row) => Background([NotifyParent(row)]);
}
