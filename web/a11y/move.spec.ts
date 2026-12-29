import { expect, type Page, test } from "@playwright/test";

// ページの移動 (htmx) を、本物のページで確かめる。入れ替えたページで、足した JS (blog.ts・comments.ts・site.ts) も動くこと

// 英語が先の設定だと、/ は /en/ へ送られる
test.use({ locale: "ja-JP" });

test.beforeEach(({ context }) =>
  context.route(/^https?:\/\/(?!127\.0\.0\.1|localhost)/, (r) => r.abort()),
);

const mark = (page: Page) =>
  page.evaluate(() => {
    Object.assign(window, { mark: 1 });
  });
/** 開いたときの文書のままか (普通に移ると消える) */
const kept = (page: Page) => page.evaluate(() => "mark" in window);

test("トップからブログの記事へ移り、戻る・進む", async ({ page }) => {
  await page.goto("/");
  await mark(page);
  await page.locator('.nav-links a[href="/blog/"]').click();
  await expect(page).toHaveTitle(/ブログ/);
  await expect(page.locator('.nav-links a[aria-current="page"]')).toHaveText(
    "ブログ",
  );

  await page.locator('h2 a[href="/blog/dotnet-aot-sqlite/"]').click();
  await expect(page).toHaveURL(/\/blog\/dotnet-aot-sqlite\/$/);
  const code = page.locator(".code");
  const copy = page.locator(".code-copy");
  await expect(page.locator(".ysg-editor")).toHaveCount(1);
  await expect(copy).toHaveCount(await code.count());

  // 別の記事から戻っても、付けたものは 1 つずつ。前の記事のコメント欄は使い回さない
  const comments = await page.locator("#yosegaki").elementHandle();
  await page.locator(".neighbors a").first().click();
  await expect(page).not.toHaveURL(/dotnet-aot-sqlite/);
  // htmx は URL を変えてから本文を入れ替えるので、入れ替わるまで待つ
  await expect
    .poll(() => comments?.evaluate((el) => el.isConnected))
    .toBe(false);
  await expect(page.locator(".ysg-editor")).toHaveCount(1);
  await page.goBack();
  await expect(page).toHaveURL(/\/blog\/dotnet-aot-sqlite\/$/);
  await expect(copy).toHaveCount(await code.count());
  await expect(page.locator(".ysg-editor")).toHaveCount(1);
  expect(await kept(page)).toBe(true);
});

test("移った後も明暗を切り替えられる", async ({ page }) => {
  await page.goto("/company/");
  await mark(page);
  await page.locator('.nav-links a[href="/works/"]').click();
  await expect(page).toHaveURL(/\/works\/$/);
  await page.locator("[data-theme-switch]").click();
  await expect(page.locator("html")).toHaveAttribute(
    "data-theme",
    /light|dark/,
  );
  await page.locator('.nav-links a[href="/company/"]').click();
  await expect(page).toHaveURL(/\/company\/$/);
  await expect(page.locator("[data-theme-switch]")).toHaveAttribute(
    "data-mode",
    /light|dark/,
  );
  expect(await kept(page)).toBe(true);
});

test("言語を切り替えて、戻る", async ({ page }) => {
  const html = page.locator("html");
  const works = page.locator(".nav-links a[href$='/works/']");
  await page.goto("/company/");
  await mark(page);
  await page.locator("[data-lang-switch]").click();
  await expect(page).toHaveURL(/\/en\/company\/$/);
  await expect(html).toHaveAttribute("lang", "en");
  await expect(works).toHaveAttribute("href", "/en/works/");
  expect(await page.evaluate(() => document.cookie)).toContain("lang=en");
  await page.goBack();
  await expect(html).toHaveAttribute("lang", "ja");
  await expect(works).toHaveAttribute("href", "/works/");
});

// ボット対策の枠は、外へ出られる e2e/contact.spec.ts で見る
test("お問い合わせへ移り、見た目が揃っている", async ({ page }) => {
  await page.goto("/company/");
  await mark(page);
  // 入れ替えた直後の、ボタンの幅 (contact.css) と欄の幅 (blades-forms.css)
  await page.evaluate(() =>
    document.addEventListener("htmx:after:settle", () => {
      const widths = ["#name", ".contact-form button"].map(
        (s) => document.querySelector(s)!.getBoundingClientRect().width,
      );
      Object.assign(window, { widths });
    }),
  );
  const widths = () =>
    page.evaluate(() =>
      ["#name", ".contact-form button"].map(
        (s) => document.querySelector(s)!.getBoundingClientRect().width,
      ),
    );
  await page.locator('.nav-links a[href="/contact/"]').click();
  await expect(page).toHaveURL(/\/contact\/$/);
  await expect(page.locator("#name")).toBeVisible();
  expect(await page.evaluate(() => Reflect.get(window, "widths"))).toEqual(
    await widths(),
  );
  expect(await kept(page)).toBe(true);
  // 直接開いたときとも同じ
  const moved = await widths();
  await page.reload();
  expect(await widths()).toEqual(moved);
});
