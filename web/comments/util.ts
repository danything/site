// 端末に覚えるもの (localStorage) と時刻・抜粋。鍵は yosegaki の頃と同じ (yosegaki:*) なので、
// 前に doany.io で書いた人の名前・「自分の」・既読はそのまま続く

const PREFIX = "yosegaki:";

export function load<T>(key: string, fallback: T): T {
  try {
    const raw = localStorage.getItem(PREFIX + key);
    return raw === null ? fallback : (JSON.parse(raw) as T);
  } catch {
    return fallback;
  }
}

export function save(key: string, value: unknown): void {
  try {
    localStorage.setItem(PREFIX + key, JSON.stringify(value));
  } catch {
    // ストレージが使えない環境 (プライベートモードなど) では覚えない
  }
}

/** 端末ごとの識別子。サーバーには SHA-256 したものしか残らない */
export function visitorId(): string {
  let id = load<string>("visitor", "");
  if (!id) {
    // randomUUID は https (と localhost) でしか使えないので、どこでも使える getRandomValues で作る
    id = Array.from(crypto.getRandomValues(new Uint8Array(16)), (b) =>
      b.toString(16).padStart(2, "0"),
    ).join("");
    save("visitor", id);
  }
  return id;
}

export function relativeTime(
  iso: string,
  lang: string,
  now = Date.now(),
): string {
  const diff = (new Date(iso).getTime() - now) / 1000;
  const abs = Math.abs(diff);
  const rtf = new Intl.RelativeTimeFormat(lang, { numeric: "auto" });
  if (abs < 60) return rtf.format(Math.round(diff), "second");
  if (abs < 3600) return rtf.format(Math.round(diff / 60), "minute");
  if (abs < 86400) return rtf.format(Math.round(diff / 3600), "hour");
  if (abs < 86400 * 30) return rtf.format(Math.round(diff / 86400), "day");
  return new Date(iso).toLocaleDateString(lang, {
    year: "numeric",
    month: "short",
    day: "numeric",
  });
}

export function absoluteTime(iso: string, lang: string): string {
  return new Date(iso).toLocaleString(lang);
}

/** HTML を素の文字列にして先頭だけ切る (通知の欄の抜粋)。<template> の中で読むので画像などは取りに行かない */
export function excerpt(html: string, max = 120): string {
  const t = document.createElement("template");
  t.innerHTML = html;
  const s = (t.content.textContent ?? "").replace(/\s+/g, " ").trim();
  return s.length > max ? `${s.slice(0, max)}…` : s;
}
