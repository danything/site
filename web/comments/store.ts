// コメント欄の状態。書き換えると描き直しを頼む (同じタスクの中の変更はまとめて 1 回)
import {
  Api,
  ApiError,
  type Comment,
  type Feed,
  type List,
  type Sort,
  type Tab,
} from "./api";
import { load, save, visitorId } from "./util";

/** サーバーが data-ysg="text" に置く、後から書く文言 */
export interface Text {
  count0: string;
  count1: string;
  countN: string;
  replyPlaceholder: string;
  preview: string;
  write: string;
  submit: string;
  sending: string;
  verifying: string;
  save: string;
  confirmDelete: string;
  pendingNote: string;
  failed: string;
  previewEmpty: string;
  verifyFailed: string;
  loginAs: string;
  deleted: string;
  emptyRecent: string;
  emptyReplies: string;
  emptyMine: string;
  emptyPending: string;
  emptySearch: string;
}

export interface Author {
  name: string;
  email: string;
  website: string;
  notify: boolean;
}

/** #yosegaki の data-* (BlogComments.cshtml) */
export interface Options {
  page: string;
  lang: string;
  turnstile: string;
  admin: boolean;
  notify: boolean;
  max: number;
  login: string;
}

export const ADMIN_HASH = "#yosegaki-admin";

export class Store {
  readonly api = new Api(visitorId());
  comments: Comment[] = [];
  total = 0;
  count = 0;
  sort: Sort = "newest";
  loading = false;
  /** 一覧を一度でも取れたか (取れるまではサーバーが描いたものを残す) */
  loaded = false;
  error = "";
  admin: string | null = null;
  author: Author;
  replies: Comment[] = [];
  seen: string;
  centerOpen = false;
  /** URL の hash が #yosegaki-admin (管理者のログインを出してよい) */
  adminHint = location.hash === ADMIN_HASH;
  replyTo: number | null = null;
  editing: number | null = null;

  private listeners = new Set<() => void>();
  private queued = false;
  private loads = 0;

  constructor(
    readonly o: Options,
    readonly t: Text,
  ) {
    this.author = {
      name: "",
      email: "",
      website: "",
      notify: false,
      ...load<Partial<Author>>("author", {}),
    };
    this.seen = load<string>("seen", "");
  }

  get roots(): Comment[] {
    return this.comments.filter((c) => c.root_id === null);
  }
  get hasMore(): boolean {
    return this.roots.length < this.total;
  }
  get unread(): number {
    return this.replies.filter((c) => c.created_at > this.seen).length;
  }

  countText(n: number): string {
    return n === 0
      ? this.t.count0
      : n === 1
        ? this.t.count1
        : this.t.countN.replace("{n}", String(n));
  }

  /** 描き直しを頼む。同じタスクの中の変更はまとめて 1 回にする */
  changed(): void {
    if (this.queued) return;
    this.queued = true;
    queueMicrotask(() => this.flush());
  }

  flush(): void {
    this.queued = false;
    for (const fn of this.listeners) fn();
  }

  subscribe(fn: () => void): () => void {
    this.listeners.add(fn);
    return () => this.listeners.delete(fn);
  }

  set<K extends keyof this>(key: K, value: this[K]): void {
    if (this[key] === value) return;
    this[key] = value;
    this.changed();
  }

  repliesOf(rootId: number): Comment[] {
    return this.comments.filter((c) => c.root_id === rootId);
  }

  async init(): Promise<void> {
    const tasks = [this.load(true)];
    // 一度も書いたことがなければ返信を確かめる意味がない
    if (load<boolean>("posted", false)) tasks.push(this.loadReplies());
    await Promise.allSettled(tasks);
  }

  async load(reset: boolean): Promise<void> {
    // 並び替えと「もっと見る」が重なったら、後から頼んだものだけ使う
    const n = ++this.loads;
    this.loading = true;
    this.error = "";
    this.changed();
    try {
      const q = new URLSearchParams({
        page: this.o.page,
        sort: this.sort,
        offset: String(reset ? 0 : this.roots.length),
      });
      const r = await this.api.get<List>(`?${q}`);
      if (n !== this.loads) return;
      this.comments = reset ? r.comments : [...this.comments, ...r.comments];
      this.total = r.total;
      this.count = r.count;
      this.admin = r.admin_name;
      this.loaded = true;
    } catch (e) {
      if (n === this.loads) this.error = this.message(e);
    } finally {
      if (n === this.loads) this.loading = false;
      this.changed();
    }
  }

  async loadReplies(): Promise<void> {
    try {
      this.replies = (await this.api.get<Feed>("/feed/replies")).comments;
      this.changed();
    } catch {
      // 取れなければ前の一覧のまま
    }
  }

  feed(kind: Tab, before: number | null, q = ""): Promise<Feed> {
    const params = new URLSearchParams();
    if (before) params.set("before", String(before));
    if (kind === "search" && q) params.set("q", q);
    return this.api.get<Feed>(`/feed/${kind}?${params}`);
  }

  /** hash の変化を追う。戻り値で解除 */
  watchHash(): () => void {
    const on = () => {
      this.adminHint = location.hash === ADMIN_HASH;
      if (this.adminHint) this.centerOpen = true;
      this.changed();
    };
    window.addEventListener("hashchange", on);
    return () => window.removeEventListener("hashchange", on);
  }

  markSeen(): void {
    const latest = this.replies[0]?.created_at;
    if (latest && latest > this.seen) {
      this.seen = latest;
      save("seen", latest);
      this.changed();
    }
  }

  /** 名前などを書き換えて覚える (投稿欄どうしで同じものを見る) */
  setAuthor(patch: Partial<Author>): void {
    this.author = { ...this.author, ...patch };
    this.changed();
  }

  saveAuthor(): void {
    save("author", this.author);
  }

  async post(
    body: string,
    parentId: number | null,
    turnstile?: string,
  ): Promise<Comment> {
    this.saveAuthor();
    const r = await this.api.post<{ comment: Comment }>("", {
      page: this.o.page,
      parent_id: parentId,
      name: this.author.name,
      email: this.author.email,
      website: this.author.website,
      notify: this.author.notify,
      body,
      turnstile,
    });
    save("posted", true);
    const c = r.comment;
    if (c.root_id === null) {
      this.comments =
        this.sort === "oldest" ? [...this.comments, c] : [c, ...this.comments];
      this.total += 1;
    } else this.comments = [...this.comments, c];
    if (c.status === "approved") this.count += 1;
    this.replyTo = null;
    this.changed();
    return c;
  }

  async preview(body: string): Promise<string> {
    return (await this.api.post<{ body_html: string }>("/preview", { body }))
      .body_html;
  }

  async edit(id: number, body: string): Promise<void> {
    const r = await this.api.patch<{ comment: Comment }>(`/${id}`, { body });
    this.replace(r.comment);
    this.editing = null;
    this.changed();
  }

  async remove(id: number): Promise<void> {
    const r = await this.api.delete<{ id: number; tombstone: boolean }>(
      `/${id}`,
    );
    const c = this.comments.find((x) => x.id === id);
    if (r.tombstone && c)
      this.replace({
        ...c,
        status: "deleted",
        name: "",
        body_html: "",
        body_md: "",
        avatar: null,
        can_edit: false,
      });
    else if (!r.tombstone) {
      this.comments = this.comments.filter((x) => x.id !== id);
      if (c?.root_id === null) this.total -= 1;
    }
    this.changed();
    await this.load(true);
  }

  async like(c: Comment): Promise<void> {
    const r = await this.api.put<{ likes: number; liked: boolean }>(
      `/${c.id}/like`,
      { value: !c.liked },
    );
    this.replace({ ...c, ...r });
    this.changed();
  }

  async approve(id: number): Promise<Comment> {
    const r = await this.api.post<{ comment: Comment }>(`/${id}/approve`, {});
    if (this.comments.some((x) => x.id === id)) {
      this.replace(r.comment);
      this.count += 1;
      this.changed();
    }
    return r.comment;
  }

  /** IdP へ移る。戻ってくると管理者の Cookie が付いていて、この記事のコメント欄に戻る */
  login(): void {
    const back = `${location.pathname}${ADMIN_HASH}`;
    location.assign(`${this.o.login}?return=${encodeURIComponent(back)}`);
  }

  async logout(): Promise<void> {
    await this.api.delete("/session");
    this.admin = null;
    await this.load(true);
  }

  message(e: unknown): string {
    if (e instanceof ApiError && e.message) return e.message;
    return this.t.failed;
  }

  private replace(c: Comment): void {
    this.comments = this.comments.map((x) => (x.id === c.id ? c : x));
  }
}
