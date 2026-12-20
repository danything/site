using System.Net;
using System.Text;
using System.Text.Json;
using Doany.Comments;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;

namespace Doany.Tests.Comments;

/// <summary>
/// コメントの API と記事のコメント欄 (サーバーが描く)。本物の Kestrel を立てて叩く。
/// 画面の動き (comments.ts) は e2e/comments.spec.ts が見る
/// </summary>
[TestClass]
public sealed class CommentApiTests
{
    public TestContext TestContext { get; set; } = null!;

    const string Visitor = "api-test-visitor";
    readonly string dir = Directory.CreateTempSubdirectory("comments-api-").FullName;
    WebApplication? app;
    string slug = "";
    string key = "";

    [TestCleanup]
    public async Task Stop()
    {
        if (app is not null) await app.DisposeAsync();
        // 裏の描き直し (BlogSite.CommentsChanged) が止めた後も DB を開いていることがあるので、消せるまで待つ
        for (var i = 0; ; i++)
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(dir, recursive: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 50)
            {
                await Task.Delay(100, TestContext.CancellationToken);
            }
        }
    }

    async Task<HttpClient> Start(string moderation = "none")
    {
        app = await App.Build(new Settings
        {
            Urls = "http://127.0.0.1:0",
            WebRoot = AppTests.WebRoot,
            Handler = new Refuse(),
            BlogRefresh = false,
            Comments = new CommentSettings { DbPath = Path.Combine(dir, "c.db"), Secret = "secret", Moderation = moderation, MaxLinks = 0 },
        });
        await app.StartAsync(TestContext.CancellationToken);
        var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri(app.Urls.First()) };
        // 公開している記事を 1 本選ぶ
        var index = await http.GetStringAsync(new Uri("/blog/", UriKind.Relative), TestContext.CancellationToken);
        slug = System.Text.RegularExpressions.Regex.Matches(index, "href=\"/blog/([a-z0-9-]+)/\"").Select(m => m.Groups[1].Value).First(s => s is not ("about" or "archive" or "tags"));
        key = $"https://doany.io/posts/{slug}/";
        return http;
    }

    /// <summary>外への HTTP はしない (Turnstile は鍵が無いので呼ばれない)</summary>
    sealed class Refuse : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException($"unexpected {request.RequestUri}");
    }

    Task<HttpResponseMessage> Send(HttpClient http, HttpMethod method, string path, object? body = null, string? origin = "self", string? cookie = null)
    {
        var req = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (body is not null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        if (origin is not null) req.Headers.Add("Origin", origin == "self" ? http.BaseAddress!.GetLeftPart(UriPartial.Authority) : origin);
        req.Headers.Add("X-Visitor", Visitor);
        if (cookie is not null) req.Headers.Add("Cookie", cookie);
        return http.SendAsync(req, TestContext.CancellationToken);
    }

    async Task<JsonElement> Json(HttpResponseMessage res) =>
        JsonDocument.Parse(await res.Content.ReadAsStringAsync(TestContext.CancellationToken)).RootElement;

    async Task<long> Post(HttpClient http, string body, long? parent = null)
    {
        using var res = await Send(http, HttpMethod.Post, "/api/comments", new { page = key, name = "たろう", body, parent_id = parent });
        Assert.AreEqual(HttpStatusCode.Created, res.StatusCode, await res.Content.ReadAsStringAsync(TestContext.CancellationToken));
        return (await Json(res)).GetProperty("comment").GetProperty("id").GetInt64();
    }

    [TestMethod]
    public async Task 書いたコメントは記事のページにサーバーが描く()
    {
        var http = await Start();
        var page = await http.GetStringAsync(new Uri($"/blog/{slug}/", UriKind.Relative), TestContext.CancellationToken);
        Assert.Contains("""<h2 class="ysg-count" id="comments-title">コメント</h2>""", page);
        Assert.Contains("まだコメントはありません", page);
        // スレッドの鍵は yosegaki の頃の URL (英語は /en/posts/)
        Assert.Contains($"data-page=\"{key}\"", page);
        var en = await http.GetStringAsync(new Uri($"/en/blog/{slug}/", UriKind.Relative), TestContext.CancellationToken);
        Assert.Contains($"data-page=\"https://doany.io/en/posts/{slug}/\"", en);

        var root = await Post(http, "**太字** <script>alert(1)</script>");
        await Post(http, "返信", root);
        // 描き直しは裏で走るので、出るまで待つ
        for (var i = 0; i < 50 && !page.Contains("2 件のコメント", StringComparison.Ordinal); i++)
        {
            await Task.Delay(100, TestContext.CancellationToken);
            page = await http.GetStringAsync(new Uri($"/blog/{slug}/", UriKind.Relative), TestContext.CancellationToken);
        }
        Assert.Contains("""<h2 class="ysg-count" id="comments-title">2 件のコメント</h2>""", page);
        // 見出しは 1 つだけ (前は「コメント」の見出しが 2 つ並んでいた)
        Assert.AreEqual(1, page.Split("id=\"comments-title\"").Length - 1);
        Assert.Contains($"id=\"ysg-{root}\"", page);
        Assert.Contains("<strong>太字</strong>", page);
        Assert.DoesNotContain("<script>alert", page);
        // 一覧のカードの数も変わる (描き直しの途中に 2 件目が来ると、記事が先に 2 件になり一覧は次の描き直しで追いつく)
        var card = $"""<a href="/blog/{slug}/#comments">コメント 2 件</a>""";
        var index = "";
        for (var i = 0; i < 50 && !index.Contains(card, StringComparison.Ordinal); i++)
        {
            if (i > 0) await Task.Delay(100, TestContext.CancellationToken);
            index = await http.GetStringAsync(new Uri("/blog/", UriKind.Relative), TestContext.CancellationToken);
        }
        Assert.Contains(card, index);
    }

    [TestMethod]
    public async Task 書き込みはこのサイトのOriginだけ()
    {
        var http = await Start();
        foreach (var origin in new[] { null, "https://evil.example", "null" })
        {
            using var res = await Send(http, HttpMethod.Post, "/api/comments", new { page = key, name = "n", body = "b" }, origin);
            Assert.AreEqual(HttpStatusCode.Forbidden, res.StatusCode);
        }
        // 読むのは Origin なしでよい
        using var list = await Send(http, HttpMethod.Get, $"/api/comments?page={Uri.EscapeDataString(key)}", origin: null);
        Assert.AreEqual(HttpStatusCode.OK, list.StatusCode);
        Assert.AreEqual("no-store", string.Join(",", list.Headers.GetValues("Cache-Control")));
        // CORS の許可は出さない
        Assert.IsFalse(list.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [TestMethod]
    public async Task 記事でないスレッドと知らない道()
    {
        var http = await Start();
        using var unknown = await Send(http, HttpMethod.Post, "/api/comments", new { page = "https://doany.io/posts/none/", name = "n", body = "b" });
        Assert.AreEqual(HttpStatusCode.BadRequest, unknown.StatusCode);
        using var wrong = await Send(http, HttpMethod.Put, "/api/comments");
        Assert.AreEqual(HttpStatusCode.MethodNotAllowed, wrong.StatusCode);
        using var missing = await Send(http, HttpMethod.Get, "/api/comments/a/b/c");
        Assert.AreEqual(HttpStatusCode.NotFound, missing.StatusCode);
        // ハニーポットが埋まっていたら受けたふりをして保存しない
        using var bot = await Send(http, HttpMethod.Post, "/api/comments", new { page = key, name = "n", body = "b", hp = "x" });
        Assert.AreEqual(HttpStatusCode.Accepted, bot.StatusCode);
        using var list = await Send(http, HttpMethod.Get, $"/api/comments?page={Uri.EscapeDataString(key)}");
        Assert.AreEqual(0, (await Json(list)).GetProperty("total").GetInt32());
    }

    [TestMethod]
    public async Task 管理者はCookieで承認できる()
    {
        var http = await Start("links");
        var id = await Post(http, "[x](https://example.com)");
        using (var anon = await Send(http, HttpMethod.Post, $"/api/comments/{id}/approve", new { }))
            Assert.AreEqual(HttpStatusCode.Forbidden, anon.StatusCode);
        // 承認待ちは本人には見えるが、ほかの人には見えない
        using (var other = await http.GetAsync(new Uri($"/api/comments?page={Uri.EscapeDataString(key)}", UriKind.Relative), TestContext.CancellationToken))
            Assert.AreEqual(0, (await Json(other)).GetProperty("comments").GetArrayLength());

        var token = new Auth(new CommentSettings { Secret = "secret" }).IssueAdminToken(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60_000);
        var cookie = $"{CommentApi.AdminCookie}={token}";
        using (var list = await Send(http, HttpMethod.Get, $"/api/comments?page={Uri.EscapeDataString(key)}", cookie: cookie))
            Assert.AreEqual("ruk", (await Json(list)).GetProperty("admin_name").GetString());
        using (var ok = await Send(http, HttpMethod.Post, $"/api/comments/{id}/approve", new { }, cookie: cookie))
            Assert.AreEqual("approved", (await Json(ok)).GetProperty("comment").GetProperty("status").GetString());
        using var logout = await Send(http, HttpMethod.Delete, "/api/comments/session", cookie: cookie);
        Assert.Contains($"{CommentApi.AdminCookie}=;", logout.Headers.GetValues("Set-Cookie").Single());
    }

    [TestMethod]
    public async Task OIDCが無ければログインは無い()
    {
        var http = await Start();
        using var login = await http.GetAsync(new Uri("/blog/comments/login?return=/blog/", UriKind.Relative), TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.NotFound, login.StatusCode);
        // 記事のコメント欄にもログインを出さない
        var page = await http.GetStringAsync(new Uri($"/blog/{slug}/", UriKind.Relative), TestContext.CancellationToken);
        Assert.DoesNotContain("data-admin=\"true\"", page);
    }

    [TestMethod]
    public async Task 前のホストはブログへ移す()
    {
        var http = await Start();
        using var req = new HttpRequestMessage(HttpMethod.Get, new Uri("/embed.js", UriKind.Relative));
        req.Headers.Host = "yk.doany.io";
        using var res = await http.SendAsync(req, TestContext.CancellationToken);
        Assert.AreEqual(HttpStatusCode.MovedPermanently, res.StatusCode);
        Assert.AreEqual("https://doany.io/blog/", string.Join(",", res.Headers.GetValues("Location")));
    }
}
