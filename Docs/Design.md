# 設計メモ

## 対象と構成

IIJmio ギガプランの残量照会だけを扱います。データシェアグループを一つに特定できる場合は、各回線の表示が併記されていてもグループの総残量を返します。グループを区別できず候補が複数ある場合は停止します。IIJmio の残量表示には更新間隔があるため、応答の時刻は画面を読み取った時刻です。 [IIJmio の残量照会案内](https://help.iijmio.jp/answer/6120904073cc70001c012007/) [データシェア時の残量表示](https://help.iijmio.jp/answer/60bf3505c1ae5600193b150d/)

```mermaid
flowchart LR
    Chat["ChatGPT"] --> Tunnel["Secure MCP Tunnel"]
    Dot["dot（確認予定）"] -.-> Tunnel
    Tunnel -->|stdio| Server["IijmioMcp.Server"]
    Local["ローカル MCP クライアント"] -->|stdio| Server
    Server -->|名前付きパイプ| Desktop["IijmioMcp.Desktop"]
    Desktop --> WebView["WebView2"]
    Desktop --> Windows["Windows 資格情報と通知"]
    WebView --> IIJ["IIJmio 会員専用ページ"]
    Desktop -->|公開ラベルから再構成した案内画像| Luna["OpenAI Responses API"]
```

デスクトップアプリと stdio MCP サーバーを分ける構成は、隣接リポジトリの `imap-mcp` を参考にしました。デスクトップアプリは UI とブラウザを持ち、同じ Windows ユーザー・ログオンセッションの名前付きパイプで残量照会を受け付けます。MCP 側は `get_packet_balance` 一つを公開します。ツールに URL、クリック指示、ユーザー名、パスワードを渡す引数はありません。模擬モードと実サイトモードのパイプを分け、応答に `demo` を含めます。

## ブラウザと停止条件

- 実サイト用 WebView2 のプロファイルは `%LOCALAPPDATA%\IijmioMcp\WebView2` に置きます。Cookie は有効で、セッションの有効期間は IIJmio 側の仕様に従います。WebView2 のパスワード自動保存と入力候補の保存を無効にします。模擬モードは Windows の一時フォルダーに専用プロファイルを作ります。 [WebView2 プロファイルの仕様](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/user-data-folder)
- 実サイトのトップレベル遷移先は HTTPS の `www.iijmio.jp` に限ります。実地確認では未ログイン時に同一ホストの HTTP ログイン URL へリダイレクトされたため、その通信はキャンセルし、確認済みのログインパスを HTTPS で開き直します。新規ウィンドウや別ホストへの遷移を要求された場合はそこで止め、画面確認を求めます。
- ブラウザ内で、公式の残量照会 URL と表示中の見出しを照合します。「総残量」のラベルごとに近くの GB 値を抽出し、同じ表示枠のグループ・回線の表示を確認します。MCP には数値と `balanceScope` を返し、グループ名・氏名・回線番号はブラウザ内に留めます。
- メンテナンス、追加認証、ログイン情報の不一致、ログイン待ち、未知の画面、タイムアウト、複数候補を区別します。残量が曖昧な場合は残量を返しません。追加認証や CAPTCHA は Windows 画面での手動対応とします。
- Windows アプリが読み取り失敗を検知した場合は、同じ案内を画面と通知領域に表示します。MCP には `isError` と固定の状態・案内を返します。Windows アプリが起動していない場合は MCP が起動を案内します。

## DOM と画像の比較

DOM では、既知のラベルに結び付いた数値を確認しやすく、回線番号や画面本文をローカルで扱えます。画像は、フォームを覆うお知らせや DOM 構造が想定と異なる画面の分類候補です。模擬画面を使って、両方式の画面判定、誤判定時の停止、処理時間を確認します。特に「メンテナンス」と「追加認証」を見分けられるか、複数の残量を一つの値として採用しないかを確認します。

中間案内には `gpt-6-luna` の `reasoning.effort=high` を使います。実サイトでは画面の画像を直接取得せず、DOM で見つけた「mio優待券のお知らせ」「サービス照会」などの公開ラベルと操作種別を使って、判定用の画像を組み立てます。内容を特定できない案内は、分類できなかったことを記録します。模擬モードの比較ボタンでは、確認してから模擬画面の実画像を送れます。 [GPT-6 Luna の仕様](https://developers.openai.com/api/docs/models/gpt-6-luna) [画像入力の仕様](https://developers.openai.com/api/docs/guides/images-vision) [構造化出力](https://developers.openai.com/api/docs/guides/structured-outputs)

Luna の分類とローカルの条件が一致した場合だけ、同じ案内の「閉じる」などを押すか、アプリの残量照会 URL を開きます。モデルに URL やクリック先を指定させません。確認が必要な操作、追加認証、表示の変化を確認できない場合は停止します。途中の案内は `notices` に種類、公開ラベルから作った要約、処理結果を表示順で入れます。停止した応答にもそれまでの案内を含めます。

## 資格情報と接続

- Luna の API キーは `IijmioMcp/openai/vision-api-key` として Windows 資格情報マネージャーに保存します。キーは OpenAI API の認証ヘッダーに使い、HTTP 401 の場合は Windows で更新を案内します。MCP 応答と通知にはキー、Cookie、画面本文や画像を含めません。
- mioID（または登録メールアドレス）とパスワードは、Windows の専用ダイアログから一組の汎用資格情報 `IijmioMcp/iijmio/login` として保存します。Windows 資格情報マネージャーのユーザー名欄には固定名 `IIJmio` を使います。登録・更新画面は両方をマスクし、開くたびに空欄にします。更新時は両方を入力して一組で置き換えます。
- IIJmio ログイン情報と OpenAI API キーを登録・更新する際に Windows Hello で設定者を確認します。使用時のアクセス制御はローカルの Windows ユーザーとセッションで行い、照会ごとの本人確認は不要です。Windows 11 と Windows Hello は登録・更新に必要です。 [Microsoft のデスクトップアプリ向け本人確認 API](https://learn.microsoft.com/en-us/windows/win32/api/userconsentverifierinterop/nf-userconsentverifierinterop-iuserconsentverifierinterop-requestverificationforwindowasync)
- 実サイトの公開ログイン画面で確認した入力欄とボタンを、HTTPS の `www.iijmio.jp/auth/login/` に限って操作します。WebView2 を非表示にして送信し、サイト側に残っているログイン欄を空にしてから表示します。入力済みの欄やダイアログがある場合は自動入力を止めます。保存済みログインの処理中は WebView2 のリソース要求を IIJmio の HTTPS オリジンに制限します。ログイン情報が拒否された場合は更新を案内し、追加認証に進んだ場合はその画面を保ちます。
- MCP は既存のログインセッションを使い、必要な場合は保存済みのログイン情報で一度ログインを試行します。保存済み情報が拒否された場合は、Windows アプリで更新するまで同じアプリ実行中の自動ログインを止めます。ログイン情報は、MCP、Luna の画像判定、通知、アプリのログに渡しません。
- トンネル実行用 API キーは、Luna 用キーとは別の項目として、トンネル ID ごとに Windows 資格情報マネージャーに保存します。Windows アプリが実行用キーを子プロセスの環境変数に渡し、同梱する stdio MCP サーバーを `tunnel-client` から起動します。アプリのトンネル設定ファイルには実行ファイルのパスとトンネル ID を保存します。
- トンネルは起動中の Windows アプリと同じユーザー・セッションを使います。起動・停止は Windows アプリの実サイトモードから操作し、状態はループバックの `/readyz` で確認します。接続先の ChatGPT ワークスペースへの関連付けと利用権限は OpenAI 側で設定します。ChatGPT からの初回照会を実地で確認しました。 [接続手順と試験結果](Tunnel.md) [Secure MCP Tunnel](https://developers.openai.com/api/docs/guides/secure-mcp-tunnels)

## 次の試作で確認すること

1. 実アカウントで保存済みログインと追加認証を確認し、ログイン完了後の URL、優待券のお知らせ、残量ラベルと回線・シェアグループの対応をローカルで確認する。
2. 複数回線で返す情報を決める。候補は、設定した一回線の残量、シェアグループの残量、匿名化した単位ごとの残量。
3. 実サイトの識別条件を更新し、安全に閉じられることを確認したお知らせの操作を個別に追加する。
4. 模擬画面の画像判定を評価し、実サイトでの運用はローカル DOM と手動対応で足りるか検討する。
5. dot で同じカスタムプラグインを有効にして、`get_packet_balance` を呼ぶ。
