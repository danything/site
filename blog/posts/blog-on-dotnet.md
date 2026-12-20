---
title: "ブログを.NET(Native AOT)に移してdoany.io/blog/にまとめた"
zennEmoji: "🧱"
published: 2026-12-20
description: "b.doany.ioでAstroの静的サイトとして動かしていたこのブログを、会社のサイトと同じASP.NET Core + RazorSlices + Native AOTのアプリに入れてdoany.io/blog/へ移しました。記事の生成や旧URLの転送、先読みとページ遷移まわりを書いておきます。"
image: ""
tags: [".NET", "ASP.NET Core", "Native AOT", "RazorSlices", "View Transitions"]
category: "Web開発"
draft: false
---

久しぶりにこのブログ自体の話です。  
このブログは`b.doany.io`でAstro製のテーマFuwariを元にした静的サイトとして動かしていたのですが、会社のサイト(`doany.io`)と同じ.NETのアプリの中に作り直して`doany.io/blog/`へ移しました。

以前ここにあった「サイトをAstro + k3sで作り直した話」は中身がほぼ全部古くなったので、この記事に置き換えています。旧記事のURLはこの記事に飛ぶようにしてあります。

::github{repo="danything/site"}

## 概要

流れは下記の通りです。

```
記事 (Markdown) ── blog/posts/*.md・blog/posts-en/*.md
  ↓ docker build (multi-stage)
Bun の段: CSS・TS を圧縮 / 記事ごとの OG 画像を描く
.NET の段: dotnet publish (Native AOT)
  ↓ runtime-deps の chiseled イメージに実行ファイル 1 つを載せる
  ↓ GitHub Actions → ghcr.io → マニフェストのタグを書き換えてコミット
Argo CD が同期 → Cilium の Gateway → Cloudflare → 読者
```

前と大きく違うのは、静的ファイルを配るのをやめてサーバーのアプリになったことです。

## 先に会社のサイトを書き直した

会社のサイトも元々はAstro + Bunだったので、先にこちらをASP.NET Core Minimal API + RazorSlicesに書き直しました([#95](https://github.com/danything/site/pull/95))。最近サーバーで動かすものは.NETのNative AOTに寄せていて、その流れです。

書き直す前と後のイメージを並べて、全ページや転送など46本のURLのステータスとヘッダー、お問い合わせのAPIの11通りの応答を突き合わせています。見た目もPlaywrightで9ページ × デスクトップ/モバイル × 明/暗の36枚を撮って比べました。31枚は0pxの違いで、残りの5枚は読み込みのタイミングによる差でした(差が出る枚は撮るたびに変わります)。

イメージの大きさと起動時間は下記の様な感じです(ブログを入れる前の、会社のサイトだけの数字です)。

|                          | 旧 (bun --compile) | 新 (AOT + chiseled) |
| ------------------------ | ------------------ | -------------------- |
| イメージ (gz)            | 51.1 MB            | 14.5 MB              |
| イメージ (展開)          | 107 MB             | 31.5 MB              |
| 起動 (run → healthz 200) | 326 ms             | 314 ms               |

逆にメモリは5.3MiBから19.2MiBに増えています。ここは素直に負けです。

## ブログを入れた

ブログはその翌日に入れました([#100](https://github.com/danything/site/pull/100))。設計は[docs/blog.md](https://github.com/danything/site/blob/main/docs/blog.md)に置いてあります。

記事は今までと同じMarkdownで、日本語11本と英訳11本です。フロントマターもそのまま使えるようにしました。起動時にこれを全部MarkdigでHTMLにしてページを生成し、メモリに持っておきます。ETagとbrotliも会社のページと同じ仕組みで返しています。  
リクエストのたびに生成するのは検索と下書きのプレビューだけです。

見た目は会社のサイトと1つにしました。ヘッダー・フッター・明暗の切り替え・字は全部共通で、Fuwariにあった色相の選択はやめています。

### 依存に関して

足したのはMarkdig(Markdown)とTextMateSharp(コードの色付け)の2つだけです。会社のサイトで入れたRazorSlicesと合わせて、アプリが直接使っているパッケージは3つになりました。  
どちらも候補を並べて比べてから決めていて、比べた表は#100に書いてあります。

フロントマターは平らな`key: value`と配列しか使っていないので、YAMLのライブラリは入れずに自分で読んでいます。

### コードの色付けに関して

Astroの頃はビルド時にshikiでHTMLを作っていたのですが、今回はサーバー側でHTMLにするので.NETで動いてNative AOTが通るものが要ります。

TextMateSharpは3.xでネイティブのonigurumaをやめていて、試しに組んでAOTの警告0で動くのを確かめてから使っています。文法とテーマはshikiと同じtm-grammars・tm-themesから、使う言語の分だけ埋め込んでいます。

テーマは途中で1回替えました。最初は`github-dark`にしていたのですが、コードのコメントの色が暗い背景でaxeの`color-contrast`に引っかかったので`github-*-default`にしています。  
ところがこの`*-default`のテーマがTextMateSharpでそのままでは読めませんでした。原因はテーマの`colors`の値が配列になっていることで、読む前に`colors`を外す回避を入れています。上流ではもう直っているので([danipen/TextMateSharp#158](https://github.com/danipen/TextMateSharp/pull/158))、3.0.2の次の版が出たら回避は消せます。

### 検索とOG画像に関して

全文検索はPagefindをやめてサーバーで探すようにしました。空白で区切った語のAND検索で、題に当たったものほど上に並べて本文の抜粋に`<mark>`を付けるだけです。JavaScriptは使っていません。記事が十数本なので毎回全部なめても十分間に合います。

記事ごとのOG画像は今までと同じtakumiで、DockerのビルドのBunの段で描いてイメージに入れています。サーバーでは画像を描きません。

## 旧URLの転送

旧URLはNext.jsの頃の`doany.io/blog/<slug>`、Astroの頃の`doany.io/posts/<slug>/`と`b.doany.io/posts/<slug>/`の3種類あります。  
どの旧URLからでもチェーンにならずに1回の301で着くようにしました([#101](https://github.com/danything/site/pull/101)で`b.doany.io`もこのアプリで受けています)。

```console
$ curl -sI https://b.doany.io/posts/truck/ | grep -i location
location: https://doany.io/blog/truck/?from=b
```

`?from=b`が付いているのには理由があります。ブログを`b.doany.io`に出していた間、会社のサイトは知らないパスを`b.doany.io`の同じパスへ301で送っていました。301はブラウザに期限なしで残ることがあるので、そのまま`b.doany.io`から`doany.io`へ送り返すと、古い301を覚えているブラウザでは行ったり来たりになってしまいます。そこで転送先にクエリを付けて別のURLにしてループを避けています。ページのcanonicalは`?from=b`の付かないURLです。

その他に気を付けたのは下記です。

- 意図して消した記事15本は旧URLでも新URLでも転送せずに410
- 知らないパスは404(前は`b.doany.io`へ送っていた)
- RSSの`guid`は`b.doany.io`の頃のまま。変えると購読している人に全記事が新着で出直してしまう
- コメントのスレッドの鍵も変えない
- `b.doany.io`の旧サイトマップは1年返し続けて、Googleに転送を早く拾ってもらう

旧サイトマップ・旧Caddyfile・会社のサイトの転送にあった旧URLが全部1回で200か410に着くことはテストで見ています。

### 切り替えに関して

`b.doany.io`の切り替えにはGateway APIの決まりを使いました。同じホスト名でパスの条件も同じ(どちらも`/`全体)HTTPRouteが2つあると、先に作られたほうが勝ちます。  
なので新しいアプリ側に`b.doany.io`のHTTPRouteを足してもすぐには切り替わりません。同期を確かめてから旧ブログ側のDeployment・Service・HTTPRouteを外したところで切り替わります。切り替わる瞬間が古いほうを外すPRのマージ1回にまとまるので、手順がだいぶ単純になりました。

## 先読みとページ遷移

ここはAstroの頃からあったものを、会社のサイトとブログで揃えた形です。

### Speculation Rulesに関して

ブラウザのSpeculation Rulesで、サイトの中のページを開かれる前に読んでおきます。

- prefetch(HTMLだけ取る)は`eager`(マウスを少し乗せたとき、スマホでは画面に見えているリンク)
- prerender(裏で描画まで済ませる)は`moderate`(PCではマウスを0.2秒ほど乗せたとき)

旧ブログはprerenderも`eager`にしていたのですが、裏で描く回数が多くCPUと通信を使うので、少し長く乗せたとき(`moderate`)に絞りました。  
読まないものもあります。検索は先読みしていなくて、お問い合わせはprefetchだけです。お問い合わせを裏で描くとボット対策(Turnstile)の枠が開く前に作られて、開いた頃にはトークンの有効期限が切れていることがあるためです。コメント欄の埋め込みも、裏で描いている間は読まずにページが開かれてから読みます。

### View Transitionsに関して

ページの移り変わりはcross-documentのView Transitionsで、CSSだけで書いています。

```css
@media (prefers-reduced-motion: no-preference) {
  @view-transition {
    navigation: auto;
  }
}
```

ヘッダーはそのままで、中身は前のページが短く消えて次のページがふわっと入り、ナビの下線は前の場所から滑ってきます。動きを減らす設定にしているときと、対応していないブラウザでは普通に切り替わります。

cross-documentのView Transitionsは同じオリジンの中でしか効きません。ブログが`b.doany.io`にあった頃は会社のページとブログの間ではこれが効かなかったのですが、`doany.io`にまとまったので、会社のページからブログに移るときもヘッダーが残ってナビの下線が「ブログ」へ滑るようになりました。  
今回まとめて一番分かりやすく変わったのはここだと思います。

## 確かめたこと

- 100本余りのテスト(旧URL・canonicalとhreflang・RSS・サイトマップ・ETagなど)
- axe-core(WCAG 2.1 AA + best-practice)を一覧・記事(日英)・アーカイブ・検索・プロフィール・404・トップに、ライトとダークで流して0件
- 記事ごとの見出し・コードブロック・表・注意書きの数を旧ブログと比べて同じ

## まとめ

- ブログは静的サイトから.NETのサーバーのアプリになった。記事は起動時に全部HTMLにして持つ
- 足した依存はMarkdigとTextMateSharpだけ
- 旧URLはどこからでも1回の301。`b.doany.io`から来たものには`?from=b`
- 同じオリジンになったので、会社のページとブログの間でも先読みとView Transitionsが効く

記事を書いてpushすれば公開されるのは前と変わらず、会社のサイトと1つになったので直す場所も1つになりました。翻訳・ニュースレター・Zennとの連携などのCIは、これから旧ブログのリポジトリから移していきます。  
ソースコードは全部[GitHub](https://github.com/danything/site)で公開しています。構成に関して気になる点などあればコメント頂けると助かります。
