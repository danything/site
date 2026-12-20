#!/bin/sh
# ブログのコメント欄の e2e (comments.spec.ts)。サーバーのイメージを立て、Playwright のコンテナで回す。
#
#   NEW_IMAGE=site e2e/run.sh                          # 今の版 (このリポジトリのイメージ)
#   OLD_IMAGE=<yosegaki のイメージ> NEW_IMAGE=site e2e/run.sh   # 前の yosegaki にも同じテストを当てる
#
# DOCKER で docker 互換の CLI を変えられる (手元は DOCKER=wslc)。E2E_DIR はこのディレクトリを
# コンテナに見せるときのパス (Windows の wslc では D:/... の形)。NET に今ある網の名前を渡すとそれを使う。
# TURNSTILE=1 なら Cloudflare のテスト用の鍵を入れたサーバーも立てる (外へ出られる網が要る)。
set -eu
D=${DOCKER:-docker}
: "${NEW_IMAGE:?NEW_IMAGE を指定する}"
dir=${E2E_DIR:-$(cd "$(dirname "$0")" && pwd)}
id=$$
net=${NET:-comments-e2e-$id}
names=""
cleanup() {
  for n in $names; do $D rm -f "$n" >/dev/null 2>&1 || true; done
  [ -n "${NET:-}" ] || $D network rm "$net" >/dev/null 2>&1 || true
}
trap cleanup EXIT
[ -n "${NET:-}" ] || $D network create --subnet 10.231.88.0/24 "$net" >/dev/null
ts_keys="-e TURNSTILE_SITE_KEY=1x00000000000000000000AA -e TURNSTILE_SECRET=1x0000000000000000000000000000000AA"

# start <名前> <イメージ> <old|new> [docker run の引数...]: 空の DB のサーバーを立てる
start() {
  # sh の関数に local は無いので、呼ぶ側 (run) と名前を分ける
  s_name=$1 s_image=$2 s_kind=$3
  shift 3
  names="$names $s_name"
  if [ "$s_kind" = old ]; then
    # shellcheck disable=SC2086
    $D run -d --name "$s_name" --network "$net" -e ALLOWED_ORIGINS=http://blog.test -e SECRET=e2e-secret \
      -e MODERATION=links -e MAX_LINKS=0 -e RATE_LIMIT_MAX=1000 -e OIDC_ISSUER=http://oidc.invalid \
      -e OIDC_CLIENT_ID=e2e -e OIDC_CLIENT_SECRET=e2e -e SMTP_HOST=smtp.invalid "$@" "$s_image" >/dev/null
  else
    # 実行イメージは uid 65532。DB は書ける tmpfs に置く
    # shellcheck disable=SC2086
    $D run -d --name "$s_name" --network "$net" --tmpfs /data:uid=65532,gid=65532 -e COMMENTS_DB=/data/yosegaki.db \
      -e COMMENTS_SECRET=e2e-secret -e COMMENTS_MODERATION=links -e COMMENTS_MAX_LINKS=0 -e COMMENTS_RATE_LIMIT=1000 \
      -e OIDC_ISSUER=http://oidc.invalid -e OIDC_CLIENT_ID=e2e -e OIDC_CLIENT_SECRET=e2e -e SMTP_HOST=smtp.invalid "$@" "$s_image" >/dev/null
  fi
}

# run <old|new> <イメージ> <ポート> [playwright の引数...]
run() {
  kind=$1 image=$2 port=$3
  shift 3
  name="comments-e2e-$kind-$id"
  start "$name" "$image" "$kind"
  ts=""
  if [ "${TURNSTILE:-}" = 1 ]; then
    # shellcheck disable=SC2086
    start "$name-ts" "$image" "$kind" $ts_keys
    ts="http://$name-ts:$port"
  fi
  # e2e/package.json の @playwright/test と同じ版
  $D run --rm --memory 4g --network "$net" -v "$dir:/e2e" -w /e2e -e "TARGET=$kind" -e "BASE=http://$name:$port" -e "TS_BASE=$ts" \
    mcr.microsoft.com/playwright:v1.66.1-noble sh -c 'npm ci --no-audit --no-fund --loglevel=error && npx playwright test "$@"' sh "$@" ||
    { echo "--- $kind のサーバーのログ" && $D logs "$name" 2>&1 | tail -20 && exit 1; }
}

[ -n "${OLD_IMAGE:-}" ] && run old "$OLD_IMAGE" 3000 "$@"
run new "$NEW_IMAGE" 8080 "$@"
