// お問い合わせのボット対策 (Turnstile)。Cloudflare のテスト用の鍵 (常に通る) を入れたサーバーで、sutto で移りながら確かめる。
// 送り先は設定していないので、送信はサーバーが 503 で断る
import { type Page, expect, test } from "@playwright/test";

const { TS_BASE = "", TARGET } = process.env;
test.skip(!TS_BASE || TARGET === "old", "TS_BASE が無い");
test.use({ locale: "ja-JP" });

/** Cloudflare から読んだスクリプトの数 */
let scripts = 0;
let warnings: string[] = [];
test.beforeEach(({ page }) => {
  scripts = 0;
  warnings = [];
  page.on("request", (r) => {
    if (r.url().includes("/turnstile/v0/api.js")) scripts++;
  });
  page.on("console", (m) => {
    if (/turnstile/i.test(m.text())) warnings.push(m.text());
  });
});
test.afterEach(() => expect(warnings).toEqual([]));

const token = (page: Page) =>
  page.locator('form[data-contact] [name="cf-turnstile-response"]');
const ready = async (page: Page) => {
  await expect(token(page)).toHaveCount(1);
  await expect(token(page)).toHaveValue(/./, { timeout: 30_000 });
};
/** ボット対策の枠の URL。明暗と言語が入っている */
const frames = (page: Page) =>
  page
    .frames()
    .map((f) => f.url())
    .filter((u) => u.startsWith("https://challenges.cloudflare.com/"));
const fill = async (page: Page) => {
  await page.locator("#name").fill("たろう");
  await page.locator("#email").fill("taro@example.com");
  await page.locator("#message").fill("テスト");
};
const contact = '.nav-links a[href="/contact/"]';
const company = '.nav-links a[href="/company/"]';

test("開いたときに読み、行き来しても 1 つだけ描く", async ({ page }) => {
  await page.goto(`${TS_BASE}/company/`);
  await page.evaluate(() => Object.assign(window, { mark: 1 }));
  await page.waitForTimeout(1500);
  expect(scripts).toBe(0);

  await page.locator(contact).click();
  await ready(page);
  await page.locator("#name").fill("たろう");

  await page.locator(company).click();
  await expect(page).toHaveURL(/\/company\/$/);
  await expect.poll(() => frames(page).length).toBe(0);

  // 戻ると入力は残り、枠は描き直す
  await page.goBack();
  await ready(page);
  await expect(page.locator("#name")).toHaveValue("たろう");
  await page.goBack();
  await page.goForward();
  await ready(page);

  // 2 回目
  await page.locator(company).click();
  await expect(page).toHaveURL(/\/company\/$/);
  await page.locator(contact).click();
  await ready(page);
  await expect(page.locator("#name")).toHaveValue("");

  await page.locator("[data-lang-switch]").click();
  await expect(page).toHaveURL(/\/en\/contact\/$/);
  await ready(page);
  expect(frames(page)).toHaveLength(1);
  expect(frames(page)[0]).toMatch(/en/);
  expect(scripts).toBe(1);
  expect(await page.evaluate(() => "mark" in window)).toBe(true);
});

test("直接開いても描き、選んだ明暗に揃える", async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("theme", "dark"));
  await page.goto(`${TS_BASE}/contact/`);
  await ready(page);
  expect(frames(page)).toHaveLength(1);
  expect(frames(page)[0]).toContain("/dark/");
  // 開いたまま切り替えても揃える (OS は明るいので、次は合わせる → 暗い → 明るい の順)
  const mode = page.locator("[data-theme-switch]");
  await mode.click();
  if ((await mode.getAttribute("data-mode")) !== "light") await mode.click();
  await expect(mode).toHaveAttribute("data-mode", "light");
  await expect.poll(() => frames(page).join()).toContain("/light/");
  await ready(page);
});

test("断られたら知らせ、トークンを取り直して送り直せる", async ({ page }) => {
  await page.goto(`${TS_BASE}/company/`);
  await page.evaluate(() => Object.assign(window, { mark: 1 }));
  await page.locator(contact).click();
  await ready(page);
  await fill(page);
  // 使い終わった印。取り直すと消える
  await token(page).evaluate((el: HTMLInputElement) => {
    el.value = "used";
  });
  const button = page.locator("form[data-contact] button");
  await button.click();
  await expect(page.locator("[data-contact-status]")).toBeVisible();
  await expect(button).toBeEnabled();
  await expect(token(page)).not.toHaveValue("used");
  await ready(page);

  // 送れたら (応答だけ差し替える) 送信完了のページへ
  await page.route("**/api/contact", (r) => r.fulfill({ json: { ok: true } }));
  await button.click();
  await expect(page).toHaveURL(/\/contact\/thanks\/$/);
  await expect(token(page)).toHaveCount(0);
  expect(await page.evaluate(() => "mark" in window)).toBe(true);
});

test("入力の検査はブラウザがする", async ({ page }) => {
  await page.goto(`${TS_BASE}/company/`);
  await page.locator(contact).click();
  await ready(page);
  let sent = 0;
  await page.route("**/api/contact", (r) => {
    sent++;
    return r.abort();
  });
  await page.locator("form[data-contact] button").click();
  await expect(page.locator("#name")).toBeFocused();
  expect(sent).toBe(0);
});

test("読めなければ、次に開いたときに読み直す", async ({ page }) => {
  await page.route("https://challenges.cloudflare.com/**", (r) => r.abort());
  await page.goto(`${TS_BASE}/contact/`);
  await expect.poll(() => warnings.length).toBe(1);
  warnings = [];
  await page.unroute("https://challenges.cloudflare.com/**");
  await page.locator(company).click();
  await expect(page).toHaveURL(/\/company\/$/);
  await page.locator(contact).click();
  await ready(page);
});
