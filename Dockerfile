# syntax=docker/dockerfile:1@sha256:572cebbc2b15e6f84c077742952674889cb63cd5e9b80abdffcbe587b6f19183
# doany.io のイメージ。ASP.NET Core (src/) を Native AOT で 1 つの実行ファイルにする。
#
#   docker build -t site .
#   docker build --target test .   # 単体テストだけ

ARG SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:11.0.101-resolute-aot@sha256:547160aa4fcc8db1102b1e06d5765411a8b17ebc889db25da513428ad74b3bb7
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/runtime-deps:11.0.1-resolute-chiseled@sha256:35afbb04b2c3bef1648e794eec329de7124c1bc492fcfd3e600dbd704e5e8f90

ARG BUN_IMAGE=oven/bun:1.5.0-slim@sha256:87bb0c95059d336a4f0eeb75385e4035a6027e7323ac0d91587c2fa83e44123d

# 画面の CSS と TS (web/) を bun build で圧縮して /out/assets に出す。検査 (lint・fmt・型) は CI (check.yml)。
# Blades (CSS) は npm の配布物から layered/* を取り、全ページで読むもの (blades.css) とフォームの部品 (blades-forms.css) にまとめて同じく圧縮する。
# 版は Renovate が上げる。ファイル名にハッシュは付けない (アプリが起動時に付ける。Shared/Assets.cs)
FROM ${BUN_IMAGE} AS web
WORKDIR /web
# renovate: datasource=npm depName=@sveti/blades
ARG BLADES_VERSION=3.1.6
ADD https://registry.npmjs.org/@sveti/blades/-/blades-${BLADES_VERSION}.tgz /tmp/blades.tgz
# ページの移動 (本体と、head を合わせる・先読みの拡張を 1 つにまとめる)
# renovate: datasource=npm depName=htmx.org
ARG HTMX_VERSION=4.0.2
ADD https://registry.npmjs.org/htmx.org/-/htmx.org-${HTMX_VERSION}.tgz /tmp/htmx.tgz
COPY web/ ./
RUN mkdir -p /tmp/htmx /out/assets /out/licenses/htmx && tar xzf /tmp/htmx.tgz -C /tmp/htmx && cd /tmp/htmx/package \
 && cp LICENSE /out/licenses/htmx/ && cd dist && awk 1 htmx.min.js ext/hx-head.min.js ext/hx-preload.min.js > /out/assets/htmx.js
RUN tar xzf /tmp/blades.tgz -C /tmp && cd /tmp/package/css/layered \
 && cat variables.css layout/document.css content/typography.css content/link.css content/button.css content/misc.css utilities.css > /web/blades.css \
 && cp forms/basics.css /web/blades-forms.css \
 && mkdir -p /out/licenses/blades && cp /tmp/package/LICENSE.md /out/licenses/blades/ \
 && cd /web && bun build --minify site.ts blog.ts comments.ts site.css home.css contact.css blog.css comments.css blades.css blades-forms.css --outdir /out/assets

# ブログの記事ごとの OG 画像 (web/og.ts)。字は Google Fonts から取る。取れなければこの段が失敗する (欠けた結果をキャッシュに残さない)
FROM ${BUN_IMAGE} AS og
WORKDIR /web
COPY web/package.json web/bun.lock ./
RUN bun install --frozen-lockfile --production
COPY web/og.ts ./
COPY blog/ /blog/
RUN bun og.ts /blog /out/og

# .NET のソース
FROM ${SDK_IMAGE} AS src
WORKDIR /src
# コードの色付け (Blog/Highlighter.cs) の文法とテーマ。shiki の tm-grammars・tm-themes (MIT) から使うものだけ取る
# renovate: datasource=npm depName=tm-grammars
ARG TM_GRAMMARS_VERSION=1.34.5
# renovate: datasource=npm depName=tm-themes
ARG TM_THEMES_VERSION=1.12.13
ADD https://registry.npmjs.org/tm-grammars/-/tm-grammars-${TM_GRAMMARS_VERSION}.tgz /tmp/tm-grammars.tgz
ADD https://registry.npmjs.org/tm-themes/-/tm-themes-${TM_THEMES_VERSION}.tgz /tmp/tm-themes.tgz
COPY Directory.Build.props Doany.slnx global.json ./
COPY src/ ./src/
COPY tests/ ./tests/
COPY blog/ ./blog/
RUN mkdir /tmp/g /tmp/t && tar xzf /tmp/tm-grammars.tgz -C /tmp/g && tar xzf /tmp/tm-themes.tgz -C /tmp/t \
 && d=/src/src/Doany/Blog/Grammars && mkdir -p "$d" \
 && for g in css docker html javascript json shellscript typescript yaml; do cp "/tmp/g/package/grammars/$g.json" "$d/"; done \
 && cp /tmp/t/package/themes/github-light-default.json /tmp/t/package/themes/github-dark-default.json "$d/" \
 && mkdir -p /out/licenses/tm-grammars /out/licenses/tm-themes \
 && cp /tmp/g/package/LICENSE /tmp/g/package/NOTICE /out/licenses/tm-grammars/ \
 && cp /tmp/t/package/LICENSE /tmp/t/package/NOTICE /out/licenses/tm-themes/
COPY --from=web /out/assets/ ./src/Doany/wwwroot/assets/
COPY --from=web /out/licenses/ /out/licenses/

FROM src AS test
RUN dotnet run --project tests/Doany.Tests

# AOT は動かす CPU と同じ CPU で組む (本番は amd64)
FROM src AS build
RUN dotnet publish src/Doany/Doany.csproj -c Release -r linux-x64 -p:CopyOutputSymbolsToPublishDirectory=false -o /out/app
# 実行ファイルに入る .NET の実行環境と NuGet のパッケージのライセンス (licenses/dotnet/<パッケージ>/)。
# nuspec と同梱のライセンスを写し、文を同梱しないものは上流から文を取る (Microsoft のものは .NET の LICENSE と同じ MIT)
RUN mkdir -p /out/licenses/dotnet/runtime && cp /usr/share/dotnet/LICENSE.txt /usr/share/dotnet/ThirdPartyNotices.txt /out/licenses/dotnet/runtime/ \
 && cd /root/.nuget/packages && for d in */*/; do \
      p="/out/licenses/dotnet/${d%%/*}" && mkdir -p "$p" && cp "$d"*.nuspec "$p/" \
      && find "$d" -maxdepth 1 -type f \( -iname 'license*' -o -iname '*notice*' \) -exec cp -t "$p/" {} + || exit 1; \
    done
ADD --chmod=644 --checksum=sha256:df1ead8112405db9f2abd4714c3cb90e4615246da5bb345431ed25c198647492 https://raw.githubusercontent.com/DamianEdwards/RazorSlices/v0.12.2/LICENSE /out/licenses/dotnet/razorslices/
ADD --chmod=644 --checksum=sha256:096ba61f14d930ab7728a53fe891150e4356d2614ad7c341eeedcfa36b99e3b4 https://raw.githubusercontent.com/danipen/TextMateSharp/ff31780aee5b9d6aa5597728c6aa2e157cc467bc/LICENSE.md /out/licenses/dotnet/textmatesharp/
ADD --chmod=644 --checksum=sha256:b65577f60d9a79a72eb1875c9fda56064c722d1a1555b6444ee54c6efb4cee12 https://raw.githubusercontent.com/sebastienros/gregsex/4b9e60d840c4b966b61d68f7660dcf3bc719a419/LICENSE /out/licenses/dotnet/gregsex/
ADD --chmod=644 --checksum=sha256:7423242b4ae72bccdf19a06cd3c20790df8519a164a08f37b31cb4a40034d827 https://raw.githubusercontent.com/xoofx/markdig/8b4ffd59be3c5d7e80b5c097ec384e7c583ceb0f/license.txt /out/licenses/dotnet/markdig/
ADD --chmod=644 --checksum=sha256:35b9fc9bfb7a201a6e0b9e3ce71b639a830a2347d4aea55a2b1affbc487a1fb3 https://raw.githubusercontent.com/jstedfast/MailKit/5.1.1/LICENSE /out/licenses/dotnet/mailkit/
ADD --chmod=644 --checksum=sha256:c613af70a219d1cafd732f2cefd4fca9f1462ac5696f8461108a7d643513f3bf https://raw.githubusercontent.com/jstedfast/MimeKit/5.1.1/LICENSE /out/licenses/dotnet/mimekit.core/
ADD --chmod=644 --checksum=sha256:cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30 https://raw.githubusercontent.com/ericsink/SQLitePCL.raw/v3.0.5/LICENSE.TXT /out/licenses/dotnet/sqlitepclraw/
ADD --chmod=644 --checksum=sha256:5a1ab2f670f86dd2f8d42e40a8459cc278ca6d5225a7e2a5fa3ea0184396a6d9 https://raw.githubusercontent.com/ericsink/SQLitePCL.raw/v3.0.5/NOTICE.TXT /out/licenses/dotnet/sqlitepclraw/

# シェルもパッケージマネージャも無い chiseled。AOT の実行ファイルは .NET の実行環境が要らないので runtime-deps。
# uid 65532 で動かし (k8s の runAsUser と同じ)、ファイルは root のもののまま (読むだけ)。k8s ではルートを読み取り専用にする
FROM ${RUNTIME_IMAGE}
WORKDIR /app
EXPOSE 8080
# 元のイメージの ASPNETCORE_HTTP_PORTS は使わない (PORT で決める。残すと起動のたびに警告が出る)
ENV ASPNETCORE_HTTP_PORTS=
COPY --from=build /out/app ./
COPY --from=build /out/licenses ./licenses
COPY --from=og /out/og ./wwwroot/blog/og
USER 65532:65532
# 死活の確認は k8s のプローブ (deploy/deployment.yaml の /healthz) でする
ENTRYPOINT ["/app/Doany"]
