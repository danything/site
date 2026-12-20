using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.Alerts;
using Markdig.Extensions.AutoIdentifiers;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Tables;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Doany.Blog;

/// <summary>見出し 1 つ (目次)</summary>
public sealed record Heading(int Level, string Id, string Text);

/// <summary>Markdown を HTML にしたもの</summary>
/// <param name="Html">本文。GitHub カードは <see cref="GitHubCards.Marker"/> の印のまま (描くときに差し込む)</param>
/// <param name="Text">本文の字だけ (検索・字数)</param>
/// <param name="Excerpt">最初の段落の字</param>
/// <param name="Repos">GitHub カードのリポジトリ (owner/name)</param>
public sealed record Rendered(string Html, IReadOnlyList<Heading> Headings, string Text, string Excerpt, IReadOnlyList<string> Repos);

/// <summary>
/// 記事の Markdown (Markdig)。今のブログの remark・rehype のプラグインと同じことをする
/// <list type="bullet">
/// <item>GFM (表・取り消し線・URL の自動リンク・チェックボックス)・脚注・GitHub の注記 (&gt; [!NOTE])</item>
/// <item>見出しに id (GitHub と同じ付け方) と # のリンク。見出しごとに &lt;section&gt; で囲む (目次がいま読んでいる所を見る)</item>
/// <item>コードは <see cref="Highlighter"/> で色を付け、行番号・言語名・折りたたみ (collapse={1-5, 8-9})</item>
/// <item>左上の見出しが空の表は、1 列目を行の見出しにする</item>
/// <item>/static/images/blog/ の画像に縦横と縮めた版 (srcset)</item>
/// <item>::github{repo="owner/name"} だけの段落を GitHub カードの印にする</item>
/// </list>
/// </summary>
public sealed partial class Markdown(Highlighter highlighter, Images images)
{
    /// <summary>記事の画像の縦横と縮めた版 (記事の頭の画像と一覧のサムネイルにも使う)</summary>
    public Images Images => images;

    readonly MarkdownPipeline pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras(Markdig.Extensions.EmphasisExtras.EmphasisExtraOptions.Strikethrough)
        .UseAutoLinks()
        .UseTaskLists()
        .UseFootnotes()
        .UseAlertBlocks()
        .UseAutoIdentifiers(AutoIdentifierOptions.GitHub)
        .Build();

    [GeneratedRegex("""^::github\{repo=["“]([\w.-]+/[\w.-]+)["”]\}$""")]
    private static partial Regex GitHubDirective();

    [GeneratedRegex(@"collapse=\{([\d\s,-]+)\}")]
    private static partial Regex CollapseMeta();

    public Rendered Render(string markdown, Lang lang)
    {
        var doc = Markdig.Markdown.Parse(markdown, pipeline);

        var repos = new List<string>();
        foreach (var p in doc.Descendants<ParagraphBlock>().ToList())
            if (p.Inline?.FirstChild is LiteralInline lit && lit.NextSibling is null && GitHubDirective().Match(lit.Content.ToString().Trim()) is { Success: true } m)
            {
                var repo = m.Groups[1].Value;
                repos.Add(repo);
                var html = new HtmlBlock(null) { Type = HtmlBlockType.NonInterruptingBlock };
                html.Lines = new(GitHubCards.Marker(repo));
                var parent = p.Parent!;
                parent[parent.IndexOf(p)] = html;
            }

        var headings = doc.Descendants<HeadingBlock>()
            .Select(h => new Heading(h.Level, h.GetAttributes().Id ?? "", Plain(h.Inline)))
            .ToList();
        var first = doc.OfType<ParagraphBlock>().FirstOrDefault();
        var text = new StringBuilder();
        foreach (var leaf in doc.Descendants<LeafBlock>())
        {
            if (leaf is CodeBlock code) text.Append(code.Lines.ToString()).Append('\n');
            else if (leaf.Inline is { } inline) text.Append(Plain(inline)).Append('\n');
        }

        Sectionize(doc, 0);

        var sw = new StringWriter(CultureInfo.InvariantCulture);
        var renderer = new HtmlRenderer(sw);
        pipeline.Setup(renderer);
        renderer.ObjectRenderers.Replace<CodeBlockRenderer>(new CodeRenderer(highlighter, lang));
        renderer.ObjectRenderers.Replace<HeadingRenderer>(new AnchoredHeadingRenderer());
        renderer.ObjectRenderers.Replace<HtmlTableRenderer>(new TableRenderer());
        renderer.ObjectRenderers.Replace<LinkInlineRenderer>(new ImageRenderer(images));
        renderer.ObjectRenderers.Add(new SectionRenderer());
        if (renderer.ObjectRenderers.Find<AlertBlockRenderer>() is { } alerts) alerts.RenderKind = AlertTitle;
        renderer.Render(doc);

        return new(sw.ToString(), headings, text.ToString(), first is null ? "" : Plain(first.Inline), repos);
    }

    /// <summary>注記の題 (今のブログと同じく英語の大文字)</summary>
    static void AlertTitle(HtmlRenderer renderer, Markdig.Helpers.StringSlice kind) =>
        renderer.Write("<p class=\"markdown-alert-title\">").WriteEscape(kind.ToString().ToUpperInvariant()).Write("</p>");

    /// <summary>インラインの字だけ (リンクの字・コードを含む。画像の代わりの字は入れない)</summary>
    public static string Plain(ContainerInline? inline)
    {
        var sb = new StringBuilder();
        void Walk(Inline? i)
        {
            for (; i is not null; i = i.NextSibling)
                switch (i)
                {
                    case LiteralInline l: sb.Append(l.Content.ToString()); break;
                    case CodeInline c: sb.Append(c.Content); break;
                    case LineBreakInline: sb.Append(' '); break;
                    case LinkInline { IsImage: true }: break;
                    case ContainerInline c: Walk(c.FirstChild); break;
                }
        }
        Walk(inline?.FirstChild);
        return sb.ToString();
    }

    /// <summary>
    /// 見出しから次の同じか浅い見出しの手前までを Section にまとめる。from より後の見出しを見る
    /// (Section の中では 1 つ目が自分の見出しなので 1 から)。深い見出しの Section は浅い Section の中に入る。脚注は囲まない
    /// </summary>
    static void Sectionize(ContainerBlock container, int from)
    {
        for (var i = from; i < container.Count; i++)
        {
            if (container[i] is not HeadingBlock h) continue;
            var end = i + 1;
            while (end < container.Count && container[end] is not FootnoteGroup && !(container[end] is HeadingBlock next && next.Level <= h.Level)) end++;
            var blocks = Enumerable.Range(i, end - i).Select(j => container[j]).ToList();
            foreach (var b in blocks) container.Remove(b);
            var section = new Section();
            foreach (var b in blocks) section.Add(b);
            container.Insert(i, section);
            Sectionize(section, 1);
        }
    }

    sealed class Section() : ContainerBlock(null);

    sealed class SectionRenderer : HtmlObjectRenderer<Section>
    {
        protected override void Write(HtmlRenderer renderer, Section obj)
        {
            renderer.EnsureLine().WriteLine("<section>");
            renderer.WriteChildren(obj);
            renderer.EnsureLine().WriteLine("</section>");
        }
    }

    /// <summary>見出しの末尾に # のリンク (読み上げでは読まない)</summary>
    sealed class AnchoredHeadingRenderer : HtmlObjectRenderer<HeadingBlock>
    {
        protected override void Write(HtmlRenderer renderer, HeadingBlock obj)
        {
            var tag = "h" + obj.Level.ToString(CultureInfo.InvariantCulture);
            var id = obj.GetAttributes().Id;
            renderer.EnsureLine().Write('<').Write(tag).WriteAttributes(obj).Write('>');
            renderer.WriteLeafInline(obj);
            if (id is not null) renderer.Write("<a class=\"anchor\" href=\"#").WriteEscapeUrl(id).Write("\" aria-hidden=\"true\" tabindex=\"-1\">#</a>");
            renderer.Write("</").Write(tag).WriteLine(">");
        }
    }

    /// <summary>
    /// コード。&lt;figure class="code"&gt; に言語名・行 (span.line)。コピーのボタンは JS が足す。
    /// 折りたたむ行は &lt;details&gt; の中の別の &lt;pre&gt; にし、行番号は CSS のカウンタで続ける。console は行番号なし
    /// </summary>
    sealed class CodeRenderer(Highlighter highlighter, Lang lang) : HtmlObjectRenderer<CodeBlock>
    {
        protected override void Write(HtmlRenderer renderer, CodeBlock obj)
        {
            var fenced = obj as FencedCodeBlock;
            var info = fenced?.Info ?? "";
            if (!Highlighter.Knows(info)) throw new InvalidDataException($"色の付け方を知らない言語: {info} (Highlighter に足す)");
            var lines = highlighter.Highlight(info, obj.Lines.ToString()).Split('\n');
            var folds = Folds(fenced?.Arguments, lines.Length);
            var console = info.Equals("console", StringComparison.OrdinalIgnoreCase);
            renderer.EnsureLine().Write("<figure class=\"code").Write(console ? " no-lines" : "").Write('"');
            if (info.Length > 0) renderer.Write(" data-lang=\"").WriteEscape(info).Write('"');
            renderer.Write('>');
            if (info.Length > 0 && !console) renderer.Write("<figcaption class=\"code-lang\">").WriteEscape(info).Write("</figcaption>");
            var i = 0;
            while (i < lines.Length)
            {
                if (folds.FirstOrDefault(f => f.From == i) is { To: > 0 } fold)
                {
                    var n = fold.To - fold.From;
                    renderer.Write("<details class=\"code-fold\"><summary>")
                        .Write(lang == Lang.En ? $"{n} collapsed line{(n == 1 ? "" : "s")}" : $"{n} 行を折りたたみ")
                        .Write("</summary>");
                    Pre(renderer, lines, fold.From, fold.To);
                    renderer.Write("</details>");
                    i = fold.To;
                    continue;
                }
                var next = folds.Where(f => f.From > i).Select(f => f.From).DefaultIfEmpty(lines.Length).Min();
                Pre(renderer, lines, i, next);
                i = next;
            }
            renderer.WriteLine("</figure>");
        }

        static void Pre(HtmlRenderer renderer, string[] lines, int from, int to)
        {
            // 閉じた <details> の中は数えられないので、前の行の数から始める
            renderer.Write(from > 0 ? $"<pre tabindex=\"0\" style=\"counter-set:line {from}\"><code>" : "<pre tabindex=\"0\"><code>");
            for (var i = from; i < to; i++) renderer.Write("<span class=\"line\">").Write(lines[i]).Write("</span>");
            renderer.Write("</code></pre>");
        }

        /// <summary>collapse={26-34, 38-44} の範囲 (1 始まり・両端を含む) → [From, To) (0 始まり)</summary>
        static List<(int From, int To)> Folds(string? args, int count)
        {
            var result = new List<(int, int)>();
            if (args is null || CollapseMeta().Match(args) is not { Success: true } m) return result;
            foreach (var part in m.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var ends = part.Split('-');
                var a = int.Parse(ends[0], CultureInfo.InvariantCulture);
                var b = ends.Length > 1 ? int.Parse(ends[1], CultureInfo.InvariantCulture) : a;
                if (a < 1 || b < a || b > count) throw new InvalidDataException($"collapse の範囲が行の外: {part}");
                result.Add((a - 1, b));
            }
            return result;
        }
    }

    /// <summary>表。横に長い表は枠の中で横に巻く。左上の見出しが空なら 1 列目を行の見出し (th scope=row) にする</summary>
    sealed class TableRenderer : HtmlObjectRenderer<Table>
    {
        protected override void Write(HtmlRenderer renderer, Table table)
        {
            var rows = table.OfType<TableRow>().ToList();
            var header = rows.FirstOrDefault(r => r.IsHeader);
            var rowHeaders = header is { Count: > 0 } && header[0] is TableCell corner && corner.All(b => b is ParagraphBlock p && Plain(p.Inline).Trim().Length == 0);
            renderer.EnsureLine().Write("<div class=\"table-wrap\" tabindex=\"0\"><table>");
            var inBody = false;
            foreach (var row in rows)
            {
                if (row.IsHeader) renderer.Write("<thead>");
                else if (!inBody) { renderer.Write("<tbody>"); inBody = true; }
                renderer.Write("<tr>");
                for (var i = 0; i < row.Count; i++)
                {
                    var tag = (row.IsHeader, rowHeaders && i == 0) switch { (true, true) => "td", (true, false) => "th", (false, true) => "th", _ => "td" };
                    renderer.Write('<').Write(tag);
                    if (!row.IsHeader && tag == "th") renderer.Write(" scope=\"row\"");
                    var align = i < table.ColumnDefinitions.Count ? table.ColumnDefinitions[i].Alignment : null;
                    if (align is TableColumnAlign.Center) renderer.Write(" style=\"text-align:center\"");
                    else if (align is TableColumnAlign.Right) renderer.Write(" style=\"text-align:right\"");
                    renderer.Write('>');
                    var implicitParagraph = renderer.ImplicitParagraph;
                    renderer.ImplicitParagraph = true;
                    renderer.Write(row[i]);
                    renderer.ImplicitParagraph = implicitParagraph;
                    renderer.Write("</").Write(tag).Write('>');
                }
                renderer.Write("</tr>");
                if (row.IsHeader) renderer.Write("</thead>");
            }
            if (inBody) renderer.Write("</tbody>");
            renderer.WriteLine("</table></div>");
        }
    }

    /// <summary>画像に縦横と縮めた版。押すと拡大する印 (data-zoom) は JS が見る</summary>
    sealed class ImageRenderer(Images images) : LinkInlineRenderer
    {
        protected override void Write(HtmlRenderer renderer, LinkInline link)
        {
            if (!link.IsImage || link.Url is not { } src)
            {
                base.Write(renderer, link);
                return;
            }
            renderer.Write("<img src=\"").WriteEscapeUrl(src).Write("\" alt=\"").WriteEscape(Plain(link)).Write('"');
            if (link.Title is { Length: > 0 } title) renderer.Write(" title=\"").WriteEscape(title).Write('"');
            if (images.Get(src) is { } info)
            {
                renderer.Write(" width=\"").Write(info.Width.ToString(CultureInfo.InvariantCulture))
                    .Write("\" height=\"").Write(info.Height.ToString(CultureInfo.InvariantCulture)).Write('"');
                if (info.SrcSet is { } srcset) renderer.Write(" srcset=\"").Write(srcset).Write("\" sizes=\"").Write(Images.Sizes).Write('"');
            }
            renderer.Write(" loading=\"lazy\" decoding=\"async\" data-zoom>");
        }
    }
}
