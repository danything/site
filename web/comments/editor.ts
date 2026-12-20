// 投稿欄。トップ・返信・直すで共通。形は <template data-ysg="editor">
import { attr, clone, cls, part, place, text } from "./dom";
import type { Author, Store } from "./store";
import { Challenge, loadTurnstile } from "./turnstile";

interface EditorState {
  body: string;
  previewing: boolean;
  sending: boolean;
  verifying: boolean;
  error: string;
  notice: string;
}

export interface EditorProps {
  /** 返信先。トップなら null */
  parentId?: number | null;
  parentName?: string;
  /** 直すときの対象 */
  editId?: number | null;
  initial?: string;
  onclose?: () => void;
}

// 本文の欄とラベルを結ぶ id の通し番号 (投稿欄はいくつも開く)
let seq = 0;

export class Editor {
  readonly el: HTMLFormElement;
  private parentId: number | null;
  private editId: number | null;
  private isEdit: boolean;
  private onclose?: () => void;

  private body: string;
  private previewing = false;
  private sending = false;
  private verifying = false;
  private error = "";
  private notice = "";
  private challenge: Promise<Challenge> | null = null;
  private destroyed = false;

  private fields: HTMLElement | null;
  private inputs: [keyof Author, HTMLInputElement][] = [];
  private hp: HTMLInputElement;
  private textLabel: HTMLLabelElement;
  private textarea: HTMLTextAreaElement;
  private preview: HTMLElement;
  private turnstileEl: HTMLElement;
  private foot: HTMLElement;
  private check: HTMLLabelElement;
  private notify: HTMLInputElement;
  private spacer: HTMLElement;
  private errorEl: HTMLElement;
  private noticeEl: HTMLElement;
  private previewBtn: HTMLButtonElement;
  private cancelBtn: HTMLButtonElement | null;
  private submitBtn: HTMLButtonElement;

  constructor(
    private store: Store,
    props: EditorProps = {},
  ) {
    this.parentId = props.parentId ?? null;
    this.editId = props.editId ?? null;
    this.isEdit = this.editId !== null;
    this.onclose = props.onclose;
    this.body = props.initial ?? "";
    const t = store.t;
    const small = this.parentId !== null || this.isEdit;

    const el = clone<HTMLFormElement>("editor");
    this.el = el;
    this.fields = part(el, ".ysg-fields");
    for (const key of ["name", "email", "website"] as const) {
      const input = part<HTMLInputElement>(this.fields, `input[name="${key}"]`);
      input.addEventListener("input", () =>
        store.setAuthor({ [key]: input.value }),
      );
      input.addEventListener("change", () => store.saveAuthor());
      this.inputs.push([key, input]);
    }
    // 直すときは名前などを出さない
    if (this.isEdit) this.fields = null;
    // ハニーポット。人間には見えない
    this.hp = part(el, ".ysg-hp");
    this.textarea = part(el, ".ysg-textarea");
    this.textLabel = part(el, ".ysg-text-label");
    this.textarea.id = `ysg-text-${++seq}`;
    this.textLabel.htmlFor = this.textarea.id;
    this.textarea.rows = small ? 3 : 4;
    if (this.parentId !== null)
      this.textarea.placeholder = t.replyPlaceholder.replace(
        "{name}",
        props.parentName ?? "",
      );
    this.textarea.value = this.body;
    this.textarea.addEventListener("input", () => {
      this.body = this.textarea.value;
      store.changed();
    });
    this.textarea.addEventListener("keydown", (ev) => {
      if ((ev.ctrlKey || ev.metaKey) && ev.key === "Enter") this.submit(ev);
    });
    this.preview = part(el, ".ysg-preview");
    this.turnstileEl = part(el, ".ysg-turnstile");
    this.foot = part(el, ".ysg-editor-foot");
    this.check = part(el, ".ysg-check");
    this.notify = part(this.check, "input");
    this.notify.addEventListener("change", () => {
      store.setAuthor({ notify: this.notify.checked });
      store.saveAuthor();
    });
    this.spacer = part(el, ".ysg-spacer");
    this.errorEl = part(el, ".ysg-error");
    this.noticeEl = part(el, ".ysg-notice");
    this.previewBtn = part(el, '[data-act="preview"]');
    this.previewBtn.addEventListener("click", () => this.togglePreview());
    const cancel = part<HTMLButtonElement>(el, '[data-act="cancel"]');
    this.cancelBtn = small ? cancel : null;
    cancel.addEventListener("click", () => this.onclose?.());
    this.submitBtn = part(el, 'button[type="submit"]');
    el.addEventListener("submit", (ev) => this.submit(ev));
    // Turnstile は投稿欄に触れたときに初めて読む
    el.addEventListener("focusin", () => this.warmUp());
    this.update();
    if (small) this.focusLater();
  }

  private get siteKey(): string {
    return this.isEdit ? "" : this.store.o.turnstile;
  }

  update(): void {
    const { store, previewing } = this;
    const t = store.t;
    cls(this.el, "ysg-editor", {
      "ysg-editor-reply": this.parentId !== null,
      "ysg-editor-edit": this.isEdit,
    });
    const author = store.author;
    for (const [key, input] of this.inputs) {
      const v = String(author[key] ?? "");
      if (input.value !== v) input.value = v;
    }
    if (this.textarea.value !== this.body) this.textarea.value = this.body;
    const showCheck = !this.isEdit && store.o.notify && !!author.email;
    this.notify.checked = author.notify;
    text(this.errorEl, this.error);
    text(this.noticeEl, this.notice);
    text(this.previewBtn, previewing ? t.write : t.preview);
    attr(this.submitBtn, "disabled", this.sending || !this.body.trim());
    text(
      this.submitBtn,
      this.verifying
        ? t.verifying
        : this.sending
          ? t.sending
          : this.isEdit
            ? t.save
            : t.submit,
    );
    place(this.foot, [
      showCheck && this.check,
      this.spacer,
      this.error && this.errorEl,
      this.notice && this.noticeEl,
      this.previewBtn,
      this.cancelBtn,
      this.submitBtn,
    ]);
    place(this.el, [
      this.fields,
      this.hp,
      // ラベルは本文の欄を指すので、プレビューの間は欄と一緒に外す
      !previewing && this.textLabel,
      previewing ? this.preview : this.textarea,
      this.siteKey && this.turnstileEl,
      this.foot,
    ]);
  }

  destroy(): void {
    this.destroyed = true;
    this.challenge?.then((c) => c.remove()).catch(() => {});
    this.challenge = null;
  }

  private focusLater(): void {
    queueMicrotask(() => {
      if (!this.destroyed) this.textarea.focus();
    });
  }

  private set(patch: Partial<EditorState>): void {
    Object.assign(this, patch);
    this.store.changed();
  }

  // Turnstile は直す以外の投稿欄に 1 つずつ置く。ページを開いただけでは読まず、
  // 投稿欄に触れたとき (focusin) か送るときに初めて Cloudflare のスクリプトを取りに行く
  private ensureChallenge(): Promise<Challenge> | null {
    const el = this.turnstileEl;
    const key = this.siteKey;
    if (!key || !el.isConnected) return null;
    this.challenge ??= loadTurnstile()
      .then((api) => {
        if (this.destroyed) throw new Error("editor closed");
        return new Challenge(api, el, key, this.store.o.lang);
      })
      .catch((e) => {
        // 次に触れたとき・送るときに取り直す
        this.challenge = null;
        throw e;
      });
    return this.challenge;
  }

  private warmUp(): void {
    this.ensureChallenge()?.catch((e) =>
      console.warn("[comments] turnstile", e),
    );
  }

  private async resetChallenge(): Promise<void> {
    try {
      (await this.challenge)?.reset();
    } catch {
      // 読めていなければ次の送信で読み直す
    }
  }

  private async togglePreview(): Promise<void> {
    if (this.previewing) {
      this.set({ previewing: false });
      if (this.parentId !== null || this.isEdit) this.focusLater();
      return;
    }
    try {
      const html = this.body.trim() ? await this.store.preview(this.body) : "";
      if (html) this.preview.innerHTML = html;
      else {
        const p = document.createElement("p");
        p.className = "ysg-muted";
        p.textContent = this.store.t.previewEmpty;
        this.preview.replaceChildren(p);
      }
      this.set({ previewing: true });
    } catch (e) {
      this.set({ error: this.store.message(e) });
    }
  }

  private async submit(ev: Event): Promise<void> {
    ev.preventDefault();
    if (this.sending) return;
    const { store } = this;
    const t = store.t;
    this.set({ error: "", notice: "" });
    if (this.hp.value) {
      // bot 用の罠が埋まっている。人間なら空
      this.set({ body: "" });
      return;
    }
    if (!this.body.trim()) return;
    const body = this.body;
    this.set({ sending: true });
    try {
      if (this.editId !== null) {
        await store.edit(this.editId, body);
        this.onclose?.();
      } else {
        let token: string | undefined;
        if (this.siteKey) {
          this.set({ verifying: true });
          try {
            const c = await this.ensureChallenge();
            if (!c) throw new Error("turnstile unavailable");
            token = await c.token();
          } catch {
            throw new Error(t.verifyFailed);
          } finally {
            this.set({ verifying: false });
          }
        }
        const c = await store.post(body, this.parentId, token);
        this.resetChallenge();
        this.set({ body: "", previewing: false });
        if (c.status === "pending") this.set({ notice: t.pendingNote });
        if (this.parentId !== null) this.onclose?.();
      }
    } catch (e) {
      // トークンは使い捨てなので、失敗したら次の送信のために捨てる
      this.resetChallenge();
      this.set({
        error:
          e instanceof Error && !("status" in e) ? e.message : store.message(e),
      });
    } finally {
      this.set({ sending: false });
    }
  }
}
