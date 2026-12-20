// 通知の欄 (最近・自分宛ての返信・自分の書き込み。管理者なら承認待ちと検索)。形は <template data-ysg="center"> と "feed-item"
import type { Comment, Tab } from "./api";
import { attr, clone, cls, keyed, part, place, text } from "./dom";
import type { Store } from "./store";
import { excerpt, relativeTime } from "./util";

class FeedItem {
  readonly el: HTMLLIElement;
  private c!: Comment;
  private img: HTMLImageElement;
  private main: HTMLElement;
  private meta: HTMLElement;
  private name: HTMLElement;
  private adminTag: HTMLElement;
  private pendingTag: HTMLElement;
  private time: HTMLElement;
  private page: HTMLAnchorElement;
  private excerpt: HTMLElement;
  private actions: HTMLElement;
  private approveBtn: HTMLButtonElement;
  private deleteBtn: HTMLButtonElement;

  constructor(private center: Center) {
    const el = clone<HTMLLIElement>("feed-item");
    this.el = el;
    this.img = part(el, "img");
    this.main = part(el, ".ysg-feed-main");
    this.meta = part(el, ".ysg-meta");
    this.name = part(el, ".ysg-name");
    this.adminTag = part(el, ".ysg-tag-admin");
    this.pendingTag = part(el, ".ysg-tag-pending");
    this.time = part(el, ".ysg-time");
    this.page = part(el, ".ysg-feed-page");
    this.page.addEventListener("click", (ev) => center.jump(ev, this.c));
    this.excerpt = part(el, ".ysg-feed-text");
    this.actions = part(el, ".ysg-actions");
    this.approveBtn = part(el, '[data-act="approve"]');
    this.approveBtn.addEventListener("click", () => center.approve(this.c));
    this.deleteBtn = part(el, '[data-act="delete"]');
    this.deleteBtn.addEventListener("click", () => center.del(this.c));
  }

  update(c: Comment): void {
    this.c = c;
    const store = this.center.store;
    const pending = c.status === "pending";
    cls(this.el, "ysg-feed-item", { "ysg-pending": pending });
    if (c.avatar) attr(this.img, "src", c.avatar);
    text(this.name, c.status === "deleted" ? store.t.deleted : c.name);
    attr(this.time, "datetime", c.created_at);
    text(this.time, relativeTime(c.created_at, store.o.lang));
    place(this.meta, [
      this.name,
      c.is_admin && this.adminTag,
      pending && this.pendingTag,
      this.time,
    ]);
    attr(this.page, "href", `${c.page.url || c.page.key}#ysg-${c.id}`);
    text(this.page, c.page.title || c.page.key);
    text(this.excerpt, excerpt(c.body_html));
    const admin = !!store.admin && c.status !== "deleted";
    place(this.actions, [pending && this.approveBtn, this.deleteBtn]);
    place(this.main, [
      this.meta,
      this.page,
      this.excerpt,
      admin && this.actions,
    ]);
    place(this.el, [c.avatar && this.img, this.main]);
  }

  destroy(): void {}
}

export class Center {
  readonly el: HTMLElement;
  private tab: Tab = "recent";
  private items: Comment[] = [];
  private nextBefore: number | null = null;
  private loading = false;
  private error = "";

  private tabsEl: HTMLElement;
  private tabBtns = new Map<Tab, HTMLButtonElement>();
  private repliesBadge: HTMLElement;
  private search: HTMLFormElement;
  private query: HTMLInputElement;
  private searchBtn: HTMLButtonElement;
  private errorEl: HTMLElement;
  private feed: HTMLElement;
  private parts = new Map<number, FeedItem>();
  private empty: HTMLElement;
  private more: HTMLButtonElement;
  private foot: HTMLElement;
  private loginAs: HTMLElement;
  private logoutBtn: HTMLButtonElement;
  private login: HTMLElement;

  constructor(readonly store: Store) {
    const el = clone("center");
    this.el = el;
    this.tabsEl = part(el, ".ysg-tabs");
    for (const btn of el.querySelectorAll<HTMLButtonElement>("[data-tab]")) {
      const key = btn.dataset.tab as Tab;
      btn.addEventListener("click", () => this.open(key));
      this.tabBtns.set(key, btn);
    }
    this.repliesBadge = part(this.tabsEl, ".ysg-badge");
    this.search = part(el, ".ysg-search");
    this.search.addEventListener("submit", (ev) => {
      ev.preventDefault();
      this.open("search");
    });
    this.query = part(this.search, "input");
    this.searchBtn = part(this.search, "button");
    this.errorEl = part(el, ":scope > .ysg-error");
    this.feed = part(el, ".ysg-feed");
    this.empty = part(this.feed, ".ysg-empty");
    this.more = part(el, ":scope > .ysg-more");
    this.more.addEventListener("click", () => this.open(this.tab, true));
    this.foot = part(el, ".ysg-center-foot");
    this.loginAs = part(this.foot, ":scope > .ysg-muted");
    this.logoutBtn = part(this.foot, '[data-act="logout"]');
    this.logoutBtn.addEventListener("click", () => this.logout());
    this.login = part(this.foot, ".ysg-login");
    part(this.login, '[data-act="login"]').addEventListener("click", () =>
      store.login(),
    );
    // 未読があるなら返信のタブから開く
    this.open(store.unread > 0 ? "replies" : "recent");
  }

  private get tabs(): Tab[] {
    return this.store.admin
      ? ["recent", "replies", "mine", "pending", "search"]
      : ["recent", "replies", "mine"];
  }

  update(): void {
    const { store } = this;
    const tabs = this.tabs;
    if (!tabs.includes(this.tab)) this.tab = "recent";
    place(
      this.tabsEl,
      tabs.map((key) => {
        const btn = this.tabBtns.get(key)!;
        const active = this.tab === key;
        cls(btn, "ysg-tab", { "ysg-active": active });
        attr(btn, "aria-selected", String(active));
        if (key === "replies") {
          text(this.repliesBadge, String(store.unread));
          place(btn, [btn.firstChild, store.unread > 0 && this.repliesBadge]);
        }
        return btn;
      }),
    );
    attr(this.searchBtn, "disabled", this.loading);
    text(this.errorEl, this.error);
    cls(this.feed, "ysg-feed", { "ysg-loading": this.loading });
    attr(this.feed, "aria-busy", String(this.loading));
    const t = store.t;
    text(
      this.empty,
      {
        recent: t.emptyRecent,
        replies: t.emptyReplies,
        mine: t.emptyMine,
        pending: t.emptyPending,
        search: t.emptySearch,
      }[this.tab],
    );
    const rows = keyed(this.parts, this.items, () => new FeedItem(this));
    place(this.feed, rows.length ? rows : [!this.loading && this.empty]);
    attr(this.more, "disabled", this.loading);

    const admin = store.admin;
    const showFoot = store.o.admin && (!!admin || store.adminHint);
    if (admin) text(this.loginAs, t.loginAs.replace("{name}", admin));
    place(this.foot, admin ? [this.loginAs, this.logoutBtn] : [this.login]);
    place(this.el, [
      this.tabsEl,
      this.tab === "search" && this.search,
      this.error && this.errorEl,
      this.feed,
      this.nextBefore !== null && this.more,
      showFoot && this.foot,
    ]);
  }

  destroy(): void {
    this.parts.clear();
  }

  // 切り替え中も前の一覧を残す。空にしてから取りに行くと高さが伸縮して下のコメント欄が跳ねる
  private async open(next: Tab, more = false): Promise<void> {
    const { store } = this;
    if (!more) {
      this.tab = next;
      this.nextBefore = null;
    }
    this.loading = true;
    this.error = "";
    store.changed();
    try {
      const r = await store.feed(
        next,
        more ? this.nextBefore : null,
        this.query.value.trim(),
      );
      // 待っている間に別のタブへ移っていたら捨てる
      if (this.tab !== next) return;
      this.items = more ? [...this.items, ...r.comments] : r.comments;
      this.nextBefore = r.comments.length === 20 ? r.next_before : null;
      if (next === "replies") store.markSeen();
    } catch (e) {
      if (this.tab === next) this.error = store.message(e);
    } finally {
      if (this.tab === next) this.loading = false;
      store.changed();
    }
  }

  jump(ev: MouseEvent, c: Comment): void {
    if (c.page.key !== this.store.o.page) return;
    const el = document.getElementById(`ysg-${c.id}`);
    if (!el) return;
    ev.preventDefault();
    el.scrollIntoView({ behavior: "smooth", block: "center" });
    flash(el);
  }

  async approve(c: Comment): Promise<void> {
    try {
      const updated = await this.store.approve(c.id);
      this.items =
        this.tab === "pending"
          ? this.items.filter((x) => x.id !== c.id)
          : this.items.map((x) => (x.id === c.id ? updated : x));
    } catch (e) {
      this.error = this.store.message(e);
    }
    this.store.changed();
  }

  async del(c: Comment): Promise<void> {
    if (!confirm(this.store.t.confirmDelete)) return;
    try {
      await this.store.remove(c.id);
      this.items = this.items.filter((x) => x.id !== c.id);
    } catch (e) {
      this.error = this.store.message(e);
    }
    this.store.changed();
  }

  private async logout(): Promise<void> {
    try {
      await this.store.logout();
    } catch (e) {
      this.error = this.store.message(e);
    }
    this.store.changed();
  }
}

/** 飛んできたコメントを一瞬だけ色づける (CSS の透明度だけ) */
export function flash(el: Element): void {
  el.classList.add("ysg-flash");
  setTimeout(() => el.classList.remove("ysg-flash"), 2000);
}
