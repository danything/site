/**
 * ブログのコメント欄 (#yosegaki。src/Doany/Pages/Blog/BlogComments.cshtml)。
 * 一覧はサーバーが描いてあるので JavaScript が無くても読める。ここは開いたときに見ている人の一覧
 * (自分の承認待ち・いいね・直せるか・管理者) を取り直して描き直し、書く・返信・いいね・直す・消す・通知の欄・管理者を受け持つ。
 * 部品の形はサーバーの <template> を写す (comments/dom.ts)
 */
/// <reference lib="dom" />
import type { Sort } from "./comments/api";
import { Center, flash } from "./comments/center";
import { part, place, setHost, text, attr, cls, keyed } from "./comments/dom";
import { Editor } from "./comments/editor";
import { CommentItem } from "./comments/item";
import { Store, type Text } from "./comments/store";

function mount(host: HTMLElement): void {
  setHost(host);
  const d = host.dataset;
  const store = new Store(
    {
      page: d.page ?? "",
      lang: document.documentElement.lang || "ja",
      turnstile: d.turnstile ?? "",
      admin: d.admin === "true",
      notify: d.notify === "true",
      max: Number(d.max ?? 4000),
      login: d.login ?? "",
    },
    JSON.parse(
      part(host, 'script[data-ysg="text"]').textContent ?? "{}",
    ) as Text,
  );

  const root = part(host, ".ysg");
  const head = part(root, ".ysg-head");
  const count = part(head, ".ysg-count");
  const tools = part(head, ".ysg-tools");
  const select = part<HTMLSelectElement>(tools, ".ysg-select");
  select.hidden = false;
  select.addEventListener("change", () => {
    store.sort = select.value as Sort;
    store.load(true);
  });
  const bell = part<HTMLButtonElement>(tools, ".ysg-bell");
  bell.hidden = false;
  const bellText = bell.firstChild!;
  const badge = part(bell, ".ysg-badge");
  bell.addEventListener("click", () => {
    store.centerOpen = !store.centerOpen;
    store.changed();
  });
  const list = part(root, ".ysg-list");
  const items = new Map<number, CommentItem>();
  const ssr = Array.from(list.children);
  const empty = part(root, ".ysg-empty");
  empty.hidden = false;
  const more = part<HTMLButtonElement>(root, ".ysg-more");
  more.hidden = false;
  more.addEventListener("click", () => store.load(false));
  const noscript = root.querySelector("noscript");
  const error = document.createElement("p");
  error.className = "ysg-error";
  const editor = new Editor(store);
  let center: Center | null = null;

  function update() {
    text(count, store.countText(store.count));
    if (select.value !== store.sort) select.value = store.sort;
    cls(bell, "ysg-btn ysg-bell", { "ysg-active": store.centerOpen });
    attr(bell, "aria-expanded", String(store.centerOpen));
    text(badge, String(store.unread));
    place(bell, [bellText, store.unread > 0 && badge]);
    place(tools, [store.count > 1 && select, bell]);

    if (store.centerOpen && !center) center = new Center(store);
    else if (!store.centerOpen && center) {
      center.destroy();
      center = null;
    }
    center?.update();
    editor.update();
    text(error, store.error);
    // 一覧を取れるまではサーバーが描いたものを残す
    if (store.loaded)
      place(
        list,
        keyed(items, store.roots, () => new CommentItem(store, true)),
      );
    attr(more, "disabled", store.loading);
    const shown = store.loaded ? store.comments.length : ssr.length;
    place(root, [
      head,
      center?.el,
      editor.el,
      !!store.error && error,
      list,
      // 初めの読み込みの間はサーバーが描いた「まだ無い」を残す (消すと下が跳ねる)
      shown === 0 && !(store.loading && store.loaded) && !store.error && empty,
      store.loaded && store.hasMore && more,
      noscript,
    ]);
  }

  store.subscribe(update);
  update();
  store.watchHash();
  store.init().then(() => {
    // 描き終えてから飛ぶ
    store.flush();
    // 管理者用のリンクで来たら通知の欄を開いておく (ログインの前ならログインのボタン、ログインから戻ったら承認待ちと検索)
    if (store.adminHint) {
      store.centerOpen = true;
      store.flush();
    }
    // #ysg-<id> で来たらそこまで飛ぶ
    const m = location.hash.match(/^#ysg-(\d+)$/);
    const el = m && document.getElementById(`ysg-${m[1]}`);
    if (!el) return;
    el.scrollIntoView({ block: "center" });
    flash(el);
  });
}

declare global {
  interface Document {
    prerendering?: boolean;
  }
}

// 裏で描いている間 (Speculation Rules の prerender) は取りに行かない。開かれてから見ている人の一覧を取る
const start = () => {
  const host = document.getElementById("yosegaki");
  if (host) mount(host);
};
if (document.prerendering)
  document.addEventListener("prerenderingchange", start, { once: true });
else start();
// sutto.js が別の記事に入れ替えた後。戻る・進むで戻したものは、動いたまま残っている
document.addEventListener("sutto:load", (e) => {
  if (!(e as CustomEvent<{ restored: boolean }>).detail.restored) start();
});
export {};
