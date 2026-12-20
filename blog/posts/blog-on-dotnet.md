---
title: "ブログをASP.NET Core(Native AOT)に移してdoany.io/blog/にまとめた"
zennEmoji: "🧱"
published: 2026-12-20
description: "b.doany.ioでAstroの静的サイトとして動かしていたこのブログを、会社のサイトと同じASP.NET Core + RazorSlices + Native AOTのアプリに入れてdoany.io/blog/へ移しました。記事の描き方、旧URLの転送、先読みとページ遷移まわりでやったことを書いておきます。"
image: ""
tags: [".NET", "ASP.NET Core", "Native AOT", "RazorSlices", "View Transitions"]
category: "Web開発"
draft: false
---

このブログはこれまで`b.doany.io`で、Astro製のテーマFuwariを元にした静的サイトとして動かしていました。会社のサイト(`doany.io`)も別のリポジトリのAstro + Bunでした。  
今回、会社のサイトをASP.NET Core + RazorSlices + Native AOTに書き直し、その翌日にブログも同じアプリの中に作り直して`doany.io/blog/`へ移しました。

以前ここにあった「サイトをAstro + k3sで作り直した話」は構成がまるごと変わったので、この記事に置き換えています。旧記事のURLはこの記事へ転送しています。

::github{repo="danything/site"}

## 全体像

```
記事 (Markdown) ── blog/posts/*.md・blog/posts-en/*.md
  ↓ docker build (multi-stage)
Bun の段: 画面の CSS・TS を圧縮 / 記事ごとの OG 画像を描く
.NET の段: テスト → dotnet publish (Native AOT)
  ↓ runtime-deps の chiseled イメージに実行ファイル 1 つを載せる
  ↓ GitHub Actions → ghcr.io → マニフェストのタグを書き換えてコミット
Argo CD が同期 → Cilium の Gateway → Cloudflare → 読者
```

前の構成との一番の違いは、静的ファイルを配るのをやめてサーバーのアプリにしたことです。とはいえ記事は起動時に全部描いてメモリに持つので、リクエストのたびにMarkdownを読むわけではありません。

## 会社のサイトを先に書き直した

順番としては先に会社のサイトをやりました([#95](https://github.com/danything/site/pull/95))。BunのサーバーとAstroのページを、ASP.NET Core Minimal API + RazorSlicesの1つの実行ファイルに置き換えています。

書き直しの前後で、全ページ・転送・404などの道46本の状態とヘッダ、お問い合わせのAPIの11通りの応答を、旧イメージと新イメージを並べて突き合わせました。見た目はPlaywrightで9ページ × デスクトップ/モバイル × 明/暗の36枚を撮って比べ、31枚が0 pxの違い、残り5枚は読み込みの間合いで回ごとに出る枚が変わる差でした。

イメージの大きさはこう変わりました(ブログを入れる前、会社のサイトだけの数字です)。

|                          | 旧 (bun --compile) | 新 (AOT + chiseled) |
| ------------------------ | ------------------ | -------------------- |
| イメージ (gz)            | 51.1 MB            | 14.5 MB              |
| イメージ (展開)          | 107 MB             | 31.5 MB              |
| 起動 (run → healthz 200) | 326 ms             | 314 ms               |

一方でメモリは5.3 MiBから19.2 MiBに増えています。

## ブログを同じアプリに入れた

ブログはその翌日、[#100](https://github.com/danything/site/pull/100)で入れました。設計は[docs/blog.md](https://github.com/danything/site/blob/main/docs/blog.md)にまとめてあります。

記事は今までと同じMarkdownで、日本語11本と英訳11本です。フロントマターもそのまま使っています。起動時にこれを全部MarkdigでHTMLにして、ページを描いてメモリに持ちます。ETagとbrotliで圧縮したものも会社のページと同じ仕組みで返します。  
リクエストのたびに描くのは検索と下書きのプレビューだけです。

見た目は会社のサイトとひとつにしました。ヘッダー・フッター・明暗の切り替え・字はどれも共通で、Fuwariにあった色相の選択はやめています。

### 足した依存

足したのはMarkdig(Markdown)とTextMateSharp(コードの色付け)の2つです。会社のサイトのときに入れたRazorSlicesと合わせて、アプリが使っているパッケージは3つになりました。  
どちらも候補を並べて比べています。比べた表は#100の本文に置いてあります。

フロントマターは平らな`key: value`と配列しか使っていないので、YAMLのライブラリは入れずに自分で読んでいます。

### コードの色付け

AstroのころはビルドのときにshikiでHTMLを作っていました。今回はサーバー側で描くので、.NETで動いてNative AOTが通るものが要ります。

TextMateSharpは3.xでネイティブのonigurumaをやめていて、試作でAOTの警告0で動くのを確かめてから使いました。文法とテーマはshikiと同じtm-grammars・tm-themesから、使う言語の分だけ埋め込んでいます。

テーマは途中で替えています。最初は`github-dark`を使っていたのですが、注釈の色が暗い背景でaxeの`color-contrast`に引っかかったので`github-*-default`にしました。  
ところが`*-default`のテーマはTextMateSharpでそのままでは読めませんでした。原因はテーマの`colors`の値が配列になっていることで、読む前に`colors`を外す回避を入れています。上流ではすでに直っていて([danipen/TextMateSharp#158](https://github.com/danipen/TextMateSharp/pull/158))、3.0.2の次の版で回避は要らなくなります。

### 検索とOG画像

全文検索はPagefindをやめ、サーバーで探すようにしました。空白で区切った語のAND検索で、題・タグ・本文の順に並べ、本文の抜粋に`<mark>`を付けます。JavaScriptは使っていません。記事が数十本なので毎回全部をなめても足ります。

記事ごとのOG画像は、今までと同じtakumiでDockerのビルドのBunの段で描いてイメージに入れています。サーバーは画像を描きません。

## 旧URLの転送

ブログのURLはこれで3代目です。Next.jsのころの`doany.io/blog/<slug>`、Astroのころの`b.doany.io/posts/<slug>/`、今回の`doany.io/blog/<slug>/`です。  
どの旧URLも、チェーンにならずに1回の301で行き先に着くようにしました([#101](https://github.com/danything/site/pull/101)で`b.doany.io`もこのアプリが受けています)。

```console
$ curl -sI https://b.doany.io/posts/truck/ | grep -i location
location: https://doany.io/blog/truck/?from=b
```

`?from=b`が付いているのには理由があります。ブログを`b.doany.io`に出していた間、会社のサイトは知らないパスを`b.doany.io`の同じパスへ301で送っていました。301はブラウザに期限なしで残ることがあるので、そのまま`b.doany.io`から`doany.io`へ送り返すと、古い301を覚えているブラウザでは行ったり来たりになります。転送先にクエリを付けて別のURLにすることで、このループを避けています。ページのcanonicalは`?from=b`の付かないURLです。

ほかに気を付けたのは下記の通りです。

- 意図して消した記事15本は、旧URLでも新URLでも転送せずに410を返す
- 知らないパスは404にする(前は`b.doany.io`へ送っていた)
- RSSの`guid`は`b.doany.io`のころの文字列のままにする。変えると購読している人に全記事が新着で出直すため
- コメントのスレッドの鍵も変えない(コメントのデータは書き換えていません)
- `b.doany.io`の旧サイトマップは1年返し続け、Googleが転送を早く拾えるようにする

テストでは、旧サイトマップ・旧Caddyfile・会社のサイトの転送にあった旧URLの全部が、1回で200か410に着き、`b.doany.io`からの転送には必ず`from=b`が付くことを確かめています。イメージを動かして、旧サイトマップの30 URLを`b.doany.io`と`doany.io`の両方のホストで叩いても全部1回の301で200に着きました。

### 切り替えはHTTPRouteの順番で

`b.doany.io`の切り替えでは、Gateway APIの決まりを使いました。同じホスト名のHTTPRouteが2つあると、先に作られたほうが勝ちます。  
なので新しいアプリ側に`b.doany.io`のHTTPRouteを足してもすぐには切り替わらず、同期を確かめてから旧ブログ側のDeployment・Service・HTTPRouteを外したところで切り替わります。切り替えの瞬間が「古いほうを外すPRのマージ」の1つにまとまるので、手順が単純になりました。

## 先読みとページ遷移

ここはAstroのころからあったものを、会社のサイトとブログで1つに揃えました。

### Speculation Rules

ブラウザのSpeculation Rulesで、サイトの中のページを開かれる前に読んでおきます。

- prefetch(HTMLだけ取る)は画面のリンク全部に`eager`
- prerender(裏で描画まで済ませる)は、指やマウスを乗せたリンクだけ`moderate`

旧ブログはprerenderも全部`eager`にしていましたが、全部を裏で描くとCPUと通信を使いすぎるので、押しそうなものだけに絞りました。  
読まないものもあります。検索はprerenderの対象から外し、お問い合わせはprefetchだけにしています。お問い合わせを裏で描くとボット対策(Turnstile)の枠が開く前に作られて、確かめの期限が開いたときに切れていることがあるためです。コメント欄の埋め込みも、裏で描いている間は読まず、ページが開かれてから読みます。

### View Transitions

ページの移り変わりはcross-documentのView Transitionsで、CSSだけで書いています。

```css
@media (prefers-reduced-motion: no-preference) {
  @view-transition {
    navigation: auto;
  }
}
```

ヘッダーはそのまま、中身は前のページが短く消えて次のページがふわっと入り、ナビの下線は前の場所から滑ります。動きを減らす設定にしているときと、対応していないブラウザではふつうに切り替わります。

cross-documentのView Transitionsは同じオリジンの中でしか効きません。ブログが`b.doany.io`にあった間は、会社のページとブログの間を移るときにはこれが効きませんでしたが、`doany.io`にまとまったことで、会社のページからブログへ移るときもヘッダーが残ってナビの下線が「ブログ」へ滑るようになりました。Speculation Rulesのほうも、会社のページからブログの記事を先読みできるようになっています。

## 確かめたこと

- MSTestのテスト105本(旧URL・canonicalとhreflang・RSS・サイトマップ・ETagなど)
- axe-core(WCAG 2.1 AA + best-practice)を一覧・記事(日英)・アーカイブ・検索・プロフィール・404・トップに、ライトとダークで流して0件
- 記事ごとの見出しの数・コードブロック・表・注意書きの数を旧ブログと比べて同じ

## まとめ

ブログは静的サイトからサーバーのアプリになりましたが、記事を書いてpushすると公開されるのは変わっていません。会社のサイトとひとつになったので、直す場所も1つになりました。  
翻訳・ニュースレター・Zennとの連携などのCIは、これから旧ブログのリポジトリから移します。

ソースコードは全部[GitHub](https://github.com/danything/site)で公開しています。気になる点などあればコメント頂けると助かります。
