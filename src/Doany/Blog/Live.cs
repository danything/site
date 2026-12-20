using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;

namespace Doany.Blog;

/// <summary>GitHub のリポジトリの数字 (カードに出す)</summary>
public sealed record Repo(string? Description, string? Language, int Stars, int Forks, string? License);

/// <summary>GitHub カード。本文には印 (<see cref="Marker"/>) だけを置き、描くときに今の数字で差し込む</summary>
public static class GitHubCards
{
    public static string Marker(string repo) => $"<!--github:{repo}-->";

    public static string Fill(string html, IReadOnlyDictionary<string, Repo> repos, IEnumerable<string> names)
    {
        foreach (var name in names) html = html.Replace(Marker(name), Card(name, repos.GetValueOrDefault(name)), StringComparison.Ordinal);
        return html;
    }

    static string Card(string name, Repo? r)
    {
        var sb = new StringBuilder("<a class=\"gh-card\" href=\"https://github.com/").Append(name).Append("\" target=\"_blank\" rel=\"noopener\"><span class=\"gh-name\">");
        Highlighter.Escape(sb, name);
        sb.Append("</span>");
        if (r is not null)
        {
            if (r.Description is { Length: > 0 } d) { sb.Append("<span class=\"gh-desc\">"); Highlighter.Escape(sb, d); sb.Append("</span>"); }
            sb.Append("<span class=\"gh-stats\">");
            sb.Append("<span>★ ").Append(Compact(r.Stars)).Append("</span><span>⑂ ").Append(Compact(r.Forks)).Append("</span>");
            if (r.License is { Length: > 0 } l && l != "NOASSERTION") { sb.Append("<span>"); Highlighter.Escape(sb, l); sb.Append("</span>"); }
            if (r.Language is { Length: > 0 } lang) { sb.Append("<span>"); Highlighter.Escape(sb, lang); sb.Append("</span>"); }
            sb.Append("</span>");
        }
        return sb.Append("</a>").ToString();
    }

    /// <summary>1234 → 1.2k (今のブログと同じ短い書き方)</summary>
    internal static string Compact(int n) => n switch
    {
        < 1000 => n.ToString(CultureInfo.InvariantCulture),
        < 1_000_000 => (Math.Floor(n / 100.0) / 10).ToString("0.#", CultureInfo.InvariantCulture) + "k",
        _ => (Math.Floor(n / 100_000.0) / 10).ToString("0.#", CultureInfo.InvariantCulture) + "M",
    };
}

/// <summary>
/// 起動の後に外から取る値: コメントの数 (yosegaki、5 分ごと) と GitHub カードの数字 (1 時間ごと。認証なしは 1 時間 60 回まで)。
/// 取れなければ前の値のまま (無ければ出さない)。値が変わったら Changed を呼ぶ
/// </summary>
public sealed class Live(HttpClient http, string commentsOrigin, string? githubToken, ILogger logger)
{
    public ILogger Logger => logger;

    public IReadOnlyDictionary<string, int> Comments { get; private set; } = new Dictionary<string, int>();
    public IReadOnlyDictionary<string, Repo> Repos { get; private set; } = new Dictionary<string, Repo>();

    /// <summary>コメントの数を取り直す。変わったら true</summary>
    public async Task<bool> RefreshComments(IReadOnlyList<string> keys, CancellationToken ct)
    {
        try
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var chunk in keys.Chunk(100))
            {
                var url = $"{commentsOrigin}/api/v1/count?pages={string.Join(',', chunk.Select(Uri.EscapeDataString))}";
                using var res = await http.GetAsync(url, ct);
                res.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStreamAsync(ct));
                foreach (var p in doc.RootElement.EnumerateObject()) counts[p.Name] = p.Value.GetInt32();
            }
            if (counts.Count == Comments.Count && counts.All(c => Comments.TryGetValue(c.Key, out var v) && v == c.Value)) return false;
            Comments = counts;
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning("コメントの数を取れなかった: {Message}", e.Message);
            return false;
        }
    }

    /// <summary>GitHub のリポジトリの数字を取り直す。変わったら true</summary>
    public async Task<bool> RefreshRepos(IEnumerable<string> names, CancellationToken ct)
    {
        var repos = new Dictionary<string, Repo>(Repos, StringComparer.Ordinal);
        foreach (var name in names.Distinct(StringComparer.Ordinal))
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{name}");
                req.Headers.UserAgent.ParseAdd("doany-site");
                if (githubToken is { Length: > 0 }) req.Headers.Authorization = new("Bearer", githubToken);
                req.Headers.Accept.ParseAdd("application/vnd.github+json");
                using var res = await http.SendAsync(req, ct);
                if (res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) break;
                res.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await res.Content.ReadAsStreamAsync(ct));
                var r = doc.RootElement;
                repos[name] = new(Str(r, "description"), Str(r, "language"), r.GetProperty("stargazers_count").GetInt32(), r.GetProperty("forks_count").GetInt32(),
                    r.TryGetProperty("license", out var l) && l.ValueKind == JsonValueKind.Object ? Str(l, "spdx_id") : null);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                logger.LogWarning("GitHub の {Repo} を取れなかった: {Message}", name, e.Message);
            }
        }
        if (repos.Count == Repos.Count && repos.All(r => Repos.TryGetValue(r.Key, out var v) && v == r.Value)) return false;
        Repos = repos;
        return true;
    }

    static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
