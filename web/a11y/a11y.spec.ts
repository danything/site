import AxeBuilder from "@axe-core/playwright";
import { expect, test } from "@playwright/test";

// アクセシビリティの検査 (.github/workflows/a11y.yml)。axe で WCAG 2.1 A/AA の規則を調べ、
// 影響が serious・critical の違反があると失敗する。ライト・ダーク・スマホの各プロジェクトで走る:
//   BASE_URL=<アプリの URL> bunx playwright test

// 見るページ。記事の中身によるコントラスト不足なども見つけたいので、本物の記事を使う
const pages = [
  "/",
  "/en/",
  "/company/",
  "/works/",
  "/contact/",
  "/privacy/",
  "/blog/",
  "/en/blog/",
  "/blog/archive/",
  "/blog/archive/?tag=車",
  "/blog/about/",
  "/en/blog/about/",
  "/blog/search/?q=Bun",
  "/blog/rdsecsdump/",
  "/blog/svelte-bun-sqlite/",
  "/blog/truck/",
  "/blog/oss-transfer/",
  "/blog/blog-on-dotnet/",
  "/en/blog/svelte-bun-sqlite/",
  "/en/blog/truck/",
  "/no-such-page/",
];

test.beforeEach(async ({ context }, info) => {
  // 明暗は localStorage で決まるので、プロジェクトに合わせて固定する
  const theme = info.project.name.includes("dark") ? "dark" : "light";
  await context.addInitScript((t) => localStorage.setItem("theme", t), theme);
  // 外 (コメント欄・Turnstile・アクセス解析など) の揺れを避ける
  await context.route(/^https?:\/\/(?!127\.0\.0\.1|localhost)/, (r) =>
    r.abort(),
  );
});

for (const path of pages) {
  test(path, async ({ page }) => {
    // 読み込み時の動きは止め、ほかに動いているものがあれば終わるのを待ってから測る
    await page.emulateMedia({ reducedMotion: "reduce" });
    await page.goto(path);
    await page.waitForLoadState("networkidle");
    await page.evaluate(() =>
      Promise.all(document.getAnimations().map((a) => a.finished)),
    );
    const { violations } = await new AxeBuilder({ page })
      .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"])
      .analyze();
    const failures = violations.filter(
      (v) => v.impact === "serious" || v.impact === "critical",
    );
    // 失敗したときに、どの規則がどの要素で引っかかったかを読める形で出す
    const summary = failures
      .map((v) => {
        const nodes = v.nodes
          .map(
            (n) =>
              `    - ${n.target.join(" ")}\n      ${n.failureSummary?.replaceAll("\n", "\n      ")}`,
          )
          .join("\n");
        return `[${v.impact}] ${v.id}: ${v.help}\n  ${v.helpUrl}\n${nodes}`;
      })
      .join("\n\n");
    // 差分には規則の名前だけを出す (違反の中身をそのまま比べると出力が長すぎて読めない)
    expect(
      failures.map((v) => v.id),
      `アクセシビリティの違反:\n\n${summary}`,
    ).toEqual([]);
  });
}
