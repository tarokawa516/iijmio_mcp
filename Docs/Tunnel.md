# Secure MCP Tunnel の接続

Windows アプリは `tunnel-client` を起動し、同じ Windows ユーザー・ログオンセッションのローカル MCP に接続します。アプリとクライアントは、ChatGPT から照会する間、起動しておきます。接続は Windows から OpenAI へのアウトバウンド HTTPS を使います。 [Secure MCP Tunnel の公式ガイド](https://developers.openai.com/api/docs/guides/secure-mcp-tunnels)

## OpenAI Platform

1. [Platform の Tunnels 設定](https://platform.openai.com/settings/organization/tunnels)で、このアプリ専用のトンネルを作り、`tunnel_…` の ID を控えます。作成には `Tunnels Read + Manage` が必要です。stdio 接続では、一つのトンネル ID に一つのクライアントを起動します。
2. トンネルに、接続する ChatGPT ワークスペースを関連付けます。このアプリは IIJmio のアカウントに接続するため、本人が使う範囲でプラグインへのアクセスを設定します。
3. [Platform の API キー設定](https://platform.openai.com/settings/organization/api-keys)で、トンネル実行に用いるキーと `Tunnels Read + Use` の権限を確認します。Luna の画像判定用とは別に、トンネル専用キーを用意すると、それぞれの権限を絞れます。 [公式の準備手順](https://github.com/openai/tunnel-client/blob/master/docs/onboarding.md)

## Windows

1. [公式リリース](https://github.com/openai/tunnel-client/releases)から Windows に合うビルドを用意します。このワークスペースに展開済みの `tunnel-client-runtime-v0.0.21-windows-amd64\tunnel-client-runtime.exe` も指定できます。
2. 実サイトモードの **「トンネル設定…」** を押して Windows Hello で本人確認します。実行ファイル、トンネル ID、実行用 API キーをここに入力して保存します。キーは Windows 資格情報マネージャーに保存します。
3. 通常起動時は「運用操作」の **「トンネル開始」** を押し、「トンネル」が **「接続準備完了」** になるのを確認します。自動起動時は登録済みのトンネルを開始します。接続しない場合は、トンネル ID、実行用キーの権限、Windows から `api.openai.com` への HTTPS 接続を確認します。通知領域の **「終了」** で、このアプリから開始したトンネルも停止します。 [Windows の運用手順](Operations.md)

## ChatGPT と dot

1. [ChatGPT のプラグイン設定](https://chatgpt.com/#settings/Connectors)から **Add custom MCP server** を選びます。**Connection** を **Tunnel** にして、Windows に登録した同じトンネルを選びます。トンネルが一覧に出ない場合はワークスペースの関連付けと利用権限を確認します。 [カスタム MCP サーバーの追加](https://developers.openai.com/api/docs/guides/custom-mcp-server)
2. この試作では、トンネルで限定した利用範囲内でプラグインを作成します。ローカル MCP に独自の OAuth はありません。共有ワークスペースで利用する場合は、利用者を本人に限定できることを確認します。
3. チャットでプラグインを選び、IIJmio のデータ残量を照会します。目印はツール `get_packet_balance` の応答に残量と案内の一覧が含まれることです。
4. dot では、接続したプラグインをそのアカウントで有効にできるか確認し、同じ照会を試します。 [dot のプラグイン設定](https://learn.chatgpt.com/docs/dots/computers-and-apps)

## 確認済みの範囲

公式 Windows 版 `tunnel-client-runtime` 0.0.21 を使い、ループバックに用意した模擬トンネルサービスから同梱 MCP に照会しました。準備完了、ツール検出、模擬残量 21.22 GB と案内二件の応答を確認しました。

実地試験では、ChatGPT からトンネル経由で照会し、データシェアグループの総残量と読み取り時刻を取得しました。ChatGPT の画面で正常終了、実データモード（`demo=false`）、途中の案内なしを確認しました。dot からの照会と、実サイトで中間案内が出た場合のトンネル経由の応答は確認待ちです。
