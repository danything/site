// 描画の小さな道具。部品の形はサーバーが <template data-ysg="..."> に描いたものを写し、
// 部品は自分の DOM を持ち続けて変わったところだけ書き換える (フォーカスや入力中の文字を失わないため)。

type Value = string | number | boolean | null | undefined;

/** コメント欄の外枠 (#yosegaki)。<template> と文言はここにある */
let host: HTMLElement;

export function setHost(el: HTMLElement): void {
  host = el;
}

/** <template data-ysg="name"> の中身の最初の要素を写す */
export function clone<T extends HTMLElement = HTMLElement>(name: string): T {
  const t = host.querySelector<HTMLTemplateElement>(
    `template[data-ysg="${name}"]`,
  );
  if (!t) throw new Error(`template ${name} が無い`);
  return t.content.firstElementChild!.cloneNode(true) as T;
}

/** 要素の中の部品。無ければ投げる (サーバーの <template> と形が合っていない) */
export function part<T extends Element = HTMLElement>(
  root: ParentNode,
  selector: string,
): T {
  const el = root.querySelector<T>(selector);
  if (!el) throw new Error(`${selector} が無い`);
  return el;
}

/** 属性を変わったときだけ書く。null・undefined・false で外し、true は空文字 */
export function attr(el: Element, name: string, v: Value): void {
  if (v == null || v === false) {
    if (el.hasAttribute(name)) el.removeAttribute(name);
    return;
  }
  const s = v === true ? "" : String(v);
  if (el.getAttribute(name) !== s) el.setAttribute(name, s);
}

/** class を base と、真になっているフラグの並びにする */
export function cls(
  el: Element,
  base: string,
  flags: Record<string, unknown>,
): void {
  let s = base;
  for (const k in flags) if (flags[k]) s += ` ${k}`;
  if (el.className !== s) el.className = s;
}

/** テキストノードか要素の文字を変わったときだけ書く */
export function text(node: Node, s: string): void {
  if (node.textContent !== s) node.textContent = s;
}

/**
 * parent の子を list の並びにそろえる (偽の値は飛ばす)。要らないものを先に外し、
 * 並びが違うところだけ動かすので、そのまま残る要素はフォーカスを失わない
 */
export function place(
  parent: Node,
  list: (Node | null | undefined | false | "")[],
): void {
  const want = list.filter((n): n is Node => !!n);
  const keep = new Set(want);
  // childNodes は外すと縮むので写してから回す
  for (const n of Array.from(parent.childNodes)) if (!keep.has(n)) n.remove();
  want.forEach((n, i) => {
    const cur = parent.childNodes[i] ?? null;
    if (cur !== n) parent.insertBefore(n, cur);
  });
}

export interface Part<T> {
  el: Node;
  update(x: T): void;
  destroy(): void;
}

/** id で引き当てて部品を使い回す。消えたものは destroy する。戻り値は並べる要素 */
export function keyed<T extends { id: number }, P extends Part<T>>(
  parts: Map<number, P>,
  items: T[],
  make: (x: T) => P,
): Node[] {
  const next = new Map<number, P>();
  for (const x of items) {
    if (next.has(x.id)) continue;
    let p = parts.get(x.id);
    if (p) p.update(x);
    else {
      p = make(x);
      p.update(x);
    }
    parts.delete(x.id);
    next.set(x.id, p);
  }
  for (const p of parts.values()) p.destroy();
  parts.clear();
  for (const [k, p] of next) parts.set(k, p);
  return [...next.values()].map((p) => p.el);
}
