/**
 * ブログの記事ごとの OG 画像 (1200×630 の PNG) を作る。Dockerfile の og の段で動かし、出来たものを
 * wwwroot/blog/og/<記事>.png・og/en/<記事>.png に置く (Blog/BlogSite.cs が読む)。
 * 字は Google Fonts の BIZ UDPGothic を題の字だけ取る。1 本でも作れなければ失敗で終わる
 * (Docker のビルドのキャッシュに欠けた結果を残さないため。やり直せば取れる)
 *
 *   bun og.ts <blog/ のパス> <出す先>
 */
import { mkdirSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";

import { render } from "takumi-js";
import { Renderer } from "takumi-js/node";

const [root, out] = process.argv.slice(2);
if (!root || !out) throw new Error("使い方: bun og.ts <blog/> <出す先>");

const WIDTH = 1200;
const HEIGHT = 630;
const BG = "#0b0c0f";
const FG = "#dfe3eb";
const ACCENT = "#01aaff";
const FOOTER = "Doa · doany.io/blog";

async function fetchOk(url: string): Promise<Response> {
  const r = await fetch(url, { signal: AbortSignal.timeout(15_000) });
  if (!r.ok) throw new Error(`${r.status} ${url}`);
  return r;
}

async function font(text: string, weight: 400 | 700): Promise<ArrayBuffer> {
  const css = await fetchOk(
    `https://fonts.googleapis.com/css2?family=BIZ+UDPGothic:wght@${weight}&text=${encodeURIComponent(text)}`,
  ).then((r) => r.text());
  const url = css.match(
    /src: url\((.+?)\) format\('(?:truetype|opentype)'\)/,
  )?.[1];
  if (!url)
    throw new Error("Google Fonts から BIZ UDPGothic を取れませんでした");
  return fetchOk(url).then((r) => r.arrayBuffer());
}

/** 頭の --- の間の title と draft だけ読む (中身は Blog/Frontmatter.cs と同じ書き方) */
function frontmatter(raw: string): { title?: string; draft: boolean } {
  const head = raw.match(/^---\r?\n([\s\S]*?)\r?\n---/)?.[1] ?? "";
  const value = (key: string) => {
    // nosemgrep: javascript_dos_rule-non-literal-regexp -- key は呼ぶ側の固定の文字列 (title・draft)
    const v = head.match(new RegExp(`^${key}:\\s*(.*?)\\s*$`, "m"))?.[1];
    if (v === undefined) return undefined;
    if (v.startsWith('"')) return JSON.parse(v.replace(/\s+#.*$/, ""));
    if (v.startsWith("'"))
      return v.slice(1, v.lastIndexOf("'")).replaceAll("''", "'");
    return v.replace(/\s+#.*$/, "");
  };
  return { title: value("title"), draft: value("draft") === "true" };
}

let footer: ArrayBuffer;
try {
  footer = await font(FOOTER, 400);
} catch (e) {
  console.error(`[og] 下の字を取れなかった: ${(e as Error).message}`);
  process.exit(1);
}
let failed = 0;
for (const [dir, sub] of [
  ["posts", ""],
  ["posts-en", "en"],
] as const) {
  mkdirSync(join(out, sub), { recursive: true });
  for (const file of readdirSync(join(root, dir)).filter((f) =>
    f.endsWith(".md"),
  )) {
    const { title, draft } = frontmatter(
      readFileSync(join(root, dir, file), "utf8"),
    );
    if (!title || draft) continue;
    try {
      const renderer = new Renderer();
      await renderer.registerFont({
        name: "BIZ UDPGothic",
        data: await font(`${title}…`, 700),
        weight: 700,
      });
      await renderer.registerFont({
        name: "BIZ UDPGothic",
        data: footer,
        weight: 400,
      });
      const png = await render(
        {
          type: "div",
          props: {
            style: {
              width: WIDTH,
              height: HEIGHT,
              display: "flex",
              flexDirection: "column",
              justifyContent: "space-between",
              padding: "80px 88px",
              background: BG,
              borderLeft: `16px solid ${ACCENT}`,
              fontFamily: "BIZ UDPGothic",
            },
            children: [
              {
                type: "div",
                props: {
                  style: {
                    fontSize: 64,
                    fontWeight: 700,
                    lineHeight: 1.4,
                    color: FG,
                    lineClamp: 4,
                    textOverflow: "ellipsis",
                  },
                  children: title,
                },
              },
              {
                type: "div",
                props: {
                  style: { fontSize: 36, fontWeight: 400, color: ACCENT },
                  children: FOOTER,
                },
              },
            ],
          },
        },
        { renderer, width: WIDTH, height: HEIGHT, format: "png" },
      );
      writeFileSync(join(out, sub, file.replace(/\.md$/, ".png")), png);
    } catch (e) {
      failed++;
      console.error(`[og] ${dir}/${file}: ${(e as Error).message}`);
    }
  }
}
if (failed > 0) {
  console.error(`[og] ${failed} 本は作れませんでした`);
  process.exit(1);
}
