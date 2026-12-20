using System.Globalization;

namespace Doany.Comments;

/// <summary>
/// ブログのコメント (旧 yosegaki) の設定。<see cref="Settings.FromEnvironment"/> が環境変数から読む。
/// DbPath が無ければコメントは止まる (欄は出さない)
/// </summary>
public sealed record CommentSettings
{
    /// <summary>SQLite のパス (COMMENTS_DB)。ディレクトリは無ければ作る</summary>
    public string? DbPath { get; init; }
    /// <summary>管理者のトークンの署名と IP のハッシュの鍵 (COMMENTS_SECRET)。無ければ起動ごとに乱数 (再起動でログアウトする)</summary>
    public string Secret { get; init; } = Guid.NewGuid().ToString();
    /// <summary>管理者の表示名と、新着を受け取るメール</summary>
    public string AdminName { get; init; } = "ruk";
    public string AdminEmail { get; init; } = "";
    /// <summary>管理者のトークンの有効期間 (日)</summary>
    public int AdminTokenDays { get; init; } = 7;

    /// <summary>none: 承認なしで公開 / links: リンクが MaxLinks より多いものだけ承認待ち / all: 全部承認待ち (COMMENTS_MODERATION)</summary>
    public string Moderation { get; init; } = "none";
    public int MaxLinks { get; init; } = 2;
    public int MaxLength { get; init; } = 4000;
    /// <summary>同じ IP から RateLimitWindow 秒の間に投稿できる件数 (COMMENTS_RATE_LIMIT)</summary>
    public int RateLimitMax { get; init; } = 5;
    public int RateLimitWindow { get; init; } = 600;
    /// <summary>投稿者本人が編集・削除できる時間 (分)</summary>
    public int OwnerEditMinutes { get; init; } = 60;

    public SmtpSettings Smtp { get; init; } = new();
    public OidcSettings Oidc { get; init; } = new();

    public sealed record SmtpSettings
    {
        public string Host { get; init; } = "";
        public int Port { get; init; } = 587;
        public string User { get; init; } = "";
        public string Pass { get; init; } = "";
        public string From { get; init; } = "";
    }

    /// <summary>管理者は OIDC でだけログインする。Issuer・ClientId・ClientSecret が揃うと有効。通すのは AdminGroups (groups / roles クレーム)</summary>
    public sealed record OidcSettings
    {
        public string Issuer { get; init; } = "";
        public string ClientId { get; init; } = "";
        public string ClientSecret { get; init; } = "";
        public string[] AdminGroups { get; init; } = [];
        public bool Enabled => Issuer != "" && ClientId != "" && ClientSecret != "";
    }

    /// <summary>
    /// COMMENTS_DB・COMMENTS_SECRET・COMMENTS_ADMIN_EMAIL・COMMENTS_MODERATION・COMMENTS_MAX_LINKS・COMMENTS_RATE_LIMIT・
    /// OIDC_ISSUER・OIDC_CLIENT_ID・OIDC_CLIENT_SECRET・OIDC_ADMIN_GROUPS・SMTP_HOST・SMTP_PORT・SMTP_USER・SMTP_PASS・SMTP_FROM
    /// </summary>
    public static CommentSettings FromEnvironment(Func<string, string?> get)
    {
        int Int(string name, int fallback) => get(name) is { Length: > 0 } raw
            ? int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : throw new InvalidOperationException($"{name} は整数で指定する: {raw}")
            : fallback;
        string[] List(string name) => (get(name) ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var moderation = get("COMMENTS_MODERATION") is { Length: > 0 } m ? m : "none";
        if (moderation is not ("none" or "links" or "all")) throw new InvalidOperationException($"COMMENTS_MODERATION は none | links | all: {moderation}");
        var defaults = new CommentSettings();
        return new CommentSettings
        {
            DbPath = get("COMMENTS_DB") is { Length: > 0 } db ? db : null,
            Secret = get("COMMENTS_SECRET") is { Length: > 0 } s ? s : defaults.Secret,
            AdminEmail = get("COMMENTS_ADMIN_EMAIL") ?? "",
            Moderation = moderation,
            MaxLinks = Int("COMMENTS_MAX_LINKS", defaults.MaxLinks),
            RateLimitMax = Int("COMMENTS_RATE_LIMIT", defaults.RateLimitMax),
            Smtp = new SmtpSettings
            {
                Host = get("SMTP_HOST") ?? "",
                Port = Int("SMTP_PORT", 587),
                User = get("SMTP_USER") ?? "",
                Pass = get("SMTP_PASS") ?? "",
                From = get("SMTP_FROM") ?? "",
            },
            Oidc = new OidcSettings
            {
                Issuer = (get("OIDC_ISSUER") ?? "").TrimEnd('/'),
                ClientId = get("OIDC_CLIENT_ID") ?? "",
                ClientSecret = get("OIDC_CLIENT_SECRET") ?? "",
                AdminGroups = List("OIDC_ADMIN_GROUPS"),
            },
        };
    }
}
