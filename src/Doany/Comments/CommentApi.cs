using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Doany.Corp;

namespace Doany.Comments;

public sealed record ErrorBody(string Error, string Message);
public sealed record CommentEnvelope(PublicComment Comment);
public sealed record FeedBody(List<PublicComment> Comments, long? NextBefore);
/// <summary>一覧。AdminName はログインしている管理者の名前 (していなければ null)</summary>
public sealed record ListBody(List<PublicComment> Comments, long Total, long Count, string? AdminName);
public sealed record PreviewBody(string BodyHtml);
public sealed record Accepted(bool Ok);

// 応答の JSON は snake_case (yosegaki と同じ)。反射を使わないようにソース生成で書く
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(ErrorBody))]
[JsonSerializable(typeof(CommentEnvelope))]
[JsonSerializable(typeof(FeedBody))]
[JsonSerializable(typeof(ListBody))]
[JsonSerializable(typeof(PreviewBody))]
[JsonSerializable(typeof(LikeResult))]
[JsonSerializable(typeof(DeleteResult))]
[JsonSerializable(typeof(Accepted))]
public sealed partial class CommentJson : JsonSerializerContext;

/// <summary>記事 1 本のスレッド (コメントを書ける記事)。Key は yosegaki の頃からのスレッドの鍵</summary>
public sealed record CommentThread(string Key, string Title, string Url);

/// <summary>
/// コメントの API (/api/comments の下) と管理者のログイン (/blog/comments/login・callback)。画面は comments.ts。
/// 同じオリジンから fetch するだけなので CORS は無い。書き込み (GET・HEAD 以外) は Origin がこのサイトのものだけ受ける (CSRF)。
/// 管理者は HttpOnly・SameSite=Strict の Cookie で見分ける
/// <list type="bullet">
/// <item>GET /api/comments?page=&amp;sort=&amp;offset=: 記事の一覧 (返信も同じ配列に平らに入る)。POST: 書く</item>
/// <item>PATCH・DELETE /api/comments/{id}: 直す・消す (本人は期限内、管理者はいつでも)。PUT /api/comments/{id}/like。POST /api/comments/{id}/approve (管理者)</item>
/// <item>POST /api/comments/preview: Markdown を描いて返す</item>
/// <item>GET /api/comments/feed/{recent|mine|replies|pending|search}?before=&amp;q=: 通知の欄 (pending と search は管理者)</item>
/// <item>DELETE /api/comments/session: 管理者のログアウト</item>
/// </list>
/// </summary>
public sealed partial class CommentApi(
    CommentSettings settings, CommentStore store, Auth auth, CommentMarkdown markdown, Notifier notifier, Oidc oidc,
    Func<string, string?, CancellationToken, Task<bool>>? turnstile, Func<string, CommentThread?> findThread, Action changed, ILogger logger)
{
    public const string AdminCookie = "ysg_admin";
    const string Prefix = "/api/comments";
    const int PageSize = 50;
    const int FeedSize = 20;

    static readonly CommentJson Json = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        // application/json で返すだけなので日本語と < > & はそのまま書く
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"^https?://\S+$")]
    private static partial Regex WebsitePattern();

    /// <summary>このサイトのオリジン。本番 (doany.io) は前段が https を外しているので定数、ほか (手元・テスト) は受けたままの形</summary>
    public static string SelfOrigin(HttpContext http)
    {
        var host = http.Request.Host;
        return host.Host.Equals(new Uri(Site.Origin).Host, StringComparison.OrdinalIgnoreCase) && host.Port is null
            ? Site.Origin
            : $"{http.Request.Scheme}://{host}";
    }

    /// <summary>見ている人。X-Visitor (画面の乱数) と管理者の Cookie</summary>
    public Viewer ViewerOf(HttpContext http)
    {
        string? visitor = http.Request.Headers["X-Visitor"] is [{ } v] ? v : null;
        return new Viewer(Auth.VisitorHash(visitor), auth.VerifyAdminToken(http.Request.Cookies[AdminCookie], CommentStore.Now()));
    }

    /// <summary>コメントのもの (/api/comments・/blog/comments/) なら答えて true</summary>
    public async Task<bool> Handle(HttpContext http)
    {
        var path = http.Request.Path.Value ?? "/";
        if (path.StartsWith(Oidc.Prefix + "/", StringComparison.Ordinal))
        {
            var tail = path[(Oidc.Prefix.Length + 1)..];
            if (tail is not ("login" or "callback")) return false;
            if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method))
            {
                http.Response.StatusCode = 405;
                http.Response.Headers.Allow = "GET, HEAD";
                return true;
            }
            await (tail == "login" ? Login(http) : Callback(http));
            return true;
        }
        if (path != Prefix && !path.StartsWith(Prefix + "/", StringComparison.Ordinal)) return false;

        http.Response.Headers.CacheControl = "no-store";
        try
        {
            var method = http.Request.Method;
            var read = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);
            // ブラウザは fetch の POST・PUT・PATCH・DELETE に必ず Origin を付ける。よそのページからの書き込みを通さない
            if (!read && (string?)http.Request.Headers.Origin != SelfOrigin(http))
                throw new ApiException(403, "forbidden", "このページからは書き込めない");
            // 本文は 4000 字のコメントと少しの項目だけ。超えたら読むときに 413
            if (http.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                limit.MaxRequestBodySize = 64 * 1024;
            var segments = path[Prefix.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
            await (segments switch
            {
                [] when read => List(http),
                [] when HttpMethods.IsPost(method) => Create(http),
                ["preview"] when HttpMethods.IsPost(method) => Preview(http),
                ["session"] when HttpMethods.IsDelete(method) => Logout(http),
                ["feed", var kind] when read => FeedOf(http, kind),
                [var id] when HttpMethods.IsPatch(method) => Edit(http, Http.IdParam(id)),
                [var id] when HttpMethods.IsDelete(method) => Delete(http, Http.IdParam(id)),
                [var id, "like"] when HttpMethods.IsPut(method) => Like(http, Http.IdParam(id)),
                [var id, "approve"] when HttpMethods.IsPost(method) => Approve(http, Http.IdParam(id)),
                [] or ["preview"] or ["session"] or ["feed", _] or [_] or [_, "like" or "approve"] => throw new ApiException(405, "method_not_allowed", "このメソッドは受けない"),
                _ => throw NotFound(),
            });
        }
        catch (ApiException e) when (!http.Response.HasStarted)
        {
            await Write(http, new ErrorBody(e.Code, e.Message), Json.ErrorBody, e.Status);
        }
        catch (BadHttpRequestException e) when (!http.Response.HasStarted)
        {
            await Write(http, new ErrorBody("bad_request", e.Message), Json.ErrorBody, e.StatusCode);
        }
        return true;
    }

    internal static ApiException NotFound() => new(404, "not_found", "見つからない");

    static Task Write<T>(HttpContext http, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, int status = 200)
    {
        http.Response.StatusCode = status;
        http.Response.ContentType = "application/json; charset=utf-8";
        return HttpMethods.IsHead(http.Request.Method) ? Task.CompletedTask : JsonSerializer.SerializeAsync(http.Response.Body, value, type, http.RequestAborted);
    }

    Viewer AdminViewer(HttpContext http)
    {
        var viewer = ViewerOf(http);
        return viewer.Admin ? viewer : throw new ApiException(403, "forbidden", "管理者のみ");
    }

    CommentThread ThreadOf(string? key) =>
        findThread(key ?? throw new ApiException(400, "bad_request", "page は必須")) ?? throw new ApiException(400, "bad_request", "page はコメントを書ける記事ではない");

    Task List(HttpContext http)
    {
        var q = http.Request.Query;
        var thread = ThreadOf(q["page"]);
        var sort = ((string?)q["sort"] ?? "newest") switch
        {
            "newest" => Sort.Newest,
            "oldest" => Sort.Oldest,
            "popular" => Sort.Popular,
            _ => throw new ApiException(400, "bad_request", "sort が不正"),
        };
        var viewer = ViewerOf(http);
        var list = store.ListPage(thread.Key, sort, PageSize, (int)Http.IntParam(q["offset"], 0, 0, 1_000_000), viewer);
        return Write(http, new ListBody(list.Comments, list.Total, list.Count, viewer.Admin ? settings.AdminName : null), Json.ListBody);
    }

    async Task Create(HttpContext http)
    {
        using var doc = await Http.ReadObject(http.Request);
        var data = doc.RootElement;
        var viewer = ViewerOf(http);

        // ハニーポット。人間には見えないので埋まっていたら bot。保存もせず、成功したように見せる
        if (Http.Field(data, "hp") is { ValueKind: JsonValueKind.String } hp && hp.GetString() != "")
        {
            await Write(http, new Accepted(true), Json.Accepted, 202);
            return;
        }

        var thread = ThreadOf(Http.Str(data, "page", 2000, "page", true));
        var name = Http.Str(data, "name", 50, "name", true);
        var email = Http.Str(data, "email", 254, "email");
        if (email != "" && !EmailPattern().IsMatch(email)) throw new ApiException(400, "bad_request", "email の形式が不正");
        var website = Http.Str(data, "website", 200, "website");
        if (website != "" && !WebsitePattern().IsMatch(website)) throw new ApiException(400, "bad_request", "website は http(s) の URL");
        var bodyMd = Http.Str(data, "body", settings.MaxLength, "body", true);

        long? parentId = null, rootId = null;
        if (Http.Field(data, "parent_id") is { ValueKind: not JsonValueKind.Null } rawParent)
        {
            if (!rawParent.TryGetInt64(out var pid)) throw new ApiException(400, "bad_request", "parent_id が不正");
            var parent = store.GetComment(pid, viewer);
            if (parent is null || parent.PageKey != thread.Key || parent.Status != "approved")
                throw new ApiException(400, "bad_request", "返信先が存在しない");
            parentId = parent.Id;
            rootId = parent.RootId ?? parent.Id;
        }

        var clientIp = Contact.ClientIp(http) ?? "";
        var ip = auth.IpHash(clientIp);
        if (!viewer.Admin && store.RecentByIp(ip, settings.RateLimitWindow) >= settings.RateLimitMax)
            throw new ApiException(429, "rate_limited", "投稿が多すぎる。しばらく待つ");
        // 入力の検証を全部通ってから照会する。トークンは一度しか使えない
        if (!viewer.Admin && turnstile is not null)
        {
            if (Http.Field(data, "turnstile") is not { ValueKind: JsonValueKind.String } t || t.GetString() is not { Length: > 0 and <= 2048 } token)
                throw new ApiException(403, "turnstile_required", "人間であることの確認が必要");
            if (!await turnstile(token, clientIp == "" ? null : clientIp, http.RequestAborted))
                throw new ApiException(403, "turnstile_failed", "確認に失敗した。もう一度送る");
        }

        var bodyHtml = markdown.Render(bodyMd);
        if (bodyHtml == "") throw new ApiException(400, "bad_request", "body が空");
        var status = Spam.DecideStatus(bodyHtml, viewer.Admin, settings);

        store.UpsertPage(thread.Key, thread.Title, thread.Url);
        string? ua = http.Request.Headers.UserAgent is [{ } u] ? u : null;
        var adminEmail = viewer.Admin && settings.AdminEmail != "" ? settings.AdminEmail : null;
        var row = store.Insert(new NewComment(
            thread.Key, parentId, rootId, name,
            email != "" ? email : adminEmail,
            email != "" ? Auth.EmailHash(email) : adminEmail is null ? null : Auth.EmailHash(adminEmail),
            website != "" ? website : null,
            bodyMd, bodyHtml, status, viewer.Visitor, ip,
            ua is null ? null : ua.Length > 300 ? ua[..300] : ua,
            viewer.Admin,
            Http.Field(data, "notify") is { ValueKind: JsonValueKind.True } && email != ""), viewer);
        notifier.OnCreated(row);
        changed();
        await Write(http, new CommentEnvelope(store.ToPublic(row, viewer)), Json.CommentEnvelope, 201);
    }

    /// <summary>本人 (期限内) か管理者だけが触れる</summary>
    Viewer Editable(HttpContext http, long id)
    {
        var viewer = ViewerOf(http);
        var row = store.GetComment(id, viewer) ?? throw NotFound();
        return store.ToPublic(row, viewer).CanEdit ? viewer : throw new ApiException(403, "forbidden", "このコメントは編集できない");
    }

    async Task Edit(HttpContext http, long id)
    {
        var viewer = Editable(http, id);
        using var doc = await Http.ReadObject(http.Request);
        var bodyMd = Http.Str(doc.RootElement, "body", settings.MaxLength, "body", true);
        var bodyHtml = markdown.Render(bodyMd);
        if (bodyHtml == "") throw new ApiException(400, "bad_request", "body が空");
        var row = store.Update(id, new CommentPatch(bodyMd, bodyHtml, null, false, null), viewer);
        changed();
        await Write(http, new CommentEnvelope(store.ToPublic(row, viewer)), Json.CommentEnvelope);
    }

    Task Delete(HttpContext http, long id)
    {
        Editable(http, id);
        var result = store.Delete(id);
        changed();
        return Write(http, result, Json.DeleteResult);
    }

    /// <summary>{value: true|false}。同じ値を何度送っても結果は同じ</summary>
    async Task Like(HttpContext http, long id)
    {
        var viewer = ViewerOf(http);
        var visitor = viewer.Visitor ?? throw new ApiException(400, "bad_request", "X-Visitor が必要");
        if (store.GetComment(id, viewer)?.Status != "approved") throw NotFound();
        using var doc = await Http.ReadObject(http.Request);
        var result = store.SetLike(id, visitor, Http.Field(doc.RootElement, "value") is not { ValueKind: JsonValueKind.False });
        changed();
        await Write(http, result, Json.LikeResult);
    }

    Task Approve(HttpContext http, long id)
    {
        var viewer = AdminViewer(http);
        var before = store.GetComment(id, viewer) ?? throw NotFound();
        var row = store.Approve(id, viewer);
        if (before.Status == "pending")
        {
            notifier.OnApproved(row);
            changed();
        }
        return Write(http, new CommentEnvelope(store.ToPublic(row, viewer)), Json.CommentEnvelope);
    }

    async Task Preview(HttpContext http)
    {
        using var doc = await Http.ReadObject(http.Request);
        await Write(http, new PreviewBody(markdown.Render(Http.Str(doc.RootElement, "body", settings.MaxLength, "body"))), Json.PreviewBody);
    }

    /// <summary>サイト全体の新着・自分が書いたもの (承認待ちも)・自分への返信・承認待ち・検索。?before=&lt;id&gt; で続き</summary>
    Task FeedOf(HttpContext http, string kind)
    {
        var q = http.Request.Query;
        var before = (string?)q["before"];
        var feed = new CommentStore.Feed(
            string.IsNullOrEmpty(before) ? null : Http.IntParam(before, 0, 1, long.MaxValue),
            FeedSize,
            kind is "pending" or "search" ? AdminViewer(http) : ViewerOf(http));
        var list = kind switch
        {
            "recent" => store.Recent(feed),
            "mine" => store.Mine(feed),
            "replies" => store.RepliesToMe(feed),
            "pending" => store.Pending(feed),
            "search" => store.Search(SearchText(q["q"]), null, feed),
            _ => throw NotFound(),
        };
        return Write(http, new FeedBody(list, list.Count > 0 ? list[^1].Id : null), Json.FeedBody);
    }

    static string SearchText(string? q)
    {
        var text = Http.JsTrim(q ?? "");
        return text.Length > 200 ? text[..200] : text;
    }

    Task Logout(HttpContext http)
    {
        http.Response.Cookies.Delete(AdminCookie, new CookieOptions { Path = "/" });
        return Write(http, new Accepted(true), Json.Accepted);
    }

    /// <summary>?return=&lt;記事のパス&gt;。IdP へ飛ばす</summary>
    async Task Login(HttpContext http)
    {
        try
        {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Redirect(await oidc.LoginUrl(http));
        }
        catch (ApiException e)
        {
            await Page(http, e.Status, e.Message);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "管理者のログインを始められなかった");
            await Page(http, 500, "ログインを始められなかった");
        }
    }

    /// <summary>IdP から戻ってくる。管理者の Cookie を付けて記事へ戻す</summary>
    async Task Callback(HttpContext http)
    {
        try
        {
            var r = await oidc.HandleCallback(http);
            http.Response.Cookies.Append(AdminCookie, r.Token, new CookieOptions
            {
                Path = "/",
                HttpOnly = true,
                // 書き込みは Origin でも見ているが、よそのページから Cookie 付きで呼ばせない
                SameSite = SameSiteMode.Strict,
                Secure = SelfOrigin(http).StartsWith("https:", StringComparison.Ordinal),
                Expires = DateTimeOffset.FromUnixTimeMilliseconds(r.ExpiresAt),
            });
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Redirect(r.Return);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            if (e is not ApiException) logger.LogError(e, "管理者のログインに失敗した");
            await Page(http, e is ApiException a ? a.Status : 500, e is ApiException b ? b.Message : "ログインに失敗した");
        }
    }

    static Task Page(HttpContext http, int status, string message)
    {
        http.Response.StatusCode = status;
        http.Response.ContentType = "text/plain; charset=utf-8";
        http.Response.Headers.CacheControl = "no-store";
        return http.Response.WriteAsync(message + "\n");
    }
}
