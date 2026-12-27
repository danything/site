using System.Text.Encodings.Web;
using System.Text.Unicode;
using Doany.Blog;
using Doany.Comments;
using Doany.Corp;

namespace Doany;

/// <summary>
/// アプリを組む。Program.cs とテストが同じものを使う (テストは設定を直に渡す)。
/// サイトの中身は Pages/&lt;サイト&gt; と &lt;サイト&gt;/ に分け、共通の部品 (Head・言語・サイトマップ・静的なファイル・応答のヘッダ) は Shared/ に置く。
/// doany.io の事業者のページ (Corp) と /blog/ の下のブログ (Blog) とそのコメント (Comments)。b.doany.io は旧ブログの転送だけ (Blog/Legacy.cs)、
/// yk.doany.io (旧コメントサーバー yosegaki) は doany.io への転送だけ
/// </summary>
public static class App
{
    /// <summary>すべての応答に付けるヘッダ (ブログの Caddyfile と同じ)</summary>
    public static readonly (string Name, string Value)[] SecurityHeaders =
    [
        ("X-Content-Type-Options", "nosniff"),
        ("Referrer-Policy", "strict-origin-when-cross-origin"),
        ("X-Frame-Options", "DENY"),
        ("Content-Security-Policy", "frame-ancestors 'none'"),
        ("Permissions-Policy", "camera=(), microphone=(), geolocation=()"),
    ];

    public static async Task<WebApplication> Build(Settings settings)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls(settings.Urls).ConfigureKestrel(k => k.AddServerHeader = false);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
        var app = builder.Build();

        // 外へ出る HTTP (Turnstile・Twenty・webhook)。持ち続けるので、接続は 5 分で作り直して DNS の変化を拾う
        var http = new HttpClient(settings.Handler ?? new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) });
        // 1 時間に 5 回まで (IP ごと)
        var limiter = new RateLimiter(5, TimeSpan.FromHours(1));
        var contact = new Contact(http, settings.Contact, limiter, settings.Time, app.Logger);
        // ブログ (Blog/)。記事は起動時に全部読んで描く。コードの色の CSS は assets に足す
        var assets = new Assets(settings.WebRoot);
        var highlighter = new Highlighter();
        var posts = new Posts(settings.BlogRoot, new Markdown(highlighter, new Images(settings.WebRoot)));
        var corp = await CorpSite.Create(assets, contact, settings.TurnstileSiteKey, BlogSite.SitemapEntries(posts));
        // コメント (Comments/)。COMMENTS_DB が無ければ止め、記事にコメント欄を出さない
        var cs = settings.Comments;
        var store = cs.DbPath is null ? null : new CommentStore(cs);
        var turnstileSecret = settings.Contact.TurnstileSecret;
        var blog = await BlogSite.Create(assets, posts, highlighter, new Live(http, settings.BlogGitHubToken, app.Logger), corp, settings.BlogPreviewToken, settings.WebRoot,
            store, store is null ? null : new CommentOptions(turnstileSecret is null ? null : settings.TurnstileSiteKey, cs.Oidc.Enabled, cs.Smtp.Host != "", cs.MaxLength));
        CommentApi? comments = null;
        if (store is not null)
        {
            var auth = new Auth(cs);
            comments = new CommentApi(cs, store, auth, new CommentMarkdown(), new Notifier(cs, store, app.Logger), new Oidc(http, cs, auth),
                turnstileSecret is null ? null : async (token, ip, ct) => await contact.VerifyTurnstile(token, turnstileSecret, ip, ct) == Contact.Verify.Ok,
                blog.FindThread, () => _ = blog.CommentsChanged(), app.Logger);
        }
        if (settings.BlogRefresh)
            _ = Task.Run(() => blog.Refresh(app.Lifetime.ApplicationStopping));
        var prune = settings.Time.CreateTimer(_ => limiter.Prune(settings.Time.GetUtcNow().ToUnixTimeMilliseconds()), null, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10));
        app.Lifetime.ApplicationStopping.Register(prune.Dispose);

        app.Run(async ctx =>
        {
            foreach (var (name, value) in SecurityHeaders) ctx.Response.Headers[name] = value;
            try
            {
                if (ctx.Request.Path == "/healthz")
                {
                    ctx.Response.ContentType = "text/plain; charset=utf-8";
                    ctx.Response.Headers.CacheControl = "no-store";
                    await ctx.Response.WriteAsync("ok\n");
                    return;
                }
                // 開いたままのページの JS が古ければ、ブラウザで開き直させる (// で始まるパスは外のサイトを指すので 1 つにする)
                if (ctx.Request.Headers["HX-Request"] == "true" && ctx.Request.Headers["HX-Version"] != assets.Version)
                {
                    ctx.Response.Headers.CacheControl = "no-store";
                    ctx.Response.Headers["HX-Redirect"] = "/" + ctx.Request.Path.ToUriComponent().TrimStart('/') + ctx.Request.QueryString.ToUriComponent();
                    return;
                }
                // b.doany.io (旧ブログ) と yk.doany.io (旧コメントサーバー) は転送だけ。doany.io はコメント・ブログ (と旧ブログのパス) を先に見て、ほかは corp
                var host = ctx.Request.Host.Host;
                if (host.Equals(Legacy.OldHost, StringComparison.OrdinalIgnoreCase)) await blog.HandleOld(ctx);
                else if (host.Equals(Legacy.OldCommentsHost, StringComparison.OrdinalIgnoreCase)) Legacy.HandleOldComments(ctx);
                else if (comments is null || !await comments.Handle(ctx))
                {
                    if (!await blog.Handle(ctx)) await corp.Handle(ctx);
                }
            }
            catch (Exception e) when (!ctx.Response.HasStarted && e is not OperationCanceledException)
            {
                // パスは %0A などで改行を含みうる。ログの行を偽らせないよう改行を消す
                app.Logger.LogError("error: {Method} {Path}: {Message}", OneLine(ctx.Request.Method), OneLine(ctx.Request.Path.ToString()), e.Message);
                ctx.Response.Clear();
                foreach (var (name, value) in SecurityHeaders) ctx.Response.Headers[name] = value;
                ctx.Response.StatusCode = 500;
                ctx.Response.ContentType = "text/plain; charset=utf-8";
                await ctx.Response.WriteAsync("Internal Server Error\n");
            }
        });
        return app;
    }

    /// <summary>ページの HTML の書き出しで日本語を &amp;#x..; にしない (&lt; &gt; &amp; " は変わらず逃がす)</summary>
    public static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);

    /// <summary>ログに入れる要求の値から改行を消す (1 件が 1 行のまま)</summary>
    static string OneLine(string s) => s.Replace("\r", "").Replace("\n", "");
}
