using System.Buffers.Binary;

namespace Doany.Blog;

/// <summary>画像 1 枚の縦横と、縮めた版の srcset (無ければ null)</summary>
public sealed record ImageInfo(int Width, int Height, string? SrcSet);

/// <summary>
/// 記事の画像 (wwwroot/static/images/blog/)。縦横は起動時に WebP の頭から読む。
/// 縮めた版 (&lt;名前&gt;-400w.webp・-800w・-1600w。元より狭いものだけ) は web/images.ts で作ってコミットしておく
/// </summary>
public sealed class Images
{
    public const string Dir = "/static/images/blog/";
    static readonly int[] Widths = [400, 800, 1600];

    /// <summary>本文の幅に合わせた sizes (今のブログと同じ考え。本文は最大 48rem)</summary>
    public const string Sizes = "(min-width: 52rem) 768px, calc(100vw - 2rem)";

    /// <summary>一覧のサムネイルの sizes (blog.css の .post-thumb の幅と同じ)</summary>
    public const string ThumbSizes = "10rem";

    readonly Dictionary<string, ImageInfo> infos = new(StringComparer.Ordinal);

    public Images(string webRoot)
    {
        var dir = Path.Combine(webRoot, "static", "images", "blog");
        if (!Directory.Exists(dir)) return;
        var files = Directory.GetFiles(dir, "*.webp").Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        foreach (var name in files)
        {
            if (name is null || Variant(name)) continue;
            var (w, h) = WebPSize(File.ReadAllBytes(Path.Combine(dir, name)));
            var stem = name[..^".webp".Length];
            var set = Widths.Where(x => x < w && files.Contains($"{stem}-{x}w.webp")).Select(x => $"{Dir}{stem}-{x}w.webp {x}w").ToList();
            if (set.Count > 0) set.Add($"{Dir}{name} {w}w");
            infos[Dir + name] = new(w, h, set.Count > 0 ? string.Join(", ", set) : null);
        }
    }

    public ImageInfo? Get(string src) => infos.GetValueOrDefault(src);

    static bool Variant(string name) => Widths.Any(w => name.EndsWith($"-{w}w.webp", StringComparison.Ordinal));

    /// <summary>WebP の縦横 (VP8・VP8L・VP8X)</summary>
    internal static (int Width, int Height) WebPSize(ReadOnlySpan<byte> b)
    {
        if (b.Length < 30 || !b[..4].SequenceEqual("RIFF"u8) || !b[8..12].SequenceEqual("WEBP"u8)) throw new InvalidDataException("WebP ではない");
        var chunk = b[12..16];
        if (chunk.SequenceEqual("VP8X"u8))
            return (1 + (b[24] | b[25] << 8 | b[26] << 16), 1 + (b[27] | b[28] << 8 | b[29] << 16));
        if (chunk.SequenceEqual("VP8L"u8))
        {
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(b[21..25]);
            return ((int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
        }
        if (chunk.SequenceEqual("VP8 "u8))
            return (BinaryPrimitives.ReadUInt16LittleEndian(b[26..28]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(b[28..30]) & 0x3FFF);
        throw new InvalidDataException("WebP の形が分からない");
    }
}
