// Cloudflare Turnstile。お問い合わせ (site.ts) と、#yosegaki の data-turnstile に site key があるときのコメント欄で使う。
// コメント欄は投稿欄に触れたら読み、execute モードで、送信のたびにトークンを取り、見た目は必要なときだけ出す。

export interface TurnstileApi {
  render(el: Element, opts: Record<string, unknown>): string;
  execute(id: string): void;
  reset(id: string): void;
  remove(id: string): void;
  getResponse(id: string): string | undefined;
}

// 読むのは 1 回だけ。site.js と comments.js は別のファイルなので、読んでいる途中のものも window に置いて分け合う
const w = window as unknown as {
  turnstile?: TurnstileApi;
  __turnstile?: Promise<TurnstileApi>;
  __turnstileReady?: () => void;
};

export function loadTurnstile(): Promise<TurnstileApi> {
  if (w.turnstile) return Promise.resolve(w.turnstile);
  w.__turnstile ??= new Promise((resolve, reject) => {
    w.__turnstileReady = () => {
      if (w.turnstile) resolve(w.turnstile);
      else reject(new Error("turnstile missing"));
    };
    const s = document.createElement("script");
    s.src =
      "https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit&onload=__turnstileReady";
    s.async = true;
    s.onerror = () => {
      // 次に要るときに読み直す
      w.__turnstile = undefined;
      s.remove();
      reject(new Error("turnstile load failed"));
    };
    document.head.appendChild(s);
  });
  return w.__turnstile;
}

export class Challenge {
  private id: string;
  private waiting: {
    resolve: (t: string) => void;
    reject: (e: Error) => void;
  }[] = [];

  constructor(
    private api: TurnstileApi,
    el: Element,
    siteKey: string,
    lang: string,
  ) {
    this.id = api.render(el, {
      sitekey: siteKey,
      language: lang,
      execution: "execute",
      appearance: "interaction-only",
      callback: (token: string) => this.settle((w) => w.resolve(token)),
      "error-callback": () => {
        this.settle((w) => w.reject(new Error("turnstile error")));
        return true;
      },
      "expired-callback": () => this.api.reset(this.id),
      "timeout-callback": () =>
        this.settle((w) => w.reject(new Error("turnstile timeout"))),
    });
  }

  /** 送信 1 回分のトークン。既に取れていればそれを返し、無ければ取りに行く */
  token(): Promise<string> {
    const existing = this.api.getResponse(this.id);
    if (existing) return Promise.resolve(existing);
    return new Promise((resolve, reject) => {
      this.waiting.push({ resolve, reject });
      if (this.waiting.length === 1) this.api.execute(this.id);
    });
  }

  /** トークンは一度しか使えないので、送ったら捨てる */
  reset(): void {
    this.api.reset(this.id);
  }

  remove(): void {
    this.api.remove(this.id);
  }

  private settle(
    fn: (w: {
      resolve: (t: string) => void;
      reject: (e: Error) => void;
    }) => void,
  ) {
    const list = this.waiting;
    this.waiting = [];
    for (const w of list) fn(w);
  }
}
