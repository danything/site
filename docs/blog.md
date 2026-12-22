# ブログ (doany.io/blog/)

danything/blog (b.doany.io、Astro) を、このアプリ (Minimal API + RazorSlices + Native AOT) の `Blog` に作り直し、`https://doany.io/blog/<slug>/` へ移す。
見た目は corp と同じ 1 つのサイトにする (ヘッダー・フッター・明暗・字。denpa の design.md)。
決まりの例外は 1 つで、本文の表の行の線と引用の左の線は読み物の慣わしとして残す (ほかの区切りは線にせず、余白・淡い面・件の面で分ける)。

## URL

| ページ | 日本語 | 英語 |
| --- | --- | --- |
| 一覧 (全記事。ページ送りなし) | `/blog/` | `/en/blog/` |
| 記事 | `/blog/<slug>/` | `/en/blog/<slug>/` |
| アーカイブ (`?tag=`・`?category=`) | `/blog/archive/` | `/en/blog/archive/` |
| 検索 (`?q=`、noindex) | `/blog/search/` | `/en/blog/search/` |
| プロフィール (`/profile/` へ 301) | `/blog/about/` | `/en/blog/about/` |
| RSS | `/blog/rss.xml` | `/en/blog/rss.xml` |
| OG 画像 | `/blog/og/<slug>.png` | `/blog/og/en/<slug>.png` |

- `/static/` (記事の画像・アバター・既定の OG) は今のパスのまま持つ。アイコンは corp のもの
- サイトマップ・robots.txt は corp のものに足す。サイトマップには今と同じ lastmod を付ける
- 英訳の無い記事は、サイトマップ・`<head>` の hreflang に日本語だけ出し、言語の切り替えは英語のトップへ
- slug は上の表・転送の表・410 の 15 本にある名前と数字だけの名前を禁止 (起動時に確かめて落とす)

## 作り

- リポジトリ直下の `blog/posts/<slug>.md` (日本語)・`blog/posts-en/<slug>.md` (英訳)。フロントマターは今のまま
- 起動時に全部を Markdig で HTML にし、ページを描いてメモリに持つ (corp と同じ `Served`: ETag・br)
- GitHub カードの数字 (1 時間ごと) とコメント (書き込みのたび) が変わったら描き直す
- 検索と下書きのプレビューはリクエストごとに描く (キャッシュしない)

## 機能

### 足す

| | |
| --- | --- |
| 検索 | `/blog/search/?q=`。JS なし。題・説明・タグ・本文を空白区切りの AND で探し、題 > タグ > 本文の順に並べ、本文の抜粋に `<mark>` |
| 関連記事 | 記事の下に 3 本。タグの重なりの数 → 同じカテゴリ → 新しい順 (同じ言語)。すぐ下に出る前後の記事は除く |
| コメント数 | 一覧とアーカイブに出す。コメント (docs/comments.md) と同じ DB から、書き込みのたびに描き直す |
| 原文更新のお知らせ | 英訳の `sourceHash` が原文と合わないとき、英語版の頭に「原文が更新されています」と日本語版へのリンク |
| 下書きのプレビュー | `draft: true` は一覧・サイトマップ・RSS・検索に出さず、`/blog/<slug>/?preview=<BLOG_PREVIEW_TOKEN>` でだけ見える (noindex・no-store) |
| 脚注 | Markdig の footnotes |

### 残すか

| 項目 | 決定 | 理由 |
| --- | --- | --- |
| 色相の選択 | やめる | 1 つのサイトになり、主の色は corp と同じ 1 色に固定 (design.md) |
| 先頭へ戻る | やめる | ヘッダーがいつも見えていて、広い画面では目次も付いてくる (2026-12-22) |
| ページ送り | やめる | 11 本は 1 ページに収まる。30 本を超えたら戻す |
| srcset | 残す | 携帯の通信量が減る。縮めた版は `web/images.ts` で作ってコミットし、ビルドでは作らない (corp の画像と同じ) |
| 記事の画像 (`image`) | hero と一覧のサムネイルにする | 記事では画像の下端に題を重ね、裏に denpa の映像の操作バーと同じ黒い影を敷く。一覧は画像のある記事だけ右に小さく出す。画像の無い記事に題入りの OG 画像は出さない (題が二重になる) (2026-12-20) |
| pagefind | やめる | サーバーの検索に置き換える |
| コードの題・差分 | 作らない | 使っている記事が無い |
| コードの行番号・言語名・コピー・折り返し・折りたたみ | 残す | 折りたたみは `<details>`、コピーは小さなスクリプト |
| カテゴリとタグ | 両方残す | 今の記事のデータにあり、アーカイブの絞り込みに使う |
| 書いた人のカード | 残す | 広い画面では目次の下、狭い画面では共有の後。SNS は印だけ。Ko-fi は書いた人へ直接届くようここに置く (書き手が増えたら人ごとに分ける) (2026-12-22)。題・URL・作者・公開日を並べたライセンスのカードは頭やシェア・プロフィールと被るのでやめ、ライセンスはシェアの下の 1 行にした (2026-12-20) |
| 共有 | 残す | リンクで JS が要らない。印は Simple Icons と Lucide を 1 つの SVG にまとめて置く。ニュースレター (Buttondown) は 2026-12-20 にやめた (自前で持つかは後で決める) |
| GitHub カード | 残す | 数字 (スター等) は起動の後に GitHub API から権限なしのトークン (`BLOG_GITHUB_TOKEN`) 付きで取る。取れるまで (取れなければ) 名前だけ。取り直しは 1 時間ごと |
| 拡大表示 (lightbox) | 残す | `<dialog>` と小さなスクリプト。開閉は透明度だけ |
| 読む時間・字数 | 残す | 起動時に数えるだけ |
| Zenn への同期 | 残す | 書き込む URL を `/blog/` に直し、Zenn の連携リポジトリを danything/site に替える (今と同じく `zenn` ブランチ) |
| OG 画像 | 残す (作り方は「依存」) | 記事ごとの題入りの画像 |
| about と corp の /company/ | /profile/ にまとめた | 書き手の紹介と /company/ の経歴が重なっていたので、doany.io の /profile/ の 1 ページにした (2026-12-20)。ブログのナビ・書き手のカード・JSON-LD の author はそこを指す |

そのほか今あるもの (記事の目次・見出しのリンク・節の囲み・表の行見出し・GitHub の注記 `> [!NOTE]`・抜粋・更新日・前後の記事・ライセンス・コメント欄・明暗・View Transitions・Speculation Rules・JSON-LD・記事の `og:type=article`・RSS の全文と `<head>` の自動検出・英訳の注記・404/410) はそのまま作る。

## 転送

旧 URL はどれも **1 回の 301 で行き先に着く** (チェーンにしない)。b.doany.io は同じアプリが受け、転送と下の 410・robots・旧サイトマップだけを返す。どの行も末尾の / の有無を問わず、クエリは残す。
doany.io では、新 URL のページそのものになるパスは転送しない (ページは / 付きへ)。

| 旧 (`/`・`/en/` は b.doany.io だけ) | 新 (doany.io) |
| --- | --- |
| `/`・`/<数字>/`・`/blog`・`/blog/page/<n>` | `/blog/` |
| `/posts/<s>`・`/blog/<s>` (今ある slug) | `/blog/<s>/` |
| `/posts/hello`・`/blog/hello`・`/posts/renewal`・`/blog/renewal` | `/blog/blog-on-dotnet/` (書き直した記事。`Legacy.Moved`) |
| `/posts/svelte-bun-sqlite`・`/blog/svelte-bun-sqlite` (doany.io の旧 URL も) | `/blog/dotnet-aot-sqlite/` (置き換えた記事。`Legacy.Moved`) |
| `/archive/`・`/tags` | `/blog/archive/` |
| `/about/`・`/projects`・`/blog/about` | `/profile/` |
| `/rss.xml`・`/feed.xml` | `/blog/rss.xml` |
| `/tags/<t>` | `/blog/archive/?tag=<t>` |
| `/og/<s>.png`・`/og/en/<s>.png` | `/blog/og/<s>.png`・`/blog/og/en/<s>.png` |
| 上の英語版 (`/en/…`) | `/en/blog/…` |
| b.doany.io の `/static/…`・`/blog/…`・`/en/blog/…` (上の行に当たらないもの) | doany.io の同じパス |

- b.doany.io からの転送には全部 `?from=b` を付ける (今の corp の期限なしの 301 がブラウザに残っていてもループしないように。ページの canonical は付けない URL)
- 消した記事 (Caddyfile の `@gone` の 15 本。`Blog/Legacy.cs` に写す) は、旧 URL でも新 URL でも転送せずにその場で 410
- b.doany.io の `robots.txt` は全部許す。`sitemap-index.xml`・`sitemap-0.xml` は旧 URL の一覧のまま 1 年返す (Google が転送を早く拾うため)
- 知らないパスはどちらのホストでも 404 (今の「b.doany.io へ送る」はやめる)
- コメントのスレッドの鍵は変えない: `https://doany.io/posts/<slug>/` (英語は `/en/posts/<slug>/`)。通知のリンク (`url`) だけ新 URL
- RSS の guid は `https://b.doany.io/posts/<slug>/` (英語は `/en/posts/<slug>/`) のまま (`isPermaLink="false"`)。変えると購読者に全記事が新着で出直す
- 転送は 1 年以上残す。旧 Next.js の分は今までどおり 2027 年の夏に外すか聞く
- テスト: 旧 URL の一覧 (b.doany.io のサイトマップ・Caddyfile・corp の転送) の全部が、1 回で 200 か 410 に着き、b.doany.io からの転送先に必ず `from=b` が付くこと

## 移す順

1. site に Blog を入れる PR (site は squash だけなので記事の履歴は持たない。履歴は blog リポジトリに残る)。CI のワークフローは別の PR で後から足す (ニュースレターが全記事を新着と見ないように)。`b.doany.io`・`/posts/` の直書きは新 URL に直し、英訳の `sourceHash` も同じコミットで計算し直す (`translate-status` が 0 件のときに)
2. b.doany.io の HTTPRoute を site の `deploy/` に足す PR をマージし、同期を確かめてから blog リポジトリの Deployment・Service・HTTPRoute を外す PR をマージ (yosegaki のものは残す。1 と同じ日に続けて)
3. 本番で確かめる (全ページ・転送・RSS・サイトマップ)
4. Search Console: `sc-domain:doany.io` にサイトマップを出し直す。`sc-domain:b.doany.io` で「アドレス変更」を `doany.io` に (通らなければ転送と旧サイトマップだけで進める)。b.doany.io のプロパティは残す
5. 外のリンクを付け替える: hookshot の RSS 購読、5ym/5ym の metrics (`feed` ブランチ)、GitHub のプロフィール・リポジトリの説明
6. danything/blog のアーカイブは持ち主に聞いてから。yosegaki はこのアプリに入れた (docs/comments.md)

## CI

blog から移した: 翻訳 (`translate.yml`、決まりは `.github/translate.md`)・Zenn 同期 (`zenn-sync.yml`、`zenn` ブランチ)・リンク切れ (`links.yml`・`lychee.toml`)・a11y (`a11y.yml`、axe)・RSS の `feed` ブランチ (`feed.yml`)・Claude Code Review。スクリプトは TS のまま `web/ci/`・`web/a11y/` に置き、Bun で動かす (画面の TS と同じ検査を通す)。`feed` と a11y は CI でイメージを起動してそこから取る (本番は Cloudflare が Actions を止めるので取らない。GitHub カードの数字とコメント数は取りに行かせず、中身を毎回同じにする)。

- Zenn の連携先は danything/site の `zenn` ブランチ (Zenn のダッシュボードで設定する)。消した記事は `web/ci/zenn-sync.ts` の `RETIRED` に入れて非公開にする (ファイルを消しても Zenn では消えない)
- `feed` ブランチは force push せず、RSS が変わったときだけコミットを足す

## 依存

足すもの (比較の表は PR 本文):

- Markdig (Markdown)
- TextMateSharp 本体 (コードの色付け。AOT・警告 0 で動くのを試作で確認)。文法とテーマは shiki と同じ tm-grammars・tm-themes から使う言語の分だけ埋め込む。`console` は `$ ` の行だけ shell で色を付ける
- OG 画像は今の takumi (`web/og.ts`) を Docker のビルドの段 (Bun) で公開する記事ごとに描き、`wwwroot/blog/og/` に入れる。サーバーは描かない。記事の画像の幅違い (srcset) は `web/images.ts` で作ってコミットする
- フロントマターは自前 (平らな `key: value` と配列だけ)
