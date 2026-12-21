// 英訳(.github/translate.md)が原文に追いついているかを調べる。
//
//   bun web/ci/translate-status.ts            # 人が読む形で出す
//   bun web/ci/translate-status.ts --check    # 同じものを出し、終わっていないものがあれば終了コード 1
//   bun web/ci/translate-status.ts --json     # CI 用(.github/workflows/translate.yml)
//   bun web/ci/translate-status.ts --hash <原文のパス>  # sourceHash に書く値
//
// 英訳のフロントマターの sourceHash は、訳した時点の原文ファイル全体の SHA-256 の先頭 16 文字。
// 今の原文と違えば原文が変わったということなので、訳を直す
import { createHash } from "node:crypto";
import fs from "node:fs";
import path from "node:path";

import { parsePost } from "./frontmatter";

const POSTS_DIR = "blog/posts";
const POSTS_EN_DIR = "blog/posts-en";

export function sourceHash(file: string): string {
  // nosemgrep: javascript_pathtraversal_rule-non-literal-fs-filename -- このリポジトリの記事のパス (CI と手元のコマンドの引数)
  const bytes = fs.readFileSync(file);
  return createHash("sha256").update(bytes).digest("hex").slice(0, 16);
}

type Status = {
  /** 英訳が無い原文 */
  missing: { source: string; target: string }[];
  /** 原文が変わった(sourceHash が合わない)もの */
  outdated: { source: string; target: string }[];
  /** 原文が無くなった英訳(消す) */
  orphaned: string[];
};

function mdFiles(dir: string): string[] {
  // nosemgrep: javascript_pathtraversal_rule-non-literal-fs-filename -- dir は固定の blog/ の下
  if (!fs.existsSync(dir)) return [];
  // nosemgrep: javascript_pathtraversal_rule-non-literal-fs-filename -- dir は固定の blog/ の下
  return fs
    .readdirSync(dir)
    .filter((name) => name.endsWith(".md"))
    .sort();
}

export function translateStatus(): Status {
  const status: Status = { missing: [], outdated: [], orphaned: [] };
  for (const name of mdFiles(POSTS_DIR)) {
    const source = path.join(POSTS_DIR, name);
    const target = path.join(POSTS_EN_DIR, name);
    // nosemgrep: javascript_pathtraversal_rule-non-literal-fs-filename -- blog/ の下を readdir した名前
    if (!fs.existsSync(target)) {
      status.missing.push({ source, target });
    } else if (parsePost(target)?.fm.sourceHash !== sourceHash(source)) {
      status.outdated.push({ source, target });
    }
  }
  for (const name of mdFiles(POSTS_EN_DIR)) {
    // nosemgrep: javascript_pathtraversal_rule-non-literal-fs-filename -- blog/ の下を readdir した名前
    if (!fs.existsSync(path.join(POSTS_DIR, name)))
      status.orphaned.push(path.join(POSTS_EN_DIR, name));
  }
  return status;
}

if (import.meta.main) {
  const args = process.argv.slice(2);
  if (args[0] === "--hash") {
    if (!args[1]) {
      console.error(
        "使い方: bun web/ci/translate-status.ts --hash <原文のパス>",
      );
      process.exit(1);
    }
    console.log(sourceHash(args[1]));
  } else {
    const status = translateStatus();
    if (args.includes("--json")) {
      console.log(JSON.stringify(status));
    } else {
      const { missing, outdated, orphaned } = status;
      const done = !missing.length && !outdated.length && !orphaned.length;
      if (done) console.log("英訳はすべて最新です");
      for (const { source, target } of missing)
        console.log(`未訳: ${source} → ${target}`);
      for (const { source, target } of outdated)
        console.log(`原文が更新された: ${source} → ${target}`);
      for (const target of orphaned)
        console.log(`原文が無い(削除する): ${target}`);
      if (args.includes("--check") && !done) process.exit(1);
    }
  }
}
