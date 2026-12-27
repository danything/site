/*
 * 全ページで読む 1 本のスクリプト。動きは CSS だけで、ここは次の 5 つだけ。どれも data 属性のある要素があるときだけ動く
 * (ページの移動は htmx が変わる所だけを入れ替えるので、入れ替えた後 (htmx:after:settle) にも合わせ直す)
 * - 言語の切り替え ([data-lang-switch]): 選んだ言語を Cookie の lang に置く (1 年)。トップ (/) を開いたときに
 *   サーバーが Accept-Language より先にこれを見る (Shared/Lang.cs)。言語の設定のほかには使わない
 * - 明暗の切り替え ([data-theme-switch]): 押すたびに OS に合わせる → OS と逆 → OS と同じ → OS に合わせる と回る。
 *   選んだものは localStorage の theme に置き、<html data-theme> で CSS に効かせる (描く前に戻すのは Head.cshtml)
 * - トップ (.bento): ソフトウェアで描いている端末を見分けて <html data-lite> を付け、動き続ける飾りを止める
 * - 問い合わせ (form[data-contact]): fetch で送る (JavaScript が無ければ普通のフォームの送信になる)。
 *   ボット対策 (Turnstile) は、このページを開いたときに読んで描き、離れたら片付ける
 * - メールアドレス: Cloudflare が隠して返したものを、入れ替えた後に戻す
 */
/// <reference lib="dom" />
import { loadTurnstile, type TurnstileApi } from "./comments/turnstile";

/* 押された要素か、それを囲む要素のうち selector に合うもの */
const pressed = (event: Event, selector: string) =>
  event.target instanceof Element
    ? event.target.closest<HTMLElement>(selector)
    : null;

document.addEventListener("click", (event) => {
  const link = pressed(event, "[data-lang-switch]");
  if (!link) return;
  const secure = location.protocol === "https:" ? "; Secure" : "";
  document.cookie = `lang=${link.dataset.langSwitch}; Path=/; Max-Age=31536000; SameSite=Lax${secure}`;
});

/* 回る順。OS に合わせるの次は OS と逆の明暗にして、1 回目の押下で必ず見た目が変わるようにする */
const themeOrder = () =>
  matchMedia("(prefers-color-scheme: dark)").matches
    ? ["auto", "light", "dark"]
    : ["auto", "dark", "light"];

const currentTheme = () => {
  const t = document.documentElement.dataset.theme;
  return t === "light" || t === "dark" ? t : "auto";
};

const showTheme = (button: HTMLElement, mode: string) => {
  button.dataset.mode = mode;
  const label =
    button.dataset[`label${mode[0].toUpperCase()}${mode.slice(1)}`] ?? "";
  button.setAttribute("aria-label", label);
  button.title = label;
};

const showThemes = () => {
  for (const button of document.querySelectorAll<HTMLElement>(
    "[data-theme-switch]",
  ))
    showTheme(button, currentTheme());
};
/* 裏で描いたページが開かれたら、合わせ直した明暗 (Head.cshtml) をボタンにも出す */
document.addEventListener("prerenderingchange", showThemes, { once: true });

document.addEventListener("click", (event) => {
  const button = pressed(event, "[data-theme-switch]");
  if (!button) return;
  const modes = themeOrder();
  const next =
    modes[(modes.indexOf(currentTheme()) + 1) % modes.length] ?? "auto";
  const apply = () => {
    if (next === "auto") delete document.documentElement.dataset.theme;
    else document.documentElement.dataset.theme = next;
    /* Turnstile の枠も同じ明暗で描き直す */
    if (widget) startTurnstile();
  };
  /*
   * 画面全体を前の色から次の色へ透明度だけで移す (動きは site.css の「明暗」)。動きを減らす設定と data-lite、
   * 種類 (types) を知らないブラウザ (CSS の :active-view-transition-type も効かない) ではすぐ替える
   */
  if (
    "ViewTransition" in window &&
    "types" in ViewTransition.prototype &&
    !matchMedia("(prefers-reduced-motion: reduce)").matches &&
    !("lite" in document.documentElement.dataset)
  )
    document.startViewTransition({ update: apply, types: ["theme"] });
  else apply();
  try {
    if (next === "auto") localStorage.removeItem("theme");
    else localStorage.setItem("theme", next);
  } catch {
    /* 保存できない (プライベートブラウズなど) ときは、このページの間だけ効く */
  }
  showTheme(button, next);
});

/*
 * ソフトウェアで描いている端末 (GPU が無い・ハードウェアアクセラレーションを切ったブラウザ) では合成まで CPU がやるので、
 * 止まって見ているだけで CPU を使い続ける (GPU を切った Chrome で、見本 4 つが見えていると 1 コアの 2 割ほど)。
 * WebGL の描き手の名前で見分ける (Chrome は SwiftShader、Mesa は llvmpipe・softpipe、Windows は Microsoft Basic Render Driver)。
 * WebGL を作れないときもソフトウェアとみなす。結果はどこにも残さず、トップを開くたびに手の空いたときに 1 回だけ見る
 */
const watchBento = () => {
  if (!document.querySelector(".bento")) return;
  const detect = () => {
    const gl = document.createElement("canvas").getContext("webgl");
    const info = gl?.getExtension("WEBGL_debug_renderer_info");
    const renderer = info
      ? String(gl?.getParameter(info.UNMASKED_RENDERER_WEBGL))
      : "";
    gl?.getExtension("WEBGL_lose_context")?.loseContext();
    if (!gl || /swiftshader|llvmpipe|softpipe|basic render/i.test(renderer))
      document.documentElement.dataset.lite = "";
  };
  if ("requestIdleCallback" in window) requestIdleCallback(detect);
  else setTimeout(detect, 0);
};

/*
 * Cloudflare はメールアドレスを隠して返し、ページを読んだときに 1 回だけ戻す。入れ替えた本文と足のものはここで戻す。
 * 初めの 1 バイトが鍵で、残りをそれで XOR した 16 進の字
 */
const decode = (hex: string) => {
  const [key = 0, ...rest] = (hex.match(/../g) ?? []).map((h) =>
    Number.parseInt(h, 16),
  );
  return String.fromCharCode(...rest.map((c) => c ^ key));
};
const showEmails = () => {
  const path = "/cdn-cgi/l/email-protection#";
  for (const a of document.querySelectorAll<HTMLAnchorElement>(
    `a[href^="${path}"]`,
  ))
    a.href = `mailto:${decode(a.hash.slice(1))}`;
  for (const el of document.querySelectorAll<HTMLElement>("[data-cfemail]"))
    el.replaceWith(decode(el.dataset.cfemail ?? ""));
};

/* お問い合わせの Turnstile。戻ったときも枠の中身 (iframe) は動かなくなっているので、毎回描き直す */
let widget: { api: TurnstileApi; id: string } | undefined;
const showTurnstile = async () => {
  widget?.api.remove(widget.id);
  widget = undefined;
  const box = document.querySelector<HTMLElement>(".turnstile");
  if (!box) return;
  const api = await loadTurnstile();
  /* 読んでいる間に離れたか、先に描いていた */
  if (!box.isConnected || widget) return;
  const id = api.render(box, {
    sitekey: box.dataset.sitekey,
    language: document.documentElement.lang,
    theme: currentTheme(),
  });
  widget = { api, id };
};
const startTurnstile = () =>
  showTurnstile().catch((e) => console.warn("[contact] turnstile", e));

showThemes();
watchBento();
startTurnstile();
// htmx は同じ id の要素を次のページへ移して残す。コメント欄が前の記事のまま動き続けないよう、id を外して作り直させる
document.addEventListener("htmx:before:swap", () => {
  for (const el of document.querySelectorAll("main [id]"))
    el.removeAttribute("id");
});
document.addEventListener("htmx:after:settle", () => {
  showThemes();
  watchBento();
  showEmails();
  startTurnstile();
});

/*
 * 入力の検査はブラウザ (required・maxlength・type="email") に任せ、サーバーの結果だけを表示する。
 * 応答は Contact.cs の { ok } か { ok: false, error, fields }
 */
document.addEventListener("submit", async (event) => {
  const form = event.target;
  if (!(form instanceof HTMLFormElement && form.matches("[data-contact]")))
    return;
  event.preventDefault();
  const status = form.querySelector<HTMLElement>("[data-contact-status]")!;
  const button = form.querySelector<HTMLButtonElement>("button[type=submit]")!;
  if (button.disabled) return;

  const showError = (code: string, invalid: string[] = []) => {
    for (const name of ["name", "email", "company", "message"]) {
      const el = form.elements.namedItem(name);
      if (!(
        el instanceof HTMLInputElement || el instanceof HTMLTextAreaElement
      ))
        continue;
      if (invalid.includes(name)) {
        el.setAttribute("aria-invalid", "true");
        el.setAttribute("aria-describedby", `${name}-error`);
      } else {
        el.removeAttribute("aria-invalid");
        el.removeAttribute("aria-describedby");
      }
    }
    status.textContent =
      status.getAttribute(`data-msg-${code}`) ??
      status.getAttribute("data-msg-unavailable") ??
      "";
    status.hidden = false;
    status.focus();
  };

  const label = button.textContent;
  button.disabled = true;
  button.setAttribute("aria-busy", "true");
  button.textContent = button.dataset.sending ?? label;
  try {
    const res = await fetch(form.action, {
      method: "POST",
      headers: { Accept: "application/json" },
      body: new URLSearchParams(
        new FormData(form) as unknown as Record<string, string>,
      ),
    });
    const data = (await res.json().catch(() => ({}))) as {
      ok?: boolean;
      error?: string;
      fields?: string[];
    };
    if (res.ok && data.ok) {
      location.assign(form.dataset.thanks ?? "/");
      return;
    }
    showError(data.error ?? "unavailable", data.fields);
  } catch {
    showError("network");
  }
  button.disabled = false;
  button.removeAttribute("aria-busy");
  button.textContent = label;
  /* トークンは 1 回しか使えないので、送り直せるように取り直す */
  if (form.isConnected) widget?.api.reset(widget.id);
});
