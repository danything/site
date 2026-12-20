// ブログのコメント欄の e2e。同じ確かめ方を、前の yosegaki (別オリジンのページに embed.js を貼る) と
// 今の site (記事のページにサーバーが描く) の両方に当てる。e2e/run.sh が両方のサーバーを立てる。
// TARGET=old | new で切り替え、違うのは開き方・ログインのしかた・1 ページの件数だけ (下の Target)。
import { createHmac } from "node:crypto";

import { type BrowserContext, type Page, expect, test } from "@playwright/test";

const TARGET = process.env.TARGET === "old" ? "old" : "new";
const BASE = process.env.BASE ?? "http://localhost:8080";
const TS_BASE = process.env.TS_BASE ?? "";
const SECRET = process.env.SECRET ?? "e2e-secret";

test.use({
  viewport: { width: 800, height: 900 },
  locale: "ja-JP",
  timezoneId: "Asia/Tokyo",
  // 前の版は blog.test (route で作る、外のアドレス扱い) からコンテナの網のサーバーを読むので、Private Network Access を切る
  launchOptions: {
    args: [
      "--disable-features=BlockInsecurePrivateNetworkRequests,PrivateNetworkAccessSendPreflights,LocalNetworkAccessChecks",
    ],
  },
});

// 1x1 の灰色の PNG (Gravatar の代わり)
const PNG = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAAAAAA6fptVAAAACklEQVR4nGNoaAAAAYIBAPSA1wQAAAAASUVORK5CYII=",
  "base64",
);

/** 管理者のトークン (src/Doany/Comments/Auth.cs と同じ作り) */
function adminToken(): string {
  const exp = String(Date.now() + 86400_000);
  return `${exp}.${createHmac("sha256", SECRET).update(`admin:${exp}`).digest("base64url")}`;
}

interface Open {
  lang?: string;
  hash?: string;
  /** 前の版の data-* (1 ページの件数など) */
  attrs?: Record<string, string>;
  server?: string;
}

/** 前と今で違うところ */
interface Target {
  health: string;
  loginLabel: string;
  /** ログインしたときに出る管理者の名前 (前の版は IdP の名前、今の版は設定の名前) */
  adminName: string;
  /** 1 ページに出す根の数 */
  pageSize: number;
  /** 記事 (posts/a など) のページの URL */
  url(path: string, lang?: string): string;
  open(page: Page, path: string, o?: Open): Promise<void>;
  /** ログインのボタンを押したら管理者になるようにしておく */
  fakeLogin(context: BrowserContext, page: Page): Promise<void>;
  /** 画面を通さずに承認されるコメントを書く (件数の多いところ) */
  seed(page: Page, path: string, body: string): Promise<void>;
}

const HOST = "http://blog.test";

const old: Target = {
  health: "/api/v1/health",
  loginLabel: "SSO でログイン",
  adminName: "admin",
  pageSize: 2,
  url: (path) => `${HOST}/${path}`,
  async open(page, path, o = {}) {
    const server = o.server ?? BASE;
    const attrs = {
      page: `${HOST}/${path}`,
      title: `記事 ${path}`,
      lazy: "false",
      limit: String(old.pageSize),
      ...o.attrs,
    };
    const data = Object.entries(attrs)
      .map(([k, v]) => ` data-${k}="${v}"`)
      .join("");
    const html = `<!doctype html><html lang="${o.lang ?? "ja"}"><head><meta charset="utf-8"><title>${path}</title></head>
<body style="margin:0;font-family:sans-serif"><main style="max-width:44rem;margin:0 auto;padding:1rem">
<h1>${path}</h1><div id="yosegaki"></div></main>
<script src="${server}/embed.js"${data}></script></body></html>`;
    await page.route(`${HOST}/**`, (r) =>
      r.fulfill({ contentType: "text/html; charset=utf-8", body: html }),
    );
    await page.goto(`${HOST}/${path}${o.hash ?? ""}`);
  },
  async fakeLogin(context) {
    // OIDC の行き来はポップアップの中で済ませ、トークンを postMessage で返す
    const token = adminToken();
    await context.route(`${BASE}/admin/login**`, (r) =>
      r.fulfill({
        contentType: "text/html",
        body: `<script>opener.postMessage({type:"yosegaki:admin",token:${JSON.stringify(token)},name:"admin"},"*");close()</script>`,
      }),
    );
  },
  async seed(page, path, body) {
    const r = await page.request.post(`${BASE}/api/v1/comments`, {
      headers: { origin: HOST, "x-visitor": "e2e-seed-visitor" },
      data: {
        page: `${HOST}/${path}`,
        title: path,
        url: `${HOST}/${path}`,
        name: "seed",
        body,
      },
    });
    expect(r.status()).toBe(201);
  },
};

// 今の版はブログの記事に書く。posts/a などを、/blog/ に並ぶ記事に順に割り当てる
let slugs: string[] = [];
const slug = (path: string) => {
  const i = "abcdefgtx".indexOf(path.replace("posts/", ""));
  if (i < 0 || !slugs[i]) throw new Error(`記事が足りない: ${path}`);
  return slugs[i];
};
const threadKey = (path: string, lang = "ja") =>
  `https://doany.io${lang === "en" ? "/en" : ""}/posts/${slug(path)}/`;

const current: Target = {
  health: "/healthz",
  loginLabel: "Microsoft でログイン",
  adminName: "ruk",
  pageSize: 50,
  url: (path, lang = "ja") =>
    `${BASE}${lang === "en" ? "/en" : ""}/blog/${slug(path)}/`,
  async open(page, path, o = {}) {
    await page.goto(`${current.url(path, o.lang)}${o.hash ?? ""}`);
  },
  async fakeLogin(context, page) {
    // IdP の代わりに、戻り先へそのまま返して管理者の Cookie を付ける
    await context.route(`${BASE}/blog/comments/login**`, async (r) => {
      const back = new URL(r.request().url()).searchParams.get("return") ?? "/";
      await context.addCookies([
        {
          name: "ysg_admin",
          value: adminToken(),
          url: BASE,
          httpOnly: true,
          sameSite: "Strict",
        },
      ]);
      await r.fulfill({ status: 302, headers: { location: `${BASE}${back}` } });
    });
    void page;
  },
  async seed(page, path, body) {
    const r = await page.request.post(`${BASE}/api/comments`, {
      headers: { origin: BASE, "x-visitor": "e2e-seed-visitor" },
      data: { page: threadKey(path), name: "seed", body },
    });
    expect(r.status()).toBe(201);
  },
};

const T = TARGET === "old" ? old : current;

// サーバーが起きるのを待ち、今の版なら記事の一覧を読む
test.beforeAll(async () => {
  for (const base of [BASE, TS_BASE].filter(Boolean)) {
    await expect
      .poll(
        () =>
          fetch(`${base}${T.health}`).then(
            (r) => r.status,
            () => 0,
          ),
        { timeout: 30_000 },
      )
      .toBe(200);
  }
  if (TARGET === "new") {
    const html = await (await fetch(`${BASE}/blog/`)).text();
    const found = [...html.matchAll(/href="\/blog\/([a-z0-9-]+)\/"/g)].map(
      (m) => m[1],
    );
    slugs = [...new Set(found)].filter(
      (s) => !["about", "archive", "tags"].includes(s),
    );
  }
});

// 落ちたときに分かるよう、ページのエラーと失敗したリクエストを出す。Gravatar は外へ出さない
test.beforeEach(async ({ page }) => {
  page.on("pageerror", (e) => console.log("[pageerror]", e.message));
  page.on("requestfailed", (r) =>
    console.log("[requestfailed]", r.url(), r.failure()?.errorText),
  );
  await page.route("https://www.gravatar.com/**", (r) =>
    r.fulfill({ contentType: "image/png", body: PNG }),
  );
});

const w = (page: Page) => page.locator("#yosegaki .ysg");
const editor = (page: Page) => w(page).locator(":scope > form.ysg-editor");

async function post(page: Page, body: string, name = "たろう") {
  const f = editor(page);
  await f.getByPlaceholder("名前").fill(name);
  await f.locator("textarea").fill(body);
  await f.getByRole("button", { name: "送信" }).click();
}

test("空のスレッドと投稿・プレビュー・並び替え", async ({ page }) => {
  await T.open(page, "posts/a");
  await expect(w(page).locator(".ysg-count")).toHaveText("コメント");
  await expect(w(page).locator(".ysg-empty")).toHaveText(
    "まだコメントはありません",
  );

  const f = editor(page);
  await expect(f.getByRole("button", { name: "送信" })).toBeDisabled();
  await f.getByPlaceholder("名前").fill("たろう");
  await f.getByPlaceholder("メール (任意・非公開)").fill("taro@example.com");
  await f.getByPlaceholder("サイト (任意)").fill("https://taro.example");
  // メールを入れると返信の知らせのチェックが出る
  await expect(f.locator(".ysg-check")).toHaveText("返信をメールで受け取る");
  await f.locator(".ysg-check input").check();
  await f.locator("textarea").fill("**こんにちは** 世界");
  await f.getByRole("button", { name: "プレビュー" }).click();
  await expect(f.locator(".ysg-preview strong")).toHaveText("こんにちは");
  await f.getByRole("button", { name: "書く" }).click();
  await expect(f.locator("textarea")).toHaveValue("**こんにちは** 世界");
  await f.getByRole("button", { name: "送信" }).click();

  const first = w(page).locator(".ysg-list > li").first();
  await expect(first.locator(".ysg-body strong")).toHaveText("こんにちは");
  await expect(first.locator("a.ysg-name")).toHaveAttribute(
    "href",
    "https://taro.example",
  );
  await expect(first).toHaveClass("ysg-comment ysg-root ysg-mine");
  await expect(w(page).locator(".ysg-count")).toHaveText("1 件のコメント");
  await expect(w(page).locator(".ysg-empty")).toHaveCount(0);
  await expect(f.locator("textarea")).toHaveValue("");
  await expect(w(page).locator(".ysg-select")).toHaveCount(0);

  // Ctrl+Enter でも送れる
  await f.locator("textarea").fill("ふたつめ");
  await f.locator("textarea").press("Control+Enter");
  await expect(w(page).locator(".ysg-list > li")).toHaveCount(2);
  await expect(
    w(page).locator(".ysg-list > li").first().locator(".ysg-body"),
  ).toHaveText("ふたつめ");
  await expect(w(page).locator(".ysg-count")).toHaveText("2 件のコメント");

  await w(page).locator(".ysg-select").selectOption("oldest");
  await expect(
    w(page).locator(".ysg-list > li").first().locator(".ysg-body"),
  ).toContainText("こんにちは");

  // 名前などは覚えている
  await page.reload();
  await expect(editor(page).getByPlaceholder("名前")).toHaveValue("たろう");
  await expect(editor(page).locator(".ysg-check input")).toBeChecked();
});

test("返信・いいね・編集・削除", async ({ page }) => {
  page.on("dialog", (d) => d.accept());
  await T.open(page, "posts/b");
  await post(page, "根のコメント");
  const root = w(page).locator(".ysg-list > li").first();
  await expect(root.locator(".ysg-body")).toHaveText("根のコメント");

  // 返信の投稿欄はフォーカスを持って開き、キャンセルで閉じる
  await root.getByRole("button", { name: "返信" }).click();
  const reply = root.locator("form.ysg-editor-reply");
  await expect(reply.locator("textarea")).toBeFocused();
  await expect(reply.locator("textarea")).toHaveAttribute(
    "placeholder",
    "たろう さんへ返信",
  );
  await reply.getByRole("button", { name: "キャンセル" }).click();
  await expect(reply).toHaveCount(0);

  await root.getByRole("button", { name: "返信" }).click();
  await reply.locator("textarea").fill("返信です");
  await reply.getByRole("button", { name: "送信" }).click();
  await expect(reply).toHaveCount(0);
  const r1 = root.locator(".ysg-replies > li").first();
  await expect(r1.locator(".ysg-body")).toHaveText("返信です");
  await expect(r1.locator(".ysg-replyto")).toHaveCount(0);

  // 返信への返信は根の下に平らに並び、@宛先が付く
  await r1.getByRole("button", { name: "返信" }).click();
  await r1.locator("textarea").fill("返信の返信");
  await r1.locator("textarea").press("Control+Enter");
  const r2 = root.locator(".ysg-replies > li").nth(1);
  await expect(r2.locator(".ysg-replyto")).toHaveText("@たろう");
  await expect(w(page).locator(".ysg-count")).toHaveText("3 件のコメント");

  // いいね
  const like = root.locator(":scope > .ysg-row .ysg-like");
  await expect(like).toHaveText("♡ 0");
  await like.click();
  await expect(like).toHaveText("♥ 1");
  await expect(like).toHaveClass("ysg-act ysg-like ysg-liked");
  await like.click();
  await expect(like).toHaveText("♡ 0");

  // 編集
  await r1.getByRole("button", { name: "編集" }).click();
  const edit = r1.locator("form.ysg-editor-edit");
  await expect(edit.locator("textarea")).toBeFocused();
  await expect(edit.locator("textarea")).toHaveValue("返信です");
  await expect(edit.locator(".ysg-fields")).toHaveCount(0);
  await edit.locator("textarea").fill("直した返信");
  await edit.getByRole("button", { name: "保存" }).click();
  await expect(edit).toHaveCount(0);
  await expect(r1.locator(".ysg-body")).toHaveText("直した返信");
  await expect(r1.locator(".ysg-edited")).toHaveText("(編集済み)");

  // 返信のある根は墓標になり、返信の無いものは消える
  await root
    .locator(":scope > .ysg-row")
    .getByRole("button", { name: "削除" })
    .click();
  await expect(root).toHaveClass(/ysg-deleted/);
  await expect(root.locator(":scope > .ysg-row .ysg-name")).toHaveText(
    "削除されたコメント",
  );
  await expect(root.locator(":scope > .ysg-row .ysg-actions")).toHaveCount(0);
  await r2.getByRole("button", { name: "削除" }).click();
  await expect(root.locator(".ysg-replies > li")).toHaveCount(1);
});

test("承認待ち・サーバーのエラー・もっと見る", async ({ page }) => {
  await T.open(page, "posts/c");
  // リンクがあると承認待ち (モデレーションは links、リンクは 0 件まで)
  await post(page, "[見て](https://example.com)");
  const f = editor(page);
  await expect(f.locator(".ysg-notice")).toHaveText(
    "管理者が承認すると表示されます",
  );
  const pending = w(page).locator(".ysg-list > li").first();
  await expect(pending).toHaveClass(/ysg-pending/);
  await expect(pending.locator(".ysg-tag-pending")).toHaveText("承認待ち");
  await expect(pending.locator(".ysg-like")).toBeDisabled();
  await expect(pending.getByRole("button", { name: "返信" })).toHaveCount(0);
  await expect(w(page).locator(".ysg-count")).toHaveText("コメント");

  // サーバーに断られたらその言葉を出す (サイトの形はブラウザでは通るがサーバーが断る)
  await f.getByPlaceholder("サイト (任意)").fill("ftp://example.com");
  await post(page, "断られる");
  await expect(f.locator(".ysg-error")).toHaveText("website は http(s) の URL");
  await f.getByPlaceholder("サイト (任意)").fill("");

  for (const body of ["いち", "に", "さん"]) {
    await post(page, body);
    await expect(
      w(page).locator(".ysg-list .ysg-body", { hasText: body }),
    ).toHaveCount(1);
  }
  // 1 ページに収まらない数まで足す (承認待ちの 1 件を入れて pageSize + 2 件)
  for (let i = 4; i < T.pageSize + 2; i++)
    await T.seed(page, "posts/c", `seed ${i}`);
  await page.reload();
  await expect(w(page).locator(".ysg-list > li")).toHaveCount(T.pageSize);
  await w(page).getByRole("button", { name: "もっと見る" }).click();
  await expect(w(page).locator(".ysg-list > li")).toHaveCount(T.pageSize + 2);
  await expect(w(page).getByRole("button", { name: "もっと見る" })).toHaveCount(
    0,
  );
});

test("通知の欄・自分宛ての返信・#ysg- で飛ぶ", async ({ page, browser }) => {
  await T.open(page, "posts/d");
  await post(page, "返信を待つ");
  const id = (await w(page)
    .locator(".ysg-list > li")
    .first()
    .getAttribute("id"))!;

  // 別の人 (別の端末) が返信する
  const other = await browser.newPage();
  await other.route("https://www.gravatar.com/**", (r) =>
    r.fulfill({ contentType: "image/png", body: PNG }),
  );
  await T.open(other, "posts/d");
  const root = w(other).locator(`#${id}`);
  await root.getByRole("button", { name: "返信" }).click();
  await root.locator("textarea").fill("お返事");
  await root.getByPlaceholder("名前").fill("じろう");
  await root.getByRole("button", { name: "送信" }).click();
  await expect(root.locator(".ysg-replies > li")).toHaveCount(1);
  await other.close();

  await page.reload();
  const bell = w(page).locator(".ysg-bell");
  await expect(bell.locator(".ysg-badge")).toHaveText("1");
  await expect(bell).toHaveAttribute("aria-expanded", "false");
  // キーボードで開く。未読があるので返信のタブから
  await bell.focus();
  await page.keyboard.press("Enter");
  await expect(bell).toHaveAttribute("aria-expanded", "true");
  const center = w(page).locator(".ysg-center");
  await expect(center.getByRole("tab", { name: "返信" })).toHaveAttribute(
    "aria-selected",
    "true",
  );
  await expect(center.locator(".ysg-feed-item")).toHaveCount(1);
  await expect(center.locator(".ysg-feed-text")).toHaveText("お返事");
  await expect(bell.locator(".ysg-badge")).toHaveCount(0);
  await expect(center.getByRole("tab")).toHaveText(["最近", "返信", "自分"]);

  await center.getByRole("tab", { name: "自分" }).click();
  await expect(center.locator(".ysg-feed-item")).not.toHaveCount(0);
  await center.getByRole("tab", { name: "最近" }).click();
  await expect(
    center.locator(".ysg-feed-item").first().locator(".ysg-feed-text"),
  ).toHaveText("お返事");
  // 同じページのものは移動せずにそこへ飛ぶ
  await center.locator(".ysg-feed-page").first().click();
  await expect(page).toHaveURL(T.url("posts/d"));
  await expect(w(page).locator(".ysg-flash")).toHaveCount(1);
  await expect(w(page).locator(".ysg-flash")).toHaveCount(0, { timeout: 4000 });

  await bell.click();
  await expect(center).toHaveCount(0);

  // #ysg-<id> で開くとそこへ飛んで光る (hash だけ変えると読み直さないので、一度よそへ行く)
  await page.goto("about:blank");
  await T.open(page, "posts/d", { hash: `#${id}` });
  await expect(page.locator(`#${id}`)).toHaveClass(/ysg-flash/);
});

test("管理者: 承認・検索・ログアウト・ログイン", async ({ page, context }) => {
  page.on("dialog", (d) => d.accept());
  await T.open(page, "posts/e");
  await post(page, "承認して [x](https://example.com/x)");
  await expect(w(page).locator(".ysg-list > li").first()).toHaveClass(
    /ysg-pending/,
  );

  // #yosegaki-admin で来るとログインのある通知の欄が開く
  await T.fakeLogin(context, page);
  await page.goto("about:blank");
  await T.open(page, "posts/e", { hash: "#yosegaki-admin" });
  const center = w(page).locator(".ysg-center");
  await expect(
    center.getByRole("button", { name: T.loginLabel }),
  ).toBeVisible();
  await center.getByRole("button", { name: T.loginLabel }).click();
  await expect(w(page).locator(".ysg-center-foot")).toContainText(
    `${T.adminName} としてログイン中`,
  );
  await expect(w(page).locator(".ysg-center").getByRole("tab")).toHaveText([
    "最近",
    "返信",
    "自分",
    "承認待ち",
    "検索",
  ]);

  // 一覧の承認ボタン
  const item = w(page).locator(".ysg-list > li").first();
  await expect(item.getByRole("button", { name: "承認" })).toBeVisible();

  // 通知の欄の承認待ちから承認する
  await center.getByRole("tab", { name: "承認待ち" }).click();
  const feedItem = center.locator(".ysg-feed-item", { hasText: "承認して" });
  await feedItem.getByRole("button", { name: "承認" }).click();
  await expect(feedItem).toHaveCount(0);
  await expect(item).not.toHaveClass(/ysg-pending/);
  await expect(w(page).locator(".ysg-count")).toHaveText("1 件のコメント");

  await center.getByRole("tab", { name: "検索" }).click();
  await center.locator(".ysg-search input").fill("承認して");
  await center
    .locator(".ysg-search")
    .getByRole("button", { name: "検索" })
    .click();
  await expect(center.locator(".ysg-feed-item")).toHaveCount(1);

  // 開き直してもログインしたまま
  await page.reload();
  if (!(await w(page).locator(".ysg-center").count()))
    await w(page).locator(".ysg-bell").click();
  await expect(w(page).locator(".ysg-center-foot")).toContainText(
    `${T.adminName} としてログイン中`,
  );
  await w(page)
    .locator(".ysg-center-foot")
    .getByRole("button", { name: "ログアウト" })
    .click();
  await expect(w(page).locator(".ysg-center").getByRole("tab")).toHaveText([
    "最近",
    "返信",
    "自分",
  ]);
  // hash がまだ #yosegaki-admin なのでログインボタンに戻る
  await expect(
    w(page).getByRole("button", { name: T.loginLabel }),
  ).toBeVisible();
});

test("英語・読めないサーバー", async ({ page }) => {
  await T.open(page, "posts/f", { lang: "en" });
  await expect(w(page)).toHaveAttribute("lang", "en");
  await expect(w(page).locator(".ysg-count")).toHaveText("Comments");
  await editor(page).getByPlaceholder("Name").fill("Taro");
  await editor(page).locator("textarea").fill("hello");
  await editor(page).getByRole("button", { name: "Post" }).click();
  await expect(w(page).locator(".ysg-count")).toHaveText("1 comment");
  await expect(w(page).getByRole("button", { name: "Like" })).toHaveText("♡ 0");
  await w(page).locator(".ysg-bell").click();
  await expect(w(page).getByRole("tab", { name: "Recent" })).toHaveAttribute(
    "aria-selected",
    "true",
  );
  await expect(w(page).locator(".ysg-feed-item")).not.toHaveCount(0);

  // API に届かなければ一覧の場所にエラーを出し、「まだ無い」は出さない
  await page.route("**/api/**", (r) => r.abort());
  await T.open(page, "posts/g");
  await expect(w(page).locator(":scope > .ysg-error")).toBeVisible();
  await expect(w(page).locator(".ysg-empty")).toHaveCount(0);
});

test("Turnstile (Cloudflare のテスト用の鍵)", async ({ page }) => {
  test.skip(!TS_BASE, "TS_BASE が無い");
  const loaded: string[] = [];
  page.on("request", (r) => {
    if (r.url().startsWith("https://challenges.cloudflare.com/"))
      loaded.push(r.url());
  });
  const ts = TARGET === "old" ? { server: TS_BASE } : {};
  if (TARGET === "new") await page.goto(`${TS_BASE}/blog/${slug("posts/t")}/`);
  else await T.open(page, "posts/t", ts);
  await expect(w(page).locator(".ysg-count")).toHaveText("コメント");
  expect(loaded).toEqual([]);
  // 投稿欄に触れたら読み、送るときにトークンを取る
  await editor(page).getByPlaceholder("名前").fill("たろう");
  await expect.poll(() => loaded.length).toBeGreaterThan(0);
  await editor(page).locator("textarea").fill("人間です");
  await editor(page).getByRole("button", { name: "送信" }).click();
  await expect(w(page).locator(".ysg-list > li")).toHaveCount(1, {
    timeout: 30_000,
  });
});

// ここから今の版だけ (サーバーが描くので JavaScript が無くても読める・前のホストは移す)
test.describe("今の版だけ", () => {
  test.skip(TARGET === "old", "前の版は埋め込みだけ");

  test.describe("JavaScript なし", () => {
    test.use({ javaScriptEnabled: false });

    test("一覧と件数はサーバーが描き、見出しは 1 つ", async ({ page }) => {
      // posts/a は最初のテストで 2 件書いてある
      await page.goto(current.url("posts/a"));
      const section = page.locator("section.comments");
      await expect(section.locator("h2")).toHaveCount(1);
      await expect(section.locator("h2")).toHaveText("2 件のコメント");
      await expect(section.locator(".ysg-list > li")).toHaveCount(2);
      await expect(section.locator(".ysg-list .ysg-body strong")).toHaveText(
        "こんにちは",
      );
      await expect(section.locator(".ysg-empty")).toBeHidden();
      await expect(section.locator("noscript")).toHaveCount(1);
      // ブログの一覧のカードにも件数が出る
      await page.goto(`${BASE}/blog/`);
      await expect(
        page.locator(`a[href="/blog/${slug("posts/a")}/#comments"]`),
      ).toContainText("2");
    });
  });

  test("書き込みは同じオリジンからだけ (CSRF)", async ({ page }) => {
    const r = await page.request.post(`${BASE}/api/comments`, {
      headers: {
        origin: "https://evil.example",
        "x-visitor": "e2e-csrf-visitor",
      },
      data: { page: threadKey("posts/x"), name: "x", body: "x" },
    });
    expect(r.status()).toBe(403);
    // 記事でないスレッドには書けない
    const r2 = await page.request.post(`${BASE}/api/comments`, {
      headers: { origin: BASE, "x-visitor": "e2e-csrf-visitor" },
      data: { page: "https://doany.io/posts/none/", name: "x", body: "x" },
    });
    expect(r2.status()).toBe(400);
  });

  test("前のホスト (yk.doany.io) はブログへ移す", async ({ page }) => {
    const r = await page.request.get(`${BASE}/embed.js`, {
      headers: { host: "yk.doany.io" },
      maxRedirects: 0,
    });
    expect(r.status()).toBe(301);
    expect(r.headers().location).toBe("https://doany.io/blog/");
  });
});
