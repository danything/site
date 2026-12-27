# ブログのコメント

前は別のサーバー (danything/yosegaki、yk.doany.io) を記事に埋め込んでいた。今はこのアプリの `Comments/` が持つ。

- 一覧はサーバーが記事のページに描く (JavaScript が無くても読める)。書く・返信・いいね・直す・消す・通知の欄・管理者は `web/comments.ts`
- 部品の形は `Pages/Blog/BlogComment.cshtml` と `BlogComments.cshtml` の `<template data-ysg>` に 1 つだけ書き、TS はそれを写す
- 同じオリジンの `/api/comments` に fetch するだけ (CORS・外のスクリプトの CSP は無い)。GET・HEAD 以外は `Origin` がこのサイトのものだけ受ける
- 管理者は Entra ID (OIDC。`/blog/comments/login` → `/blog/comments/callback`) でログインし、HttpOnly・SameSite=Strict の Cookie (`ysg_admin`) を持つ。入口は記事の URL に `#yosegaki-admin` を付けて開いたときだけ出る。Cookie は署名と期限 (7 日) だけで、サーバーに状態は無い (ログアウトは Cookie を消すだけ。全部を無効にするなら `COMMENTS_SECRET` を替える)
- DB は yosegaki と同じスキーマの SQLite。スレッドの鍵 (`https://doany.io/posts/<slug>/`)・訪問者のハッシュ・`localStorage` の鍵 (`yosegaki:*`) も同じなので、移した DB の「自分の」・既読がそのまま続く
- yk.doany.io はどのパスも `https://doany.io/blog/` へ 301

## 環境変数

| 名前 | |
| --- | --- |
| `COMMENTS_DB` | SQLite のパス。無ければコメント欄を出さない |
| `COMMENTS_SECRET` | 管理者の Cookie の署名と IP のハッシュの鍵 (yosegaki の `secret` と同じ値にする) |
| `COMMENTS_ADMIN_EMAIL` | 新着を受け取るメール |
| `COMMENTS_MODERATION` | `none` (既定)・`links` (リンクが `COMMENTS_MAX_LINKS` (既定 2) より多いと承認待ち)・`all` |
| `COMMENTS_RATE_LIMIT` | 同じ IP から 10 分に書ける数 (既定 5) |
| `OIDC_ISSUER`・`OIDC_CLIENT_ID`・`OIDC_CLIENT_SECRET`・`OIDC_ADMIN_GROUPS` | 管理者のログイン。揃わなければログインを出さない。`OIDC_ADMIN_GROUPS` は `groups`・`roles` クレームの値 (カンマ区切り) |
| `SMTP_HOST`・`SMTP_PORT`・`SMTP_USER`・`SMTP_PASS`・`SMTP_FROM` | 新着と返信の知らせのメール。`SMTP_HOST` が無ければ送らない |

Turnstile は問い合わせと同じ `TURNSTILE_SECRET`・`TURNSTILE_SITE_KEY`。秘密が無ければ確かめない。

## e2e

`e2e/contact.spec.ts` はお問い合わせの Turnstile (今の版だけ)。`e2e/comments.spec.ts` を前の yosegaki と今のこのアプリの両方に当てる (違いは開き方・ログイン・1 ページの件数だけ)。

```sh
docker build -t site .
OLD_IMAGE=<yosegaki のイメージ> NEW_IMAGE=site TURNSTILE=1 sh e2e/run.sh   # 前の版を省けば今の版だけ (CI の check.yml)
```
