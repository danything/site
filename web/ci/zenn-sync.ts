// blog/posts/*.md から Zenn 用の articles/*.md を生成する。
//
//   bun web/ci/zenn-sync.ts   (リポジトリの直下で)
//
// Zenn はリポジトリ直下の articles/*.md しか読まないため、ブログの記事を
// 変換して出力する。articles/ は全体が生成物なので、対応する記事がなくなった
// ファイルは削除される。手で置いたファイルは残らないので注意。
//
// 公開日は元記事の published をそのまま published_at に渡す。Zenn 側で
// 「一度設定すると変更できない」項目なので、公開前に正しい値を入れておくこと。
//
// ブログの記事のフロントマターで挙動を上書きできる:
//   zennPublished: false  Zenn 上では下書きに留める (既定は公開)
//   zennSlug: xxxxxxxxxxx スラッグを明示する (12〜50文字)
//   zennEmoji: "🚗"        アイキャッチの絵文字 (既定は 📝)
//   zennType: idea        tech (既定) または idea

import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";

import { parsePost } from "./frontmatter";

const POSTS_DIR = "blog/posts";
const OUT_DIR = "articles";
const SITE_URL = (process.env.SITE_URL || "https://doany.io").replace(
  /\/$/,
  "",
);

// Zenn のスラッグは a-z0-9_- の 12〜50 文字。ブログ側のファイル名は短いものが
// 多いが、リネームするとブログの URL が変わってしまうため、ここでだけ
// 決定的なハッシュを足して長さを満たす。
function toZennSlug(slug: string): string {
  if (slug.length >= 12) return slug.slice(0, 50);
  const need = Math.max(4, 12 - slug.length - 1);
  const hash = crypto.createHash("sha256").update(slug).digest("hex");
  return `${slug}-${hash.slice(0, need)}`;
}

// 記号を含むタグは、Zenn にある同じ意味のトピック名 (https://zenn.dev/api/topics/<名前>) に寄せる
const TOPIC_ALIASES: Record<string, string> = {
  ".NET": "dotnet",
  "ASP.NET Core": "aspnetcore",
};

/** Zenn のトピックは空白・記号を含められないため、別名に寄せるか詰める */
function toTopics(tags: string | undefined): string[] {
  if (!tags) return [];
  let list: unknown[];
  try {
    list = JSON.parse(tags);
  } catch {
    return [];
  }
  return list
    .map((t) => TOPIC_ALIASES[String(t)] ?? String(t).replace(/[\s.]+/g, ""))
    .slice(0, 5);
}

// GitHub 形式のアラートは Zenn では素の引用になってしまうため、
// Zenn のメッセージ記法に変換する。
function convertAdmonitions(body: string): string {
  return body.replace(
    /^> \[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\r?\n((?:>.*(?:\r?\n|$))+)/gm,
    (_, kind: string, rest: string) => {
      const inner = rest
        .split(/\r?\n/)
        .filter((l) => l.startsWith(">"))
        .map((l) => l.replace(/^>\s?/, ""))
        .join("\n")
        .trimEnd();
      const alert = kind === "WARNING" || kind === "CAUTION" ? " alert" : "";
      return `:::message${alert}\n${inner}\n:::\n`;
    },
  );
}

function convertBody(body: string, slug: string): string {
  return (
    convertAdmonitions(body)
      // 画像はサイトの絶対パスなので、Zenn から見えるよう URL にする
      .replace(/\]\(\/static\//g, `](${SITE_URL}/static/`)
      // 記事同士の内部リンクも Zenn 上では解決できないので、ブログ側の URL に向ける
      .replace(/\]\(\/blog\//g, `](${SITE_URL}/blog/`)
      // GitHub カードの記法は Zenn のカード記法に置き換える
      .replace(
        /^::github\{repo="([^"]+)"\}$/gm,
        "@[card](https://github.com/$1)",
      )
      .trimEnd()
      .concat(`\n\n---\n\n初出: ${SITE_URL}/blog/${slug}/\n`)
  );
}

fs.mkdirSync(OUT_DIR, { recursive: true });

const generated = new Set<string>();
let published = 0;
let draft = 0;
let skipped = 0;

for (const name of fs.readdirSync(POSTS_DIR).sort()) {
  if (!name.endsWith(".md")) continue;

  const slug = path.basename(name, ".md");
  const parsed = parsePost(path.join(POSTS_DIR, name));
  if (!parsed?.fm.title) {
    console.log(`スキップ (title なし): ${name}`);
    skipped++;
    continue;
  }

  const { fm, body } = parsed;
  if (fm.draft === "true") {
    console.log(`スキップ (draft): ${name}`);
    skipped++;
    continue;
  }

  const zennSlug = fm.zennSlug || toZennSlug(slug);
  const isPublished = fm.zennPublished !== "false";

  const front = [
    "---",
    `title: ${JSON.stringify(fm.title)}`,
    `emoji: ${JSON.stringify(fm.zennEmoji || "📝")}`,
    `type: ${fm.zennType === "idea" ? "idea" : "tech"}`,
    `topics: ${JSON.stringify(toTopics(fm.tags))}`,
    `published: ${isPublished}`,
  ];
  // 移行なので元記事の公開日を引き継ぐ。Zenn 側は後から変更できない
  if (/^\d{4}-\d{2}-\d{2}$/.test(fm.published || "")) {
    front.push(`published_at: ${fm.published}`);
  }
  front.push("---");

  // nosemgrep: javascript_pathtraversal_rule-non-literal-fs-filename -- このリポジトリの記事のフロントマターから作る名前 (CI で自分のリポジトリだけを触る)
  fs.writeFileSync(
    path.join(OUT_DIR, `${zennSlug}.md`),
    `${front.join("\n")}\n\n${convertBody(body, slug)}`,
  );
  generated.add(`${zennSlug}.md`);

  if (isPublished) published++;
  else draft++;
}

// ブログから消した記事。Zenn は articles/ のファイルを消しても非公開にならないので、
// 中身を空にして published: false で残し、下書きに戻す。
// Zenn の管理画面で記事を削除したら、ここから外してよい。
// published_at は Zenn 側で変えられないので元の値をそのまま渡す
const RETIRED: Record<
  string,
  { title: string; emoji: string; publishedAt: string }
> = {
  "slack-search-read": {
    title: "Slackで「自分の全投稿を取得するアプリ」は配布できない",
    emoji: "🚫",
    publishedAt: "2026-07-31",
  },
  // 2026-12 に blog-on-dotnet に書き直した
  "renewal-78bf": {
    title: "サイトをAstro + k3sで作り直した話",
    emoji: "🧱",
    publishedAt: "2026-07-29",
  },
};

for (const [zennSlug, { title, emoji, publishedAt }] of Object.entries(
  RETIRED,
)) {
  const front = [
    "---",
    `title: ${JSON.stringify(title)}`,
    `emoji: ${JSON.stringify(emoji)}`,
    "type: tech",
    "topics: []",
    "published: false",
    `published_at: ${publishedAt}`,
    "---",
  ];
  // nosemgrep: javascript_pathtraversal_rule-non-literal-fs-filename -- 名前は RETIRED の固定の表
  fs.writeFileSync(
    path.join(OUT_DIR, `${zennSlug}.md`),
    `${front.join("\n")}\n\nこの記事は削除しました。\n`,
  );
  generated.add(`${zennSlug}.md`);
  draft++;
}

// 元記事が消えた分の掃除
for (const name of fs.readdirSync(OUT_DIR)) {
  if (name.endsWith(".md") && !generated.has(name)) {
    // nosemgrep: javascript_pathtraversal_rule-non-literal-fs-filename -- articles/ を readdir した名前 (CI で自分のリポジトリだけを触る)
    fs.unlinkSync(path.join(OUT_DIR, name));
    console.log(`削除: ${name}`);
  }
}

console.log(
  `\n公開 ${published} 件 / 下書き ${draft} 件 / スキップ ${skipped} 件`,
);
