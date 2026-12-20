# syntax=docker/dockerfile:1@sha256:572cebbc2b15e6f84c077742952674889cb63cd5e9b80abdffcbe587b6f19183
# doany.io のイメージ。ASP.NET Core (src/) を Native AOT で 1 つの実行ファイルにする。
#
#   docker build -t site .
#   docker build --target test .   # 単体テストだけ

ARG SDK_IMAGE=mcr.microsoft.com/dotnet/sdk:11.0.101-resolute-aot@sha256:dcff5b9a2df3503e29e1c906b9ae75644083efc2d4ee723070320a59c7d153f9
ARG RUNTIME_IMAGE=mcr.microsoft.com/dotnet/runtime-deps:11.0.1-resolute-chiseled@sha256:35afbb04b2c3bef1648e794eec329de7124c1bc492fcfd3e600dbd704e5e8f90

ARG BUN_IMAGE=oven/bun:1.5.0-slim@sha256:87bb0c95059d336a4f0eeb75385e4035a6027e7323ac0d91587c2fa83e44123d

# 画面の CSS と TS (web/) を bun build で圧縮して /out/assets に出す。検査 (lint・fmt・型) は CI (check.yml)。
# Blades (CSS) は npm の配布物から layered/* を取り、全ページで読むもの (blades.css) とフォームの部品 (blades-forms.css) にまとめて同じく圧縮する。
# 版は Renovate が上げる。ファイル名にハッシュは付けない (アプリが起動時に付ける。Shared/Assets.cs)
FROM ${BUN_IMAGE} AS web
WORKDIR /web
# renovate: datasource=npm depName=@sveti/blades
ARG BLADES_VERSION=3.1.4
ADD https://registry.npmjs.org/@sveti/blades/-/blades-${BLADES_VERSION}.tgz /tmp/blades.tgz
COPY web/ ./
RUN tar xzf /tmp/blades.tgz -C /tmp && cd /tmp/package/css/layered \
 && cat variables.css layout/document.css content/typography.css content/link.css content/button.css content/misc.css utilities.css > /web/blades.css \
 && cp forms/basics.css /web/blades-forms.css \
 && mkdir -p /out/licenses/blades && cp /tmp/package/LICENSE.md /out/licenses/blades/ \
 && cd /web && bun build --minify site.ts site.css home.css contact.css blades.css blades-forms.css --outdir /out/assets

# .NET のソース
FROM ${SDK_IMAGE} AS src
WORKDIR /src
COPY Directory.Build.props Doany.slnx global.json ./
COPY src/ ./src/
COPY tests/ ./tests/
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

# シェルもパッケージマネージャも無い chiseled。AOT の実行ファイルは .NET の実行環境が要らないので runtime-deps。
# uid 65532 で動かし (k8s の runAsUser と同じ)、ファイルは root のもののまま (読むだけ)。k8s ではルートを読み取り専用にする
FROM ${RUNTIME_IMAGE}
WORKDIR /app
EXPOSE 8080
# 元のイメージの ASPNETCORE_HTTP_PORTS は使わない (PORT で決める。残すと起動のたびに警告が出る)
ENV ASPNETCORE_HTTP_PORTS=
COPY --from=build /out/app ./
COPY --from=build /out/licenses ./licenses
USER 65532:65532
# 死活の確認は k8s のプローブ (deploy/deployment.yaml の /healthz) でする
ENTRYPOINT ["/app/Doany"]
