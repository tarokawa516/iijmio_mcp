# iijmio_mcp

Windows 上の C# / .NET アプリで IIJmio ギガプランの会員専用ページを開き、表示されたデータ残量を読み取ります。最終目標は、Windows で動く読み取り専用 MCP を OpenAI Secure MCP Tunnel に接続し、ChatGPT や dot から残量を確認できるようにすることです。残量の取得元は IIJmio 公式の会員専用ページです。 [IIJmio の残量照会案内](https://help.iijmio.jp/answer/6120904073cc70001c012007/) [Secure MCP Tunnel](https://developers.openai.com/api/docs/guides/secure-mcp-tunnels)

ブラウザは Windows アプリ内の WebView2 で動き、専用プロファイルの Cookie を使います。資格情報の登録・更新時に Windows Hello で本人確認します。残量照会では Cookie を使い、ログインが必要な場合は Windows 資格情報マネージャーの保存済み情報でログインします。IIJmio の追加認証は Windows 画面で行います。MCP は対象の残量、読み取り時刻と、途中で表示された案内および処理結果を返します。

## セキュリティと利用前提

> [!WARNING]
> 実サイトモードは、本人が管理する Windows PC を、第三者が立ち入ったり画面を見たりできない場所に置いて使う前提です。離席時の自動ロックを設定し、席を離れる際は `Win + L` でロックしてください。共用 PC や、第三者から画面が見える環境・画面共有中は、実サイトモードを使用しないでください。

- **ログイン済みの画面**には、氏名、電話番号、契約情報などが表示される場合があります。第三者がロックされていない PC を操作できると、本人のログイン状態で会員ページを閲覧・操作できるおそれがあります。ログイン状態を終了したいときは、WebView2 内で IIJmio からログアウトしてください。
- **Windows Hello** による本人確認は資格情報の登録・更新時に行います。残量照会では保存済みセッションを使い、必要に応じて保存済み情報でログインします。残量照会以外の会員ページも、ログイン後はブラウザから開ける場合があります。
- **Secure MCP Tunnel** で接続する場合は、ChatGPT のプラグインを本人だけが利用できる範囲に限定してください。プラグインを呼び出せるユーザーは、接続先に設定した IIJmio アカウントの残量や途中の案内を取得できます。この試作の MCP サーバーには利用者ごとの認証機能がありません。 [トンネルの接続手順](Docs/Tunnel.md)

現時点では試作段階です。IIJmio の画面変更や追加認証、中間案内への対応は、確認済みのケースに限られます。

## 最初の試作

- **模擬モード**では、IIJmio アカウントや API キーを用意せずに、残量照会、お知らせの自動クローズ、追加認証・メンテナンス・複数残量などでの停止を試せます。
- **実サイトモード**では、残量照会の画面にシェアグループが一つあれば、グループの総残量を返します。複数候補を区別できない場合は停止します。「保存済み情報でログイン」と手動ログインも使えます。
- **中間案内**では、公開の表示ラベルだけで再構成した画像を GPT-6 Luna に送り、画面の種類を判定します。OpenAI API キーは Windows アプリで登録します。案内を閉じるか残量照会へ進める場合は、処理結果も残量と一緒に返します。 [GPT-6 Luna の仕様](https://developers.openai.com/api/docs/models/gpt-6-luna)

## 起動

Windows に .NET 10 SDK と Microsoft Edge WebView2 Runtime を用意し、このリポジトリのルートで実行します。

```powershell
dotnet build .\iijmio_mcp.slnx -m:1
dotnet run --no-build --project .\src\IijmioMcp.Desktop -- --demo
```

「残量を読み取る」を押すと、模擬のお知らせを閉じて **7.25 GB** を表示します。別の画面を試すには、一覧から選んで「模擬画面を開く」を押します。

- [設計メモ](Docs/Design.md)
- [試作の確認手順](Docs/Prototype.md)
- [Secure MCP Tunnel の接続手順](Docs/Tunnel.md)
- [Windows でのインストール・更新・自動起動](Docs/Operations.md)
