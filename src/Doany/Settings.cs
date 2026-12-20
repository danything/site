using Doany.Corp;

namespace Doany;

/// <summary>設定。すべて環境変数で、起動時に一度だけ読む</summary>
public sealed record Settings
{
    /// <summary>待ち受けるところ (PORT。既定 8080)</summary>
    public string Urls { get; init; } = "http://0.0.0.0:8080";
    /// <summary>wwwroot (static/ と assets/) の場所</summary>
    public string WebRoot { get; init; } = Path.Combine(AppContext.BaseDirectory, "wwwroot");
    public ContactEnv Contact { get; init; } = new(null, null, null);
    /// <summary>Cloudflare Turnstile の「doany.io」ウィジェット (公開値。yosegaki と同じ)。手元ではテスト用のキー (1x00000000000000000000AA) にする</summary>
    public string TurnstileSiteKey { get; init; } = "0x4AAAAAAEoiKxn884OxoH4h";
    /// <summary>外へ出る HTTP (Turnstile・Twenty・webhook)。テストは差し替える</summary>
    public HttpMessageHandler? Handler { get; init; }
    public TimeProvider Time { get; init; } = TimeProvider.System;
    /// <summary>ブログの記事 (リポジトリ直下の blog/。イメージでは実行ファイルの隣)</summary>
    public string BlogRoot { get; init; } = Path.Combine(AppContext.BaseDirectory, "blog");
    /// <summary>下書きを見る鍵 (BLOG_PREVIEW_TOKEN)。無ければ下書きは見られない</summary>
    public string? BlogPreviewToken { get; init; }
    /// <summary>GitHub カードの数字を取るトークン (BLOG_GITHUB_TOKEN。権限なし。無ければ IP ごとの 60 回/時)</summary>
    public string? BlogGitHubToken { get; init; }
    /// <summary>コメントの数を聞く yosegaki (BLOG_COMMENTS_URL。既定 https://yk.doany.io)</summary>
    public string BlogCommentsUrl { get; init; } = "https://yk.doany.io";
    /// <summary>コメントの数と GitHub カードを裏で取り直す (テストは止める)</summary>
    public bool BlogRefresh { get; init; } = true;

    /// <summary>
    /// PORT・CONTACT_WEBHOOK_URL・TWENTY_API_KEY (無ければ Twenty を使わない)・TWENTY_URL (既定 https://t.doany.io)・
    /// TWENTY_ASSIGNEE_ID (タスクの担当。任意)・TURNSTILE_SECRET・TURNSTILE_SITE_KEY・BLOG_PREVIEW_TOKEN・BLOG_GITHUB_TOKEN・BLOG_COMMENTS_URL
    /// </summary>
    public static Settings FromEnvironment(Func<string, string?> env)
    {
        string? Get(string name) => env(name) is { Length: > 0 } v ? v : null;
        var settings = new Settings
        {
            Urls = $"http://0.0.0.0:{Get("PORT") ?? "8080"}",
            BlogPreviewToken = Get("BLOG_PREVIEW_TOKEN"),
            BlogGitHubToken = Get("BLOG_GITHUB_TOKEN"),
            BlogCommentsUrl = Get("BLOG_COMMENTS_URL") ?? "https://yk.doany.io",
            Contact = new(
                Get("CONTACT_WEBHOOK_URL"),
                Get("TWENTY_API_KEY") is { } key ? new(Get("TWENTY_URL") ?? "https://t.doany.io", key, Get("TWENTY_ASSIGNEE_ID")) : null,
                Get("TURNSTILE_SECRET")),
        };
        return Get("TURNSTILE_SITE_KEY") is { } siteKey ? settings with { TurnstileSiteKey = siteKey } : settings;
    }
}
