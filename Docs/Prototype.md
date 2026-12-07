# 試作の確認手順

## 模擬画面

[README の起動手順](../README.md#起動)で模擬モードを起動します。画面を選んで「模擬画面を開く」を押し、「残量を読み取る」で確認します。

| 模擬画面 | 期待する結果 |
| --- | --- |
| 優待券のお知らせ | お知らせを閉じ、Cookie が有効な状態で 7.25 GB を表示 |
| 残量照会 | 7.25 GB を表示 |
| シェアグループの残量 | シェア中の各回線と区別して、グループの総残量 21.22 GB を表示 |
| 案内を経由するシェア残量 | 優待券のお知らせとサービス照会を経由し、21.22 GB と案内二件を返す |
| メンテナンス | `maintenance` で停止 |
| 追加認証 | `additional_auth` で停止 |
| ログイン情報の不一致 | `login_rejected` で停止 |
| 複数の残量 | `ambiguous_balance` で停止 |
| 残量画面に重なる案内 | `manual_action` で停止 |
| 未知の画面 | `unknown_screen` で停止 |

停止理由は下部の案内欄と Windows の通知領域に表示します。通知の表示は Windows の設定に従います。

## ローカル MCP

模擬モードを起動したまま、同じ Windows ユーザーとセッションで MCP クライアントを使います。ビルドで生成された `IijmioMcp.Server.exe` を stdio サーバーとして登録し、引数に `--demo` を指定します。Codex CLI の場合は次のように登録できます。

```powershell
$mcpExe = (Resolve-Path '.\src\IijmioMcp.Server\bin\Debug\net10.0-windows\IijmioMcp.Server.exe').Path
codex mcp add iijmio-demo -- $mcpExe --demo
```

接続後に `get_packet_balance` を呼びます。成功の目印は `status: "ok"`、`demo: true`、`remainingGb: 7.25` です。停止時は `isError: true` と状態、案内が返ります。試作が終わったら、登録は `codex mcp remove iijmio-demo` で解除できます。 [Codex CLI リファレンス](https://developers.openai.com/codex/cli/reference)

「案内を経由するシェア残量」の場合は、`remainingGb: 21.22` と `balanceScope: "share_group"` を返し、`notices` に優待券のお知らせ（`dismissed`）とサービス照会（`continued_to_balance`）を含めます。模擬モードの自動照会では模擬画面の設定を使って案内を分類します。

## Luna の模擬画像判定

1. Windows の「OpenAI API キーを登録・更新」で比較用キーを保存します。
2. 一覧から模擬画面を選び、「模擬画面を開く」を押します。
3. 「模擬画面を Luna で判定」を押し、サンプル画像の送信を確認します。判定結果は画面下部に表示されます。お知らせの画像を比較する場合は、「残量を読み取る」を押す前に画像を判定します。
4. HTTP 401 の案内が出たら、同じ設定画面でキーを更新します。

## 実サイトでの初回確認

```powershell
dotnet run --no-build --project .\src\IijmioMcp.Desktop
```

1. 「IIJmio ログイン情報を登録・更新」で Windows Hello の本人確認を行い、mioID（または登録メールアドレス）とパスワードを保存します。「OpenAI API キーを登録・更新」にも同じ本人確認があります。登録済みの情報は引き続き使えます。
2. 「残量を読み取る」かローカル MCP の `get_packet_balance` を実行します。公式ログイン画面で保存済みログインが必要な場合は自動で進みます。「保存済み情報でログイン」ボタンからも実行できます。
3. 中間案内が表示された場合は、分類とローカルの操作条件を確認して続行します。追加認証や確認を求める画面で停止した場合は、Windows のブラウザ画面で対応してください。ログイン情報の拒否が表示されたら、登録画面で更新します。保存情報を削除する場合は、Windows の「資格情報マネージャー」から `IijmioMcp/iijmio/login` を削除します。
4. ローカル MCP ではサーバーを引数なしで登録します。応答の `remainingGb`、`balanceScope`、`notices` を画面と照合します。実サイトモードの応答には `demo: false` が入ります。

ChatGPT や dot での確認には [Secure MCP Tunnel の接続手順](Tunnel.md) を使います。

## 資格情報の試験結果

- Windows 資格情報マネージャーで、試験用の一組を登録・読み取り・更新しました。登録画面の両方の欄がマスクされ、開き直すと空欄になることを確認しました。
- WebView2 の模擬ログインでは、入力済みの欄や重なったダイアログがある場合に停止し、模擬のログイン拒否後は入力欄を空にしてブラウザ画面を復帰することを確認しました。
- IIJmio の実サイトでは、HTTPS ログイン画面の操作対象が一致することを確認し、ユーザーの実地テストで保存済み情報からログインして残量照会に遷移しました。

## 自動照会の試験結果

- 実サイトのローカル MCP で、残量の数値、`balanceScope: "share_group"`、`notices: []` を確認しました。この照会では途中の案内が表示されませんでした。
- 模擬モードでは、優待券のお知らせを閉じ、サービス照会から残量表示に進み、21.22 GB と案内二件を返しました。メンテナンス、追加認証、複数候補、続行操作を特定できない案内では停止しました。
- 別の模擬試験では、保存済みログインから始めて、Responses API の応答を二件差し替え、モデル処理を含む案内経由の照会を確認しました。実際の中間案内が表示されたときの Luna の判定精度は実地確認が残っています。
