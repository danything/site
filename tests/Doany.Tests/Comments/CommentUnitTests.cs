using System.Text.Json;
using System.Text.Json.Nodes;
using Doany.Comments;
using Microsoft.Data.Sqlite;

namespace Doany.Tests.Comments;

/// <summary>コメントの部品 (yosegaki から移したもの)。保存・鍵・Markdown</summary>
[TestClass]
public sealed class CommentUnitTests
{
    const string Page = "https://doany.io/posts/a/";
    static readonly Auth Auth = new(new CommentSettings { Secret = "s3cret" });
    static readonly string Alice = Auth.VisitorHash("alice-visitor")!;
    static readonly string Bob = Auth.VisitorHash("bob-visitor-1")!;
    static readonly Viewer Admin = new(null, true);

    /// <summary>テストごとの SQLite (一時ディレクトリの下。無いディレクトリも作られること)</summary>
    sealed class TempDb : IDisposable
    {
        readonly string dir = Directory.CreateTempSubdirectory("comments-").FullName;

        public CommentStore Store { get; }

        public TempDb() => Store = new CommentStore(new CommentSettings { DbPath = Path.Combine(dir, "data", "yosegaki.db"), Secret = "s" });

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dir, recursive: true);
        }

        public void Exec(string sql)
        {
            using var c = Store.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        public long Add(long? parent, string ip = "ip")
        {
            var root = parent is { } p ? Store.GetComment(p, Admin)!.RootId ?? p : (long?)null;
            return Store.Insert(new NewComment(Page, parent, root, "n", null, null, null, "b", "<p>b</p>", "approved",
                null, ip, null, false, false), Admin).Id;
        }

        /// <summary>yosegaki の本番と同じ並び。1 (太郎・期限切れ) ← 2 (bob の返信・承認待ち)、3 (墓標) ← 4 (alice の返信・今)</summary>
        public TempDb Seed()
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            Exec($"""
                INSERT INTO page (key, title, url, created_at) VALUES ('{Page}', '記事', '{Page}', 0);
                INSERT INTO comment (id, page_key, name, email_hash, body_md, body_html, status, visitor_hash, created_at, updated_at)
                  VALUES (1, '{Page}', '太郎', NULL, 'a <b>', '<p>a &lt;b&gt;</p>', 'approved', '{Alice}', 1000, 1000);
                INSERT INTO comment (id, page_key, parent_id, root_id, name, body_md, body_html, status, visitor_hash, created_at, updated_at)
                  VALUES (2, '{Page}', 1, 1, 'bob', 'pending', '<p>pending</p>', 'pending', '{Bob}', 2000, 2000);
                INSERT INTO comment (id, page_key, name, body_md, body_html, status, created_at, updated_at)
                  VALUES (3, '{Page}', '', '', '', 'deleted', 3000, 3000);
                INSERT INTO comment (id, page_key, parent_id, root_id, name, body_md, body_html, status, visitor_hash, created_at, updated_at)
                  VALUES (4, '{Page}', 3, 3, 'alice', 'reply', '<p>reply</p>', 'approved', '{Alice}', {now}, {now});
                INSERT INTO vote (comment_id, visitor_hash, created_at) VALUES (1, '{Bob}', 0);
                """);
            return this;
        }
    }

    [TestMethod]
    public void 訪問者のハッシュはyosegakiと同じ値になる()
    {
        // printf 'visitor:abcdefgh' | sha256sum
        Assert.AreEqual("f66023838920ef6e0d8fab140bb5710f24dbb7a3b72bd5ea85232c5f51d75b6f", Auth.VisitorHash("abcdefgh"));
        Assert.IsNull(Auth.VisitorHash("short"));
        Assert.IsNull(Auth.VisitorHash("has space in it"));
    }

    [TestMethod]
    public void 管理者トークンは期限と署名を確かめる()
    {
        var token = Auth.IssueAdminToken(2_000);
        Assert.IsTrue(Auth.VerifyAdminToken(token, 1_000));
        Assert.IsFalse(Auth.VerifyAdminToken(token, 3_000));
        Assert.IsFalse(Auth.VerifyAdminToken("9" + token, 1_000));
        Assert.IsFalse(Auth.VerifyAdminToken(token + "x", 1_000));
        Assert.IsFalse(new Auth(new CommentSettings { Secret = "other" }).VerifyAdminToken(token, 1_000));
    }

    [TestMethod]
    public void 承認待ちは本人と管理者にだけ見える()
    {
        using var db = new TempDb().Seed();
        int[] Ids(Viewer v) => [.. db.Store.ListPage(Page, Sort.Oldest, 50, 0, v).Comments.Select(c => (int)c.Id)];

        Assert.AreSequenceEqual(new[] { 1, 3, 4 }, Ids(Viewer.Public));
        Assert.AreSequenceEqual(new[] { 1, 3, 2, 4 }, Ids(new Viewer(Bob, false)));
        Assert.AreSequenceEqual(new[] { 1, 3, 2, 4 }, Ids(Admin));
        var list = db.Store.ListPage(Page, Sort.Newest, 50, 0, Viewer.Public);
        Assert.AreEqual(2L, list.Total);
        Assert.AreEqual(2L, list.Count);
    }

    [TestMethod]
    public void コメントのJSONはyosegakiと同じ形()
    {
        using var db = new TempDb().Seed();
        var list = db.Store.ListPage(Page, Sort.Oldest, 50, 0, new Viewer(Bob, false));
        var json = JsonSerializer.Serialize(new ListBody(list.Comments, list.Total, list.Count, null), CommentJson.Default.ListBody);
        var root = JsonNode.Parse(json)!.AsObject();
        Assert.AreSequenceEqual(new[] { "comments", "total", "count", "admin_name" }, root.Select(p => p.Key).ToArray());

        var first = root["comments"]![0]!.AsObject();
        Assert.AreSequenceEqual(
            new[] { "id", "parent_id", "root_id", "page", "name", "avatar", "website", "body_html", "body_md", "status", "likes", "liked", "is_admin", "is_mine", "can_edit", "edited", "reply_to", "created_at", "updated_at" },
            first.Select(p => p.Key).ToArray());
        Assert.AreEqual("1970-01-01T00:00:01.000Z", (string?)first["created_at"]);
        Assert.AreEqual(1L, (long?)first["likes"]);
        Assert.IsTrue((bool?)first["liked"]);
        // メールが無いので名前から identicon (printf '太郎' | sha256sum の頭 16 桁)
        Assert.AreEqual("https://www.gravatar.com/avatar/3e63216aec8dbdf6?d=identicon&s=80&f=y", (string?)first["avatar"]);

        // 墓標は中身を返さない
        var tomb = root["comments"]![1]!.AsObject();
        Assert.AreEqual("deleted", (string?)tomb["status"]);
        Assert.IsNull(tomb["avatar"]);
        Assert.IsFalse((bool?)tomb["can_edit"]);
    }

    [TestMethod]
    public void 本人は編集の期限の間だけ編集できる()
    {
        using var db = new TempDb().Seed();
        var list = db.Store.ListPage(Page, Sort.Oldest, 50, 0, new Viewer(Alice, false)).Comments;
        // 1 は 1970 年 (期限切れ)、4 は今
        Assert.IsFalse(list.Single(c => c.Id == 1).CanEdit);
        Assert.IsTrue(list.Single(c => c.Id == 1).IsMine);
        Assert.IsTrue(list.Single(c => c.Id == 4).CanEdit);
    }

    [TestMethod]
    public void 検索のLIKEは記号をそのまま探す()
    {
        using var db = new TempDb().Seed();
        db.Exec($"""
            INSERT INTO comment (id, page_key, name, body_md, body_html, status, created_at, updated_at) VALUES
              (5, '{Page}', 'n', '100%', '', 'approved', 0, 0),
              (6, '{Page}', 'n', '1000', '', 'approved', 0, 0),
              (7, '{Page}', 'n', 'a_b', '', 'approved', 0, 0),
              (8, '{Page}', 'n', 'axb', '', 'approved', 0, 0),
              (9, '{Page}', 'n', 'c\d', '', 'approved', 0, 0),
              (10, '{Page}', 'n', 'cd', '', 'approved', 0, 0);
            """);
        long[] Ids(string q, string? status = null) =>
            [.. db.Store.Search(q, status, new CommentStore.Feed(null, 100, Admin)).Select(c => c.Id)];
        Assert.AreSequenceEqual(new long[] { 5 }, Ids("0%"));
        Assert.AreSequenceEqual(new long[] { 7 }, Ids("a_"));
        Assert.AreSequenceEqual(new long[] { 9 }, Ids("c\\"));
        Assert.AreSequenceEqual(new long[] { 2 }, Ids("", "pending"));
    }

    [TestMethod]
    public void 数と自分への返信()
    {
        using var db = new TempDb().Seed();
        var counts = db.Store.Counts(["https://doany.io/posts/none/", Page]);
        // 承認済みは 1 と 4 だけ
        Assert.AreEqual(2, counts[Page]);
        Assert.AreEqual(0, counts["https://doany.io/posts/none/"]);
        // 2 (bob の返信) は承認待ちなので alice への返信に出ない
        Assert.IsEmpty(db.Store.RepliesToMe(new CommentStore.Feed(null, 20, new Viewer(Alice, false))));
        Assert.IsEmpty(db.Store.RepliesToMe(new CommentStore.Feed(null, 20, Viewer.Public)));
        db.Exec("UPDATE comment SET status = 'approved' WHERE id = 2");
        Assert.AreSequenceEqual(new long[] { 2 },
            db.Store.RepliesToMe(new CommentStore.Feed(null, 20, new Viewer(Alice, false))).Select(c => c.Id).ToArray());
    }

    [TestMethod]
    public void 墓標は返信が無くなったら一緒に消える()
    {
        using var db = new TempDb();
        db.Store.UpsertPage(Page, "", "");
        var a = db.Add(null);
        var b = db.Add(a);
        var c = db.Add(b);
        Assert.AreEqual(new DeleteResult(a, true), db.Store.Delete(a));
        Assert.AreEqual(new DeleteResult(b, true), db.Store.Delete(b));
        // c を消すと b、a と墓標が上へ順に消える
        Assert.AreEqual(new DeleteResult(c, false), db.Store.Delete(c));
        Assert.IsNull(db.Store.GetComment(a, Admin));
        Assert.ThrowsExactly<ApiException>(() => db.Store.Delete(a));
    }

    [TestMethod]
    public void いいねは何度送っても同じ()
    {
        using var db = new TempDb();
        db.Store.UpsertPage(Page, "", "");
        var a = db.Add(null);
        Assert.AreEqual(new LikeResult(1, true), db.Store.SetLike(a, "v", true));
        Assert.AreEqual(new LikeResult(1, true), db.Store.SetLike(a, "v", true));
        Assert.AreEqual(new LikeResult(0, false), db.Store.SetLike(a, "v", false));
    }

    [TestMethod]
    public void レート制限はIPごとに数える()
    {
        using var db = new TempDb();
        db.Store.UpsertPage(Page, "", "");
        db.Add(null, "x");
        db.Add(null, "x");
        db.Add(null, "y");
        Assert.AreEqual(2, db.Store.RecentByIp("x", 60));
        Assert.AreEqual(0, db.Store.RecentByIp("z", 60));
    }

    [TestMethod]
    [DataRow("none", "<p>a</p>", false, "approved")]
    [DataRow("all", "<p>a</p>", false, "pending")]
    [DataRow("all", "<p>a</p>", true, "approved")]
    [DataRow("links", """<p><a href="https://a">a</a></p>""", false, "approved")]
    [DataRow("links", """<p><a href="https://a">a</a><a href="https://b">b</a><a href="https://c">c</a></p>""", false, "pending")]
    public void 承認待ちにするか(string moderation, string html, bool admin, string want) =>
        Assert.AreEqual(want, Spam.DecideStatus(html, admin, new CommentSettings { Moderation = moderation }));

    [TestMethod]
    [DataRow("/blog/a/#yosegaki-admin", true)]
    [DataRow("/", true)]
    [DataRow("//evil.example", false)]
    [DataRow("/\\evil.example", false)]
    [DataRow("/\t/evil.example", false)]
    [DataRow("/\n/evil.example", false)]
    [DataRow("/a\\b", false)]
    [DataRow("https://evil.example/", false)]
    [DataRow("", false)]
    [DataRow(null, false)]
    public void ログインの戻り先はこのサイトのパスだけ(string? path, bool want) => Assert.AreEqual(want, Oidc.LocalPath(path));

    sealed record Golden(string Md, string Html, int Links, string HtmlImages);

    static readonly Golden[] Cases = JsonSerializer.Deserialize<Golden[]>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Comments", "markdown-golden.json")),
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower })!;

    // yosegaki の Bun 版 (marked + sanitize-html) との認めた違い (鍵は Markdown を JSON にしたもの)
    static readonly HashSet<string> KnownDiffs =
    [
        // marked は裸のメールアドレスを mailto: のリンクにする。Markdig はしない
        JsonSerializer.Serialize("a@example.com"),
        // marked は ASCII でないドメインを自動リンクにしない。Markdig は Punycode にしてリンクにする
        JsonSerializer.Serialize("http://例え.jp/パス"),
        // 最後の行の末尾の空白を marked は残し、Markdig は落とす (表示は同じ)
        JsonSerializer.Serialize("line with trailing spaces   "),
    ];

    /// <summary>Markdown の描き方と消毒は yosegaki の頃の正解 (markdown-golden.json) と同じ</summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Markdownはyosegakiと同じに描く(bool allowImages)
    {
        var markdown = new CommentMarkdown(allowImages);
        var unexpected = new List<string>();
        foreach (var c in Cases)
        {
            var html = markdown.Render(c.Md);
            if (html != (allowImages ? c.HtmlImages : c.Html) || (!allowImages && CommentMarkdown.CountLinks(html) != c.Links))
            {
                var key = JsonSerializer.Serialize(c.Md);
                if (!KnownDiffs.Contains(key)) unexpected.Add($"{key}\n  want {JsonSerializer.Serialize(allowImages ? c.HtmlImages : c.Html)}\n  got  {JsonSerializer.Serialize(html)}");
            }
        }
        Assert.IsEmpty(unexpected, string.Join("\n", unexpected));
    }
}
