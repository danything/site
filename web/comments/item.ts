// コメント 1 件。形は <template data-ysg="comment"> (サーバーが描く一覧と同じ BlogComment.cshtml)。
// 根は返信を平らに抱える (返信の返信も根の下に並べる)
import type { Comment } from "./api";
import { attr, clone, cls, keyed, part, place, text } from "./dom";
import { Editor } from "./editor";
import type { Store } from "./store";
import { absoluteTime, relativeTime } from "./util";

export class CommentItem {
  readonly el: HTMLLIElement;
  private c!: Comment;
  private busy = false;

  private row: HTMLElement;
  private img: HTMLImageElement;
  private blank: HTMLElement;
  private main: HTMLElement;
  private meta: HTMLElement;
  private link: HTMLAnchorElement;
  private name: HTMLElement;
  private deletedName: HTMLElement;
  private adminTag: HTMLElement;
  private pendingTag: HTMLElement;
  private replyTo: HTMLElement;
  private time: HTMLTimeElement;
  private edited: HTMLElement;
  private body: HTMLElement;
  private html: string | null = null;
  private actions: HTMLElement;
  private likeBtn: HTMLButtonElement;
  private heart: HTMLElement;
  private likes: Text;
  private replyBtn: HTMLButtonElement;
  private editBtn: HTMLButtonElement;
  private deleteBtn: HTMLButtonElement;
  private approveBtn: HTMLButtonElement;
  private editor: Editor | null = null;
  private replyEditor: Editor | null = null;
  private list: HTMLElement;
  private children = new Map<number, CommentItem>();

  constructor(
    private store: Store,
    private root: boolean,
  ) {
    const el = clone<HTMLLIElement>("comment");
    this.el = el;
    this.row = part(el, ".ysg-row");
    this.img = part(el, "img.ysg-avatar");
    this.blank = part(el, ".ysg-avatar-blank");
    this.main = part(el, ".ysg-main");
    this.meta = part(el, ".ysg-meta");
    this.link = part(el, "a.ysg-name");
    this.name = part(el, "span.ysg-name:not(.ysg-muted)");
    this.deletedName = part(el, "span.ysg-name.ysg-muted");
    this.adminTag = part(el, ".ysg-tag-admin");
    this.pendingTag = part(el, ".ysg-tag-pending");
    this.replyTo = part(el, ".ysg-replyto");
    this.time = part(el, ".ysg-time");
    this.edited = part(el, ".ysg-edited");
    this.body = part(el, ".ysg-body");
    this.actions = part(el, ".ysg-actions");
    this.likeBtn = part(el, ".ysg-like");
    this.heart = part(this.likeBtn, "span");
    this.likes = document.createTextNode("");
    this.likeBtn.replaceChildren(this.heart, this.likes);
    this.likeBtn.addEventListener("click", () => this.like());
    this.replyBtn = part(el, '[data-act="reply"]');
    this.replyBtn.addEventListener("click", () => {
      store.editing = null;
      store.replyTo = store.replyTo === this.c.id ? null : this.c.id;
      store.changed();
    });
    this.editBtn = part(el, '[data-act="edit"]');
    this.editBtn.addEventListener("click", () => {
      store.replyTo = null;
      store.editing = store.editing === this.c.id ? null : this.c.id;
      store.changed();
    });
    this.deleteBtn = part(el, '[data-act="delete"]');
    this.deleteBtn.addEventListener("click", () => this.del());
    this.approveBtn = part(el, '[data-act="approve"]');
    this.approveBtn.addEventListener("click", () => this.approve());
    this.list = part(el, ".ysg-replies");
  }

  update(c: Comment): void {
    this.c = c;
    const { store } = this;
    const deleted = c.status === "deleted";
    const pending = c.status === "pending";
    const editing = store.editing === c.id;
    cls(this.el, "ysg-comment", {
      "ysg-root": this.root,
      "ysg-reply": !this.root,
      "ysg-pending": pending,
      "ysg-deleted": deleted,
      "ysg-mine": c.is_mine,
    });
    attr(this.el, "id", `ysg-${c.id}`);
    if (c.avatar) attr(this.img, "src", c.avatar);

    let name: HTMLElement = this.deletedName;
    if (!deleted) {
      name = c.website ? this.link : this.name;
      if (c.website) attr(this.link, "href", c.website);
      text(name, c.name);
    }
    // 返信の返信だけ「@誰宛て」を出す。根への直接の返信は位置で分かる
    const showReplyTo = !this.root && c.parent_id !== c.root_id && !!c.reply_to;
    if (showReplyTo) text(this.replyTo, `@${c.reply_to}`);
    attr(this.time, "datetime", c.created_at);
    attr(this.time, "title", absoluteTime(c.created_at, store.o.lang));
    text(this.time, relativeTime(c.created_at, store.o.lang));
    place(this.meta, [
      name,
      !deleted && c.is_admin && this.adminTag,
      !deleted && pending && this.pendingTag,
      !deleted && showReplyTo && this.replyTo,
      this.time,
      c.edited && !deleted && this.edited,
    ]);

    if (editing) {
      this.editor ??= new Editor(store, {
        editId: c.id,
        initial: c.body_md,
        onclose: () => {
          store.editing = null;
          store.changed();
        },
      });
      this.editor.update();
    } else this.closeEditor();
    if (!deleted && !editing && this.html !== c.body_html) {
      this.body.innerHTML = c.body_html;
      this.html = c.body_html;
    }

    cls(this.likeBtn, "ysg-act ysg-like", { "ysg-liked": c.liked });
    attr(this.likeBtn, "disabled", pending || this.busy);
    text(this.heart, c.liked ? "♥" : "♡");
    text(this.likes, ` ${c.likes}`);
    place(this.actions, [
      this.likeBtn,
      !pending && this.replyBtn,
      c.can_edit && this.editBtn,
      c.can_edit && this.deleteBtn,
      !!store.admin && pending && this.approveBtn,
    ]);

    if (store.replyTo === c.id) {
      this.replyEditor ??= new Editor(store, {
        parentId: c.id,
        parentName: c.name,
        onclose: () => {
          store.replyTo = null;
          store.changed();
        },
      });
      this.replyEditor.update();
    } else this.closeReply();

    place(this.main, [
      this.meta,
      editing ? this.editor?.el : !deleted && this.body,
      !deleted && !editing && this.actions,
      this.replyEditor?.el,
    ]);
    place(this.row, [c.avatar ? this.img : this.blank, this.main]);

    const replies = this.root ? store.repliesOf(c.id) : [];
    place(
      this.list,
      keyed(this.children, replies, () => new CommentItem(store, false)),
    );
    place(this.el, [this.row, replies.length > 0 && this.list]);
  }

  destroy(): void {
    this.closeEditor();
    this.closeReply();
    for (const p of this.children.values()) p.destroy();
    this.children.clear();
  }

  private closeEditor(): void {
    this.editor?.destroy();
    this.editor = null;
  }

  private closeReply(): void {
    this.replyEditor?.destroy();
    this.replyEditor = null;
  }

  private async like(): Promise<void> {
    if (this.busy) return;
    this.busy = true;
    this.store.changed();
    try {
      await this.store.like(this.c);
    } catch (e) {
      this.store.error = this.store.message(e);
    } finally {
      this.busy = false;
      this.store.changed();
    }
  }

  private async del(): Promise<void> {
    if (!confirm(this.store.t.confirmDelete)) return;
    try {
      await this.store.remove(this.c.id);
    } catch (e) {
      this.store.error = this.store.message(e);
      this.store.changed();
    }
  }

  private async approve(): Promise<void> {
    try {
      await this.store.approve(this.c.id);
    } catch (e) {
      this.store.error = this.store.message(e);
      this.store.changed();
    }
  }
}
