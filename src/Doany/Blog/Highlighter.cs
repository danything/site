using System.Globalization;
using System.Text;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Themes.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace Doany.Blog;

/// <summary>
/// コードの色付け (TextMateSharp)。文法とテーマは shiki と同じ tm-grammars・tm-themes の JSON を埋め込む (Dockerfile が npm から取る)。
/// 色は github-light-default・github-dark-default (旧版より注釈の文字が読みやすい) の組ごとのクラス (.c0 { color: light-dark(明, 暗) }) にし、CSS は <see cref="Css"/> で出す。
/// 起動時に 1 つのスレッドで使う
/// </summary>
public sealed class Highlighter
{
    /// <summary>フェンスの言語名 → 文法のスコープ</summary>
    static readonly Dictionary<string, string> Scopes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["yaml"] = "source.yaml",
        ["yml"] = "source.yaml",
        ["shell"] = "source.shell",
        ["bash"] = "source.shell",
        ["sh"] = "source.shell",
        ["js"] = "source.js",
        ["javascript"] = "source.js",
        ["ts"] = "source.ts",
        ["typescript"] = "source.ts",
        ["json"] = "source.json",
        ["html"] = "text.html.basic",
        ["css"] = "source.css",
        ["dockerfile"] = "source.dockerfile",
    };

    /// <summary>色を付けない言語名 (これら以外の知らない名前は起動時に落とす)</summary>
    static readonly HashSet<string> Plain = new(StringComparer.OrdinalIgnoreCase) { "", "text", "plaintext", "txt", "console" };

    readonly Registry registry = new(new Options());
    readonly Theme light;
    readonly Theme dark;
    readonly Dictionary<string, IGrammar> grammars = [];
    readonly Dictionary<(string Light, string Dark, int Style), string> classes = [];

    public Highlighter()
    {
        light = registry.GetTheme();
        dark = Theme.CreateFromRawTheme(Options.Theme("github-dark-default"), new Options());
    }

    public static bool Knows(string lang) => Scopes.ContainsKey(lang) || Plain.Contains(lang);

    /// <summary>コードを HTML (エスケープ済み) にする。console は "$ " で始まる行だけシェルとして色を付ける</summary>
    public string Highlight(string lang, string code)
    {
        var sb = new StringBuilder(code.Length * 2);
        var lines = code.Split('\n');
        if (lang.Equals("console", StringComparison.OrdinalIgnoreCase))
        {
            var shell = Grammar("source.shell");
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0) sb.Append('\n');
                if (lines[i].StartsWith("$ ", StringComparison.Ordinal))
                {
                    sb.Append("<span class=\"prompt\">$</span> ");
                    IStateStack? st = null;
                    Line(sb, shell, lines[i][2..], ref st);
                }
                else Escape(sb, lines[i]);
            }
            return sb.ToString();
        }
        if (!Scopes.TryGetValue(lang, out var scope))
        {
            Escape(sb, code);
            return sb.ToString();
        }
        var g = Grammar(scope);
        IStateStack? stack = null;
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) sb.Append('\n');
            Line(sb, g, lines[i], ref stack);
        }
        return sb.ToString();
    }

    /// <summary>使った色の組の CSS</summary>
    public string Css()
    {
        var sb = new StringBuilder();
        foreach (var ((l, d, s), c) in classes.OrderBy(x => x.Value, StringComparer.Ordinal))
        {
            sb.Append('.').Append(c).Append("{color:light-dark(").Append(l.Length > 0 ? Readable(l, 0xeff1f4, 0) : "inherit").Append(',').Append(d.Length > 0 ? Readable(d, 0x1a1b20, 255) : "inherit").Append(')');
            if ((s & 1) != 0) sb.Append(";font-style:italic");
            if ((s & 2) != 0) sb.Append(";font-weight:700");
            sb.Append("}\n");
        }
        return sb.ToString();
    }

    /// <summary>
    /// コードの面 (blog.css の .code。--doa-subtle) の上で 4.5:1 に届かない字の色 (#rrggbb) を、届くまで toward (0 は黒・255 は白) へ寄せる。
    /// テーマは白か黒の地に合わせてあり、淡い面では控えた色 (注釈) が足りなくなる
    /// </summary>
    internal static string Readable(string color, int bg, int toward)
    {
        if (color.Length != 7 || color[0] != '#' || !int.TryParse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var c)) return color;
        static double Lum(int rgb)
        {
            static double Ch(int v) { var x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * Ch(rgb >> 16 & 255) + 0.7152 * Ch(rgb >> 8 & 255) + 0.0722 * Ch(rgb & 255);
        }
        var lb = Lum(bg);
        for (var step = 0; step <= 20; step++)
        {
            int Mix(int v) => (int)Math.Round(v + (toward - v) * step / 20.0);
            var m = Mix(c >> 16 & 255) << 16 | Mix(c >> 8 & 255) << 8 | Mix(c & 255);
            var lc = Lum(m);
            if ((Math.Max(lb, lc) + 0.05) / (Math.Min(lb, lc) + 0.05) >= 4.5)
                return step == 0 ? color : "#" + m.ToString("x6", CultureInfo.InvariantCulture);
        }
        return color;
    }

    IGrammar Grammar(string scope)
    {
        if (!grammars.TryGetValue(scope, out var g))
            grammars[scope] = g = registry.LoadGrammar(scope) ?? throw new InvalidOperationException($"文法が無い: {scope}");
        return g;
    }

    void Line(StringBuilder sb, IGrammar g, string line, ref IStateStack? stack)
    {
        var r = g.TokenizeLine(line, stack, TimeSpan.FromSeconds(5));
        stack = r.RuleStack;
        string? current = null;
        var buf = new StringBuilder();
        foreach (var t in r.Tokens)
        {
            var s = Math.Min(t.StartIndex, line.Length);
            var e = Math.Min(t.EndIndex, line.Length);
            if (e <= s) continue;
            var cls = Class(t.Scopes);
            if (cls != current)
            {
                Flush(sb, current, buf);
                current = cls;
            }
            buf.Append(line, s, e - s);
        }
        Flush(sb, current, buf);
    }

    static void Flush(StringBuilder sb, string? cls, StringBuilder buf)
    {
        if (buf.Length == 0) return;
        if (cls is not null) sb.Append("<span class=\"").Append(cls).Append("\">");
        Escape(sb, buf.ToString());
        if (cls is not null) sb.Append("</span>");
        buf.Clear();
    }

    string? Class(List<string> scopes)
    {
        var (l, ls) = Resolve(light, scopes);
        var (d, _) = Resolve(dark, scopes);
        if (l.Length == 0 && d.Length == 0 && ls == 0) return null;
        if (!classes.TryGetValue((l, d, ls), out var cls))
            classes[(l, d, ls)] = cls = "c" + classes.Count.ToString(CultureInfo.InvariantCulture);
        return cls;
    }

    /// <summary>
    /// スコープの色。Theme.Match は親つきの規則 ("string source" など) の親を確かめないので、
    /// 内側のスコープから 1 つずつ引き、親の合う規則だけを使う (vscode-textmate と同じ)
    /// </summary>
    static (string Color, int Style) Resolve(Theme theme, List<string> scopes)
    {
        var color = "";
        var style = -1;
        var one = new string[1];
        for (var i = scopes.Count - 1; i >= 0 && (color.Length == 0 || style < 0); i--)
        {
            one[0] = scopes[i];
            foreach (var rule in theme.Match(one))
            {
                if (!ParentsMatch(rule.parentScopes, scopes, i)) continue;
                if (color.Length == 0 && rule.foreground > 0) color = theme.GetColor(rule.foreground);
                if (style < 0 && rule.fontStyle >= 0) style = (int)rule.fontStyle;
                break;
            }
        }
        return (color, style < 0 ? 0 : style);
    }

    static bool ParentsMatch(List<string>? parents, List<string> scopes, int index)
    {
        if (parents is null || parents.Count == 0) return true;
        var j = index - 1;
        foreach (var p in parents)
        {
            while (j >= 0 && !(scopes[j] == p || (scopes[j].StartsWith(p, StringComparison.Ordinal) && scopes[j].Length > p.Length && scopes[j][p.Length] == '.'))) j--;
            if (j < 0) return false;
            j--;
        }
        return true;
    }

    internal static void Escape(StringBuilder sb, string s)
    {
        foreach (var ch in s)
            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                default: sb.Append(ch); break;
            }
    }

    /// <summary>埋め込んだ文法 (g.&lt;名前&gt;.json) とテーマ (t.&lt;名前&gt;.json)</summary>
    sealed class Options : IRegistryOptions
    {
        static readonly Dictionary<string, string> Files = new()
        {
            ["source.yaml"] = "yaml",
            ["source.shell"] = "shellscript",
            ["source.js"] = "javascript",
            ["source.ts"] = "typescript",
            ["source.json"] = "json",
            ["text.html.basic"] = "html",
            ["source.dockerfile"] = "docker",
            ["source.css"] = "css",
        };

        static StreamReader Open(string name) =>
            new(typeof(Highlighter).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"埋め込みが無い: {name}"));

        public static IRawTheme Theme(string name)
        {
            // 画面の色 (colors) は使わない。*-default のテーマには配列の値があり、TextMateSharp 3.0.2 が読めないので外す
            // (danipen/TextMateSharp#158 で直った。3.0.2 より新しい版に上げたら、この回避を消して ThemeReader で直接読む)
            using var r = Open($"t.{name}.json");
            var json = System.Text.Json.Nodes.JsonNode.Parse(r.ReadToEnd())!.AsObject();
            json.Remove("colors");
            using var s = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(json.ToJsonString())));
            return ThemeReader.ReadThemeSync(s);
        }

        public IRawGrammar GetGrammar(string scopeName)
        {
            // 知らない文法 (埋め込んでいないもの) を引かれたら null を返し、その部分は色を付けない
            if (!Files.TryGetValue(scopeName, out var file)) return null!;
            using var r = Open($"g.{file}.json");
            return GrammarReader.ReadGrammarSync(r);
        }

        public IRawTheme GetDefaultTheme() => Theme("github-light-default");
        public IRawTheme GetTheme(string scopeName) => null!;
        public ICollection<string> GetInjections(string scopeName) => null!;
    }
}
