using System.Buffers.Text;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Doany;

/// <summary>
/// 返すもの 1 つ (ページ・CSS・画像など)。中身はメモリに持ち、br は最初に求められたときに一度だけ作る
/// (前段の Cloudflare は br か gzip を求め、ふだんは br。受け付けなければ元のまま返し、要れば Cloudflare が圧縮する)
/// </summary>
public sealed class Served(byte[] body, string contentType, string cacheControl)
{
    static readonly HashSet<string> Compressible = ["text/html", "text/css", "text/javascript", "text/plain", "application/xml", "image/svg+xml"];

    readonly Lazy<byte[]?> br = new(() => Compressible.Contains(contentType.Split(';')[0]) ? Brotli(body) : null);
    /// <summary>中身の SHA-256 から作る ETag。br でも元のままでも同じ値なので弱い ETag (W/) にする</summary>
    readonly Lazy<string> etag = new(() => "W/\"" + Base64Url.EncodeToString(SHA256.HashData(body))[..16] + "\"");

    public byte[] Body => body;
    public string ContentType => contentType;

    public static Served Html(string html, string cacheControl = Cache.Page) =>
        new(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", cacheControl);

    /// <summary>返す。HEAD なら長さだけ。Vary は Accept-Encoding (/ は言語でも変わるので呼ぶ側が足す)</summary>
    public Task Write(HttpContext http, string vary = "Accept-Encoding")
    {
        var res = http.Response;
        res.Headers.ETag = etag.Value;
        res.ContentType = contentType;
        res.Headers.CacheControl = cacheControl;
        res.Headers.Vary = vary;
        var bytes = body;
        if (AcceptsBrotli(http.Request.Headers.AcceptEncoding) && br.Value is { } compressed)
        {
            res.Headers.ContentEncoding = "br";
            bytes = compressed;
        }
        // 弱い比較 (If-None-Match の W/ の有無は見ない)。200 のときだけ (404・410 のページは 304 にしない)
        if (res.StatusCode == StatusCodes.Status200OK && http.Request.Headers.IfNoneMatch.Any(v => v is not null && v.Split(',').Any(t => t.Trim() == "*" || Weak(t.Trim()) == Weak(etag.Value))))
        {
            res.StatusCode = StatusCodes.Status304NotModified;
            res.Headers.ContentEncoding = default;
            return Task.CompletedTask;
        }
        res.ContentLength = bytes.Length;
        return HttpMethods.IsHead(http.Request.Method) ? Task.CompletedTask : res.Body.WriteAsync(bytes).AsTask();
    }

    static string Weak(string tag) => tag.StartsWith("W/", StringComparison.Ordinal) ? tag[2..] : tag;

    /// <summary>Accept-Encoding に br があるか (q=0 で断られていないか)</summary>
    public static bool AcceptsBrotli(string? header) =>
        !string.IsNullOrEmpty(header) && header.Split(',').Any(part =>
        {
            var pieces = part.Trim().Split(';');
            if (!pieces[0].Trim().Equals("br", StringComparison.OrdinalIgnoreCase)) return false;
            var q = pieces.Skip(1).Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("q=", StringComparison.Ordinal));
            return q is null || !double.TryParse(q[2..], System.Globalization.CultureInfo.InvariantCulture, out var v) || v > 0;
        });

    /// <summary>品質 11 (最大)・窓 22 で圧縮する。元より小さくならなければ使わない</summary>
    static byte[]? Brotli(byte[] data)
    {
        using var encoder = new BrotliEncoder(11, 22);
        var buffer = new byte[BrotliEncoder.GetMaxCompressedLength(data.Length)];
        encoder.Compress(data, buffer, out _, out var written, isFinalBlock: true);
        return written < data.Length ? buffer[..written] : null;
    }
}

public static class Cache
{
    /// <summary>名前に中身のハッシュが入ったもの (/assets/)</summary>
    public const string Immutable = "public, max-age=31536000, immutable";
    /// <summary>名前の決まった画像 (/static/。og.png やアイコンは外から URL で指される)</summary>
    public const string Week = "public, max-age=604800";
    /// <summary>サイトマップ・RSS など。都度検証させる</summary>
    public const string Revalidate = "public, max-age=0, must-revalidate";
    /// <summary>ページ。戻るときにすぐ出せるよう、ブラウザにだけ 30 秒持たせる</summary>
    public const string Page = "private, max-age=30";
}

/// <summary>
/// wwwroot の静的なファイル。起動時に全部読む。
/// <list type="bullet">
/// <item>static/ の下はそのままのパスで返す (1 週間)</item>
/// <item>assets/ の下 (CSS・JS・画像) は、名前に中身のハッシュを入れた /assets/&lt;パス&gt;.&lt;ハッシュ&gt;.&lt;拡張子&gt; で返す (1 年・immutable)。
/// ページは <see cref="Url"/> でその URL を引く</item>
/// </list>
/// CSS と JS のコメントは読むときに外す (見るのは人なので、ソースではコメントで書く)
/// </summary>
public sealed partial class Assets
{
    readonly Dictionary<string, Served> byPath = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> urls = new(StringComparer.Ordinal);

    public Assets(string root)
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "static"), "*", SearchOption.AllDirectories))
            byPath["/" + Path.GetRelativePath(root, file).Replace('\\', '/')] = new(File.ReadAllBytes(file), TypeOf(file), Cache.Week);

        var assets = Path.Combine(root, "assets");
        foreach (var file in Directory.EnumerateFiles(assets, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(assets, file).Replace('\\', '/');
            var bytes = File.ReadAllBytes(file);
            var hash = Base64Url.EncodeToString(SHA256.HashData(bytes))[..8];
            var dot = name.LastIndexOf('.');
            var url = $"/assets/{name[..dot]}.{hash}{name[dot..]}";
            urls[name] = url;
            byPath[url] = new(bytes, TypeOf(file), Cache.Immutable);
        }
    }

    /// <summary>assets/ の下のファイルの URL ("site.css" → "/assets/site.AbCd1234.css")</summary>
    public string Url(string name) => urls.TryGetValue(name, out var url) ? url : throw new FileNotFoundException(name);

    /// <summary>起動時に作ったもの (コードの色の CSS など) を assets/ の下の名前で足す</summary>
    public void Add(string name, byte[] bytes)
    {
        var hash = Base64Url.EncodeToString(SHA256.HashData(bytes))[..8];
        var dot = name.LastIndexOf('.');
        var url = $"/assets/{name[..dot]}.{hash}{name[dot..]}";
        urls[name] = url;
        byPath[url] = new(bytes, TypeOf(name), Cache.Immutable);
    }

    /// <summary>JS の版。開いたままのページの JS が古いと、htmx の入れ替えで済ませずに開き直させる (App.cs)</summary>
    public string Version => field ??= Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', urls.Values.Where(u => u.EndsWith(".js", StringComparison.Ordinal)).Order(StringComparer.Ordinal)))))[..8];

    public bool TryGet(string path, out Served served) => byPath.TryGetValue(path, out served!);

    public IEnumerable<string> Paths => byPath.Keys;

    static string TypeOf(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".css" => "text/css; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".jpg" => "image/jpeg",
        ".webp" => "image/webp",
        ".avif" => "image/avif",
        var ext => throw new NotSupportedException($"型の分からないファイル: {file} ({ext})"),
    };

}
