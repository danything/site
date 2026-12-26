/*
 * ブログのページのスクリプト (Pages/Blog/)。どれも要素があるときだけ動き、無くても読める (JavaScript が無くても本文・目次・リンクは使える)
 * - コードのコピー (.code): ボタンを足す
 * - URL のコピー (.copy-url): 押せるようにする (クリップボードがあるときだけ見せる)
 * - 目次 (.toc): 読んでいる節に aria-current を付ける
 * - 画像の拡大 (img[data-zoom]): <dialog> で開く。開閉は CSS (透明度)
 * sutto.js が本文を入れ替えた後 (sutto:load) は、新しい本文に付け直す。戻る・進むで戻した本文には付いたまま残っている
 */
/// <reference lib="dom" />

// 続けて押しても元の字に戻るよう、元の字は最初に 1 回だけ覚える
const flashing = new Map<
  HTMLElement,
  { before: string | null; timer: number }
>();
const flash = (button: HTMLElement, text: string) => {
  const now = flashing.get(button);
  clearTimeout(now?.timer);
  const before = now ? now.before : button.textContent;
  button.textContent = text;
  const timer = window.setTimeout(() => {
    button.textContent = before;
    flashing.delete(button);
  }, 1500);
  flashing.set(button, { before, timer });
};

const copy = async (button: HTMLElement, text: string, done = "") => {
  try {
    await navigator.clipboard.writeText(text);
    // 印 (svg) は残し、字だけ替える
    flash(button.querySelector("span") ?? button, done);
  } catch {
    // 許されないときは何もしない
  }
};

const start = () => {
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
          for (const prompt of clone.querySelectorAll(".prompt"))
            prompt.remove();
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

  const toc = document.querySelector<HTMLElement>(".toc");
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
      // 目次が長くて中で動くとき、選んでいる項目を見える所に入れる (ページは動かさない)
      const box = toc.getBoundingClientRect();
      const row = links.get(first)?.getBoundingClientRect();
      if (row && row.top < box.top) toc.scrollTop -= box.top - row.top;
      else if (row && row.bottom > box.bottom)
        toc.scrollTop += row.bottom - box.bottom;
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
    document.querySelector("main")?.append(dialog);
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
};
start();
document.addEventListener("sutto:load", (e) => {
  if (!(e as CustomEvent<{ restored: boolean }>).detail.restored) start();
});

export {};
