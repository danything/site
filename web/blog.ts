/*
 * ブログのページのスクリプト (Pages/Blog/)。どれも要素があるときだけ動き、無くても読める (JavaScript が無くても本文・目次・リンクは使える)
 * - コードのコピー (.code): ボタンを足す
 * - URL のコピー (.copy-url): 押せるようにする (クリップボードがあるときだけ見せる)
 * - 目次 (.toc): 読んでいる節に aria-current を付ける
 * - 画像の拡大 (img[data-zoom]): <dialog> で開く。開閉は CSS (透明度)
 * - コメント (#yosegaki): 開かれてから yosegaki の embed.js を読む (裏の描画 = prerender の間は読まない)
 */
/// <reference lib="dom" />

declare global {
  interface Document {
    prerendering?: boolean;
  }
  interface Window {
    Yosegaki?: { init(options: Record<string, unknown>): void };
  }
}

const whenActivated = (fn: () => void) => {
  if (document.prerendering)
    document.addEventListener("prerenderingchange", fn, { once: true });
  else fn();
};

const flash = (button: HTMLElement, text: string) => {
  const before = button.textContent;
  button.textContent = text;
  setTimeout(() => (button.textContent = before), 1500);
};

const copy = async (button: HTMLElement, text: string, done = "") => {
  try {
    await navigator.clipboard.writeText(text);
    flash(button, done);
  } catch {
    // 許されないときは何もしない
  }
};

const en = document.documentElement.lang === "en";

if (navigator.clipboard) {
  for (const figure of document.querySelectorAll(".code")) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "code-copy";
    button.textContent = en ? "Copy" : "コピー";
    button.addEventListener("click", () => {
      const lines = [...figure.querySelectorAll(".line")].map((line) => {
        const clone = line.cloneNode(true) as Element;
        for (const prompt of clone.querySelectorAll(".prompt")) prompt.remove();
        return line.querySelector(".prompt")
          ? (clone.textContent ?? "").replace(/^ /, "")
          : (clone.textContent ?? "");
      });
      copy(button, lines.join("\n"), en ? "Copied" : "コピーしました");
    });
    figure.append(button);
  }
  for (const button of document.querySelectorAll<HTMLElement>(".copy-url")) {
    button.hidden = false;
    button.addEventListener("click", () =>
      copy(button, button.dataset.url ?? location.href, button.dataset.done),
    );
  }
}

const toc = document.querySelector(".toc");
if (toc && "IntersectionObserver" in window) {
  const links = new Map(
    [...toc.querySelectorAll("a")].map((a) => [
      decodeURIComponent(a.hash.slice(1)),
      a,
    ]),
  );
  const visible = new Set<string>();
  const update = () => {
    const first = [...links.keys()].find((id) => visible.has(id));
    if (!first) return;
    for (const [id, a] of links)
      id === first
        ? a.setAttribute("aria-current", "true")
        : a.removeAttribute("aria-current");
  };
  const observer = new IntersectionObserver((entries) => {
    for (const e of entries) {
      const id = e.target.querySelector(":scope > :is(h2, h3)")?.id;
      if (!id) continue;
      if (e.isIntersecting) visible.add(id);
      else visible.delete(id);
    }
    update();
  });
  for (const section of document.querySelectorAll(".prose section"))
    observer.observe(section);
}

const zoomable = document.querySelectorAll<HTMLImageElement>(
  ".prose img[data-zoom]",
);
if (zoomable.length > 0) {
  const dialog = document.createElement("dialog");
  dialog.className = "lightbox";
  const close = document.createElement("button");
  close.type = "button";
  close.textContent = en ? "Close" : "閉じる";
  close.addEventListener("click", () => dialog.close());
  const big = document.createElement("img");
  big.alt = "";
  dialog.append(close, big);
  dialog.addEventListener(
    "click",
    (e) => e.target === dialog && dialog.close(),
  );
  document.body.append(dialog);
  for (const img of zoomable) {
    img.tabIndex = 0;
    img.setAttribute("role", "button");
    const open = () => {
      big.src = img.currentSrc || img.src;
      big.alt = img.alt;
      dialog.showModal();
    };
    img.addEventListener("click", open);
    img.addEventListener(
      "keydown",
      (e: KeyboardEvent) =>
        (e.key === "Enter" || e.key === " ") && (e.preventDefault(), open()),
    );
  }
}

const comments = document.getElementById("yosegaki");
if (comments?.dataset.server) {
  const { server, page, url } = comments.dataset;
  const fail = () => {
    comments.dataset.failed = "";
    comments.textContent = en
      ? "Could not load the comments."
      : "コメント欄を読み込めませんでした。";
  };
  whenActivated(() => {
    const script = document.createElement("script");
    script.src = `${server}/embed.js`;
    script.dataset.auto = "false";
    script.fetchPriority = "low";
    script.onload = () =>
      window.Yosegaki
        ? window.Yosegaki.init({
            target: comments,
            server,
            lang: en ? "en" : "ja",
            page,
            url,
            title: document.title,
          })
        : fail();
    script.onerror = fail;
    document.head.append(script);
  });
}
export {};
