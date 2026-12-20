using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Doany.Comments;

/// <summary>
/// 管理者の OIDC ログイン (認可コード + PKCE)。コメント欄のボタンが
/// /blog/comments/login へ移り、/blog/comments/callback が管理者の Cookie を付けて元の記事へ戻す。
/// id_token は token endpoint から TLS で直接受け取るので署名は見ない (OIDC Core 3.1.3.7)。
/// 代わりに aud / iss / exp / nonce を <see cref="Admit"/> で確かめる
/// </summary>
public sealed class Oidc(HttpClient http, CommentSettings settings, Auth auth)
{
    public sealed record Discovery(string AuthorizationEndpoint, string TokenEndpoint, string Issuer);

    /// <summary>state などは署名付き Cookie に入れる。サーバに状態を持たない</summary>
    public sealed record Pending(string State, string Nonce, string Verifier, string Return, long Exp);

    public sealed record LoginResult(string Token, long ExpiresAt, string Return);

    const string Cookie = "ysg_oidc";
    /// <summary>ログインの行き来の道 (login・callback)。state の Cookie もこの下だけに送らせる</summary>
    public const string Prefix = "/blog/comments";

    readonly SemaphoreSlim discoveryLock = new(1, 1);
    Discovery? discovery;

    /// <summary>
    /// 署名を見ない以上、相手と TLS で話していること自体が根拠になる。
    /// discovery が言ってきた URL をそのまま信じないで、https か確かめる
    /// </summary>
    static void AssertTls(string raw, string name)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var url))
            throw new InvalidOperationException($"discovery の {name} が URL ではない: {raw}");
        var local = url.Host is "localhost" or "127.0.0.1" or "[::1]" or "::1";
        if (url.Scheme != "https" && !local)
            throw new InvalidOperationException($"discovery の {name} が https ではない: {raw}");
    }

    async Task<Discovery> Discover(CancellationToken cancel)
    {
        if (discovery is { } d) return d;
        await discoveryLock.WaitAsync(cancel);
        try
        {
            if (discovery is { } again) return again;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            using var res = await http.GetAsync($"{settings.Oidc.Issuer}/.well-known/openid-configuration", timeout.Token);
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"discovery {(int)res.StatusCode}");
            var found = await JsonSerializer.DeserializeAsync(await res.Content.ReadAsStreamAsync(timeout.Token), OidcJson.Default.Discovery, timeout.Token)
                ?? throw new InvalidOperationException("discovery が空");
            AssertTls(found.TokenEndpoint, "token_endpoint");
            AssertTls(found.AuthorizationEndpoint, "authorization_endpoint");
            // 失敗したものは持たない (次のログインでやり直す)
            return discovery = found;
        }
        finally
        {
            discoveryLock.Release();
        }
    }

    string Sign(string payload) =>
        Base64Url.EncodeToString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(settings.Secret), Encoding.UTF8.GetBytes($"oidc:{payload}")));

    static string Random(int bytes) => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(bytes));

    void SetPending(HttpContext ctx, Pending p, bool secure)
    {
        var payload = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(p, OidcJson.Default.Pending));
        ctx.Response.Cookies.Append(Cookie, $"{payload}.{Sign(payload)}", new CookieOptions
        {
            Path = Prefix,
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = secure,
            MaxAge = TimeSpan.FromSeconds(600),
        });
    }

    Pending? TakePending(HttpContext ctx, long now)
    {
        var raw = ctx.Request.Cookies[Cookie];
        ctx.Response.Cookies.Delete(Cookie, new CookieOptions { Path = Prefix });
        if (raw is null) return null;
        var dot = raw.IndexOf('.', StringComparison.Ordinal);
        if (dot < 0) return null;
        var payload = raw[..dot];
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(raw[(dot + 1)..]), Encoding.UTF8.GetBytes(Sign(payload))))
            return null;
        try
        {
            var p = JsonSerializer.Deserialize(Base64Url.DecodeFromChars(payload), OidcJson.Default.Pending);
            return p is not null && p.Exp > now ? p : null;
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// このサイトの中のパス (/ で始まり、// で始まらず、\ と制御文字を含まない) か。ほかへは戻さない (開いたリダイレクトにしない)。
    /// ブラウザは URL のタブ・改行を落とし、\ を / と読むので、/\t/evil や /\evil もよそへ行ける
    /// </summary>
    public static bool LocalPath(string? path) =>
        path is ['/', ..] && !path.StartsWith("//", StringComparison.Ordinal) && !path.Contains('\\', StringComparison.Ordinal) && !path.Any(char.IsControl);

    /// <summary>IdP へ飛ばす URL。戻り先 (?return=) は記事のパスだけ</summary>
    public async Task<string> LoginUrl(HttpContext ctx)
    {
        if (!settings.Oidc.Enabled) throw new ApiException(404, "not_found", "OIDC は無効");
        var self = CommentApi.SelfOrigin(ctx);
        var back = (string?)ctx.Request.Query["return"];
        if (!LocalPath(back)) throw new ApiException(400, "bad_request", "return が不正");
        var d = await Discover(ctx.RequestAborted);
        var verifier = Random(32);
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(verifier)));
        var p = new Pending(Random(16), Random(16), verifier, back!, CommentStore.Now() + 600_000);
        SetPending(ctx, p, self.StartsWith("https:", StringComparison.Ordinal));
        var q = Form([
            new("response_type", "code"),
            new("client_id", settings.Oidc.ClientId),
            new("redirect_uri", $"{self}{Prefix}/callback"),
            new("scope", "openid profile email"),
            new("state", p.State),
            new("nonce", p.Nonce),
            new("code_challenge", challenge),
            new("code_challenge_method", "S256"),
        ]);
        return $"{d.AuthorizationEndpoint}?{q}";
    }

    /// <summary>URLSearchParams#toString と同じ書き方 (空白は +、英数字と *-._ 以外は %XX)</summary>
    internal static string Form(IEnumerable<KeyValuePair<string, string>> pairs)
    {
        static string Encode(string s)
        {
            var sb = new StringBuilder();
            foreach (var b in Encoding.UTF8.GetBytes(s))
            {
                if (b == ' ') sb.Append('+');
                else if (char.IsAsciiLetterOrDigit((char)b) || b is (byte)'*' or (byte)'-' or (byte)'.' or (byte)'_') sb.Append((char)b);
                else sb.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
        return string.Join('&', pairs.Select(p => $"{Encode(p.Key)}={Encode(p.Value)}"));
    }

    static IEnumerable<string> Strings(JsonElement claims, string name)
    {
        if (!claims.TryGetProperty(name, out var v)) return [];
        if (v.ValueKind == JsonValueKind.String) return [v.GetString()!];
        return v.ValueKind == JsonValueKind.Array
            ? [.. v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)]
            : [];
    }

    static string? StringClaim(JsonElement claims, string name) =>
        claims.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>id_token の中身。token endpoint から TLS で直接受け取ったものにだけ使う (署名は見ない)</summary>
    public static JsonDocument ClaimsOf(string jwt)
    {
        var parts = jwt.Split('.');
        if (parts.Length < 2 || parts[1].Length == 0) throw new ApiException(401, "unauthorized", "id_token の形が違う");
        try
        {
            var doc = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc;
            doc.Dispose();
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
        }
        throw new ApiException(401, "unauthorized", "id_token を読めない");
    }

    /// <summary>
    /// 署名を見ない分、中身は自分で確かめる。ここを緩めると、別のアプリ宛てや期限切れのトークンで管理者になれてしまう
    /// </summary>
    public static void Admit(JsonElement claims, string issuer, string clientId, string nonce, long now)
    {
        var aud = Strings(claims, "aud").ToList();
        if (!aud.Contains(clientId)) throw new ApiException(401, "unauthorized", "このアプリ宛ての id_token ではない");
        // aud が複数あるときは azp が自分を指していること
        if (aud.Count > 1 && StringClaim(claims, "azp") != clientId)
            throw new ApiException(401, "unauthorized", "azp がこのアプリではない");
        if (StringClaim(claims, "iss") != issuer) throw new ApiException(401, "unauthorized", "issuer が一致しない");
        if (StringClaim(claims, "nonce") != nonce) throw new ApiException(401, "unauthorized", "nonce が一致しない");
        if (!claims.TryGetProperty("exp", out var exp) || exp.ValueKind != JsonValueKind.Number || exp.GetDouble() * 1000 < now)
            throw new ApiException(401, "unauthorized", "id_token の期限が切れている");
    }

    /// <summary>groups / roles クレームに管理者のグループ (Entra のアプリロール) が入っているか</summary>
    public static bool Allowed(JsonElement claims, IReadOnlyList<string> adminGroups)
    {
        var groups = Strings(claims, "groups").Concat(Strings(claims, "roles")).Select(g => g.ToLowerInvariant()).ToHashSet();
        return adminGroups.Any(g => groups.Contains(g.ToLowerInvariant()));
    }

    public async Task<LoginResult> HandleCallback(HttpContext ctx)
    {
        if (!settings.Oidc.Enabled) throw new ApiException(404, "not_found", "OIDC は無効");
        var pending = TakePending(ctx, CommentStore.Now());
        var q = ctx.Request.Query;
        var code = (string?)q["code"];
        var state = (string?)q["state"];
        if ((string?)q["error"] is { Length: > 0 } err)
            throw new ApiException(401, "unauthorized", (string?)q["error_description"] ?? err);
        if (pending is null || string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state) || state != pending.State)
            throw new ApiException(400, "bad_request", "ログインの続きではない。もう一度やり直す");

        var d = await Discover(ctx.RequestAborted);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var res = await http.PostAsync(d.TokenEndpoint, new StringContent(Form([
            new("grant_type", "authorization_code"),
            new("code", code),
            new("redirect_uri", $"{CommentApi.SelfOrigin(ctx)}{Prefix}/callback"),
            new("client_id", settings.Oidc.ClientId),
            new("client_secret", settings.Oidc.ClientSecret),
            new("code_verifier", pending.Verifier),
        ]), Encoding.UTF8, "application/x-www-form-urlencoded"), timeout.Token);
        using var tokens = await JsonDocument.ParseAsync(await res.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
        var idToken = tokens.RootElement.ValueKind == JsonValueKind.Object ? StringClaim(tokens.RootElement, "id_token") : null;
        if (!res.IsSuccessStatusCode || string.IsNullOrEmpty(idToken))
        {
            var description = tokens.RootElement.ValueKind == JsonValueKind.Object ? StringClaim(tokens.RootElement, "error_description") : null;
            throw new ApiException(401, "unauthorized", description ?? "トークンを取れなかった");
        }

        using var claims = ClaimsOf(idToken);
        Admit(claims.RootElement, d.Issuer, settings.Oidc.ClientId, pending.Nonce, CommentStore.Now());
        if (!Allowed(claims.RootElement, settings.Oidc.AdminGroups))
            throw new ApiException(403, "forbidden", "このアカウントは管理者ではない");
        var exp = CommentStore.Now() + settings.AdminTokenDays * 86_400_000L;
        return new LoginResult(auth.IssueAdminToken(exp), exp, pending.Return);
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(Oidc.Discovery))]
[JsonSerializable(typeof(Oidc.Pending))]
public sealed partial class OidcJson : JsonSerializerContext;
