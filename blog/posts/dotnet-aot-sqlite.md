---
title: "小〜中規模のWebアプリをSvelteKit + Bunから.NET(Native AOT)に移した"
zennEmoji: "🔁"
published: 2026-12-20
description: "9月にSvelteKit + Bun + SQLiteに寄せた話を書いたばかりですが、12月に個人で作っているWebアプリのサーバーをASP.NET Core + RazorSlices + Native AOTに移しました。.NETとTypeScriptの使い分けと移し方、イメージやメモリの数字、SQLiteと画面まわりで変わったことを書いていきます。"
image: ""
tags: [".NET", "Native AOT", "RazorSlices", "SQLite", "個人開発"]
category: "Web開発"
draft: false
---

9月に「小〜中規模のWebアプリをSvelteKit + Bun + SQLiteに寄せてみた」という記事を書いたのですが、3か月で構成が変わりました。  
個人で作っているWebアプリのサーバーを、12月にほぼ全部ASP.NET Core + RazorSlices + Native AOTに移しています。

前の記事は中身の大半が古くなったので、この記事に置き換えました。旧記事のURLはこの記事に飛ぶようにしてあります。

## 概要

今の構成は下記の通りです。

- サーバーはASP.NET Core Minimal API + [RazorSlices](https://github.com/DamianEdwards/RazorSlices)、Native AOT
- DBはSQLiteのまま。ドライバはMicrosoft.Data.Sqlite
- 画面の動きはフレームワークに依らない素のTypeScript
- 実行イメージは`runtime-deps`のchiseled(シェル無し。一部はICU入りのchiseled-extra)
- C#のテストはMSTest

今回移したものは下記です。

|                                                     | 何をするもの                         | 移したPR                                                                                                                 |
| --------------------------------------------------- | ------------------------------------ | ------------------------------------------------------------------------------------------------------------------------ |
| [トドロク](https://tk.doany.io/?from=blog-dotnet)                    | 中古車店の台帳                       | 非公開                                                                                                                   |
| [tamasagashi](https://ts.doany.io/)                 | 公的データから作った車両マスターの閲覧 | 非公開                                                                                                                   |
| [lgtm](https://l.doany.io/)                         | LGTM画像の生成と共有                 | [#365](https://github.com/danything/lgtm/pull/365)・[#367](https://github.com/danything/lgtm/pull/367)                   |
| [yuzuriha](https://y.doany.io/)                     | 0円物件を地図に出す                  | [#93ほか](https://github.com/danything/yuzuriha/pull/93)                                                              |
| [worklog](https://github.com/5ym/worklog)           | APIのログから稼働表と日報の下書き    | [#14ほか](https://github.com/5ym/worklog/pull/14)                                                                     |

これより先に[noren](https://github.com/5ym/noren)(旧mogiri)とコメントサーバーのyosegaki(今はサイトに統合)を移していて、同じ時期に会社のサイトとこのブログ(どちらも前はAstro)も同じ形にしました([ブログを.NETに移した記事](/blog/blog-on-dotnet/))。チャットボットの[aizuchi](https://github.com/danything/aizuchi)は最初から.NETで、作っている途中の家の電話の[koukan](https://github.com/danything/koukan)も.NETです。  
yuzurihaは前もSvelteKitでなく素のBunで、DBもありません。sonaeとashiは移している途中で、denpaの本体はまだSvelteKitのままです。

## .NETにした理由

まず型安全だからです。  
あとはNative AOTにするとアタックサーフェイスが減ります。最近はセキュリティのリスクが高いので、ここは大事にしています。  
コンテナのイメージが小さくなって転送量が減るのも大きいです。デプロイを機械的に頻繁にしているので、毎回の転送量が効いてきます。

## 使い分け

9月の時点でも、denpaのチューナーエージェントのように重い処理や常駐するものは.NETで書いていました。  
12月にこれを広げて、サーバー・常駐するもの・配布するもの(Webアプリ・エージェント・CLI)は.NETのNative AOT、使い捨てのスクリプト・CIの手順・IaCはTypeScript(Bun)、という分け方に決めました。

スクリプトに.NETを使わないのは、`dotnet run app.cs`のようにJITで動かすとSDKが重く起動も遅いからです。

### Blazorにしなかった理由

.NETで画面を書くなら普通はBlazorなのですが、サーバーで動かすBlazorはNative AOTに対応していません。  
norenは最初Blazorの静的SSRで書き直したのですが、AOTにするために1週間足らずでRazorSlicesへ移しました。RazorSlicesは`.cshtml`をビルド時にクラスにするのでリフレクションが要らず、AOTが通ります。  
サーバーで動かすBlazorのAOT対応は.NET 12の計画の候補に入っています([dotnet/aspnetcore#51598](https://github.com/dotnet/aspnetcore/issues/51598))。対応すればバックエンドの型安全をフロントにも持ち込めるようになるので、そうなったらまた見直すつもりです。

## 移し方

どのアプリも、いきなり差し替えずに旧(Bun)と新(.NET)を並べて、同じ答えになるのを確かめてから切り替えています。

- lgtm: 読むAPI 124件・書くAPI 54手順が全部同じ。CLIPの埋め込みも45枚がビット単位で同じ
- トドロク: GET 222件とPOST 66本を流した後のDBの表が全部同じ
- tamasagashi: ビルド時に作るSQLiteの中身が旧と同じ
- yuzuriha: 旧版で作った出力をゴールデンファイルとして固定し、.NET版の出力が同じになるのをテストで見る
- 見た目はスクリーンショットをピクセル単位で比べている

大きいものはPRを何本かに分けて、本番のイメージを切り替えるのは終わりのほうの1本だけにしています。突き合わせで違いが出たところは直すか、PRに「振る舞いの違い」として書き残しました。

## 数字に関して

イメージの大きさとメモリは下記の様な感じです。測り方はアプリごとに違うので、アプリ同士で比べるものではありません。

|             | イメージ(旧 → 新)     | メモリ(旧 → 新)                          |
| ----------- | --------------------- | ---------------------------------------- |
| worklog     | 106MB → 35.7MB        | 63.0MB → 51.0MB(4200回叩いた後のRSS)    |
| yuzuriha    | 106MB → 35.2MB        | 77.6MiB → 23.7MiB(各URLを30回ずつ叩いた後。新は収集をCronJobに出したので配信だけ) |
| トドロク    | 117MB → 86MB          | 77.6MiB → 52.4MiB(222ページ × 10周の後。旧は増え続けていた)     |
| tamasagashi | 224MB → 189MB(DB込み) | 28MB → 103MB(2000回叩いた後)            |
| lgtm        | 259MB → 160MB(モデル込み) | 280〜305MB → 246MB(CLIPのグループ分けの後)    |

イメージは全部小さくなりました。負荷をかけた後のメモリは減ったものが多いのですが、tamasagashiは増えています。ここは.NETの負けです。トドロクとtamasagashiは起動直後から.NETのほうが大きめです。  
速さはtamasagashiが2000回(20並列)で21.2秒から3.2秒、トドロクが222ページを5周するのに7.3秒から3.1秒になりました。lgtmのCLIPは1枚あたりはほぼ同じで、まとめて回すと少し遅いくらいです。

## SQLiteに関して

DBはデータを移さずにそのまま使えるようにしています。

ドライバは候補を並べて比べたうえで、AOTで動き、yosegakiでも使っていたのでMicrosoft.Data.Sqliteにしました。比べた表は[lgtm#365](https://github.com/danything/lgtm/pull/365)に書いてあります。

ORMは入れていません。行を型に変換するのは小さな自前の関数で済んでいます。

限界は書き込みが単一ライターで、水平スケールはできないことです。この規模ならPostgreSQLを立てる管理のほうが重い、と考えているのは前と同じです。

## 画面に関して

SvelteKitのような画面の中の移動(SPA)はやめて、サーバーがHTMLを返す普通のページにしました。

lgtmとtamasagashiは例外で、リンクを押したらHTMLを取ってきて中身を差し替える自前の作りにしています。lgtmの`nav.ts`は150行ほどで依存はありません。

画面のJSは、サーバーが付けた`data-*`を見て動く素のTypeScriptです。`<script type="module">`の1行で全部が動きます。  
lgtmでは、Svelteのscoped CSSを`@scope`に置き換え、`:not(._)`を足してSvelteと同じ詳細度に合わせています。CSSはBlades(Pico CSSの後継)をそのまま使っています。

## Bunに関して

Bunはやめたわけではなく、サーバーからは消えて、画面のビルドとテスト、スクリプトに残っています。リントと型の検査を通してから`bun build --minify`でTSとCSSをバンドルし、できたものをイメージに入れます。実行イメージにBunは入りません。

Bunでしか起動できない、ローカルとコンテナでBunのバージョンが違うと事故る、といった穴は移したアプリでは無くなりました。

## 引っかかった点

移して困ったところも書いておきます。

- Stripe.netがAOTで警告を出す  
  Newtonsoft.Jsonとリフレクションに頼っているためです。トドロクは最初からStripe.netを使わず、norenは外して、どちらもHttpClientで直に叩いています。
- 実行イメージにICUが無い  
  chiseledにはICUもtzdataも無いので、旧(JS)の`normalize`・`localeCompare`と全く同じ正規化や日本語の並べ替えが要るところは`chiseled-extra`(chiseledより約41MB大きい)にし、そこまで要らないところは自前で正規化しています。worklogはタイムゾーンのzoneinfoのファイルだけコピーしています。
- ViteのHMRが無くなる  
  lgtmでは手元で画面を見るときもイメージをビルドして動かしています。
- arm64のイメージのビルドが遅い  
  SDKのAOT用イメージはそのままではarm64へクロスビルドできず、worklogはエミュレーションでビルドしているので時間が延びました。

## AIに関して

前回と同じく、今回の書き直しも突き合わせの道具を含めてほぼClaudeに書かせています。

## まとめ

- 個人で作るWebアプリのサーバーはほぼ全部ASP.NET Core + RazorSlices + Native AOTに移した
- DBはSQLiteのまま。Microsoft.Data.Sqliteで、ORMは無し
- イメージは全部小さくなった。負荷をかけた後のメモリは減ったものが多いが、増えたものもある
- 画面は素のTypeScript。Bunはビルドとテストのステージ、スクリプトに残っている
- 移すときは旧と新を並べて突き合わせてから切り替える

Webアプリも常駐するものも同じ.NETになったので、次に何か作るときはたぶんこのまま始めると思います。構成に関して気になる点などあればコメント頂けると助かります。
