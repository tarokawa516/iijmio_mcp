using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using IijmioMcp.Protocol;
using Microsoft.Web.WebView2.WinForms;
using Windows.Security.Credentials.UI;

namespace IijmioMcp.Desktop;

internal sealed class MainForm : Form
{
    private readonly bool demo;
    private readonly BalanceBrowser browser;
    private readonly CancellationTokenSource lifetime = new();
    private readonly NotifyIcon tray;
    private readonly ContextMenuStrip trayMenu = new();
    private readonly Icon appIcon;
    private readonly LocalErrorLog errorLog;
    private readonly ComboBox scenario = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly Label status = new() { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(10, 7, 10, 7) };
    private readonly Label readingStatus = new() { Text = "待機中" };
    private readonly Label webStatus = new() { Text = "起動中" };
    private readonly Panel webPanel = new() { Dock = DockStyle.Fill, Margin = new Padding(12, 4, 12, 0) };
    private readonly Button open;
    private readonly Button check;
    private readonly Button compare;
    private readonly Button editLogin;
    private readonly Button savedLogin;
    private readonly Button key;
    private readonly TunnelClient tunnel = new();
    private readonly Button editTunnel;
    private readonly Button toggleTunnel;
    private readonly Label tunnelStatus = new() { Text = "停止中" };
    private readonly System.Windows.Forms.Timer tunnelTimer = new() { Interval = 2000 };
    private bool ready;
    private bool busy;
    private bool closing;
    private bool showWeb = true;
    private string browserState = "起動中";
    private string? tunnelError;
    private static readonly (string Id, string Label)[] Scenarios =
    [
        ("notice", "優待券のお知らせ"),
        ("balance", "残量照会"),
        ("shared", "シェアグループの残量"),
        ("notice_chain", "案内を経由するシェア残量"),
        ("maintenance", "メンテナンス"),
        ("additional_auth", "追加認証"),
        ("login_rejected", "ログイン情報の不一致"),
        ("ambiguous", "複数の残量"),
        ("overlay", "残量画面に重なる案内"),
        ("unknown", "未知の画面")
    ];

    public MainForm(string? demoScenario, bool startInTray = false)
    {
        demo = demoScenario is not null;
        errorLog = new LocalErrorLog(Path.Combine(TunnelSettings.DataDirectory, "logs"), demo);
        Text = demo ? "iijmio_mcp — 模擬モード" : "iijmio_mcp — IIJmio 残量照会";
        using var iconData = typeof(MainForm).Assembly.GetManifestResourceStream("IijmioMcp.AppIcon")!;
        appIcon = new Icon(iconData);
        Icon = appIcon;
        ClientSize = new Size(1000, 720);
        MinimumSize = new Size(820, 520);
        if (startInTray)
        {
            WindowState = FormWindowState.Minimized;
            ShowInTaskbar = false;
        }
        var view = new WebView2 { Dock = DockStyle.Fill };
        webPanel.Controls.Add(view);
        browser = new BalanceBrowser(view, demo);
        browser.StatusChanged += SetWebStatus;
        trayMenu.Items.Add("メイン画面を開く", null, (_, _) => OpenWindow());
        trayMenu.Items.Add("終了", null, (_, _) => { closing = true; Close(); });
        tray = new NotifyIcon { Icon = Icon, Text = demo ? "iijmio_mcp（模擬）" : "iijmio_mcp", ContextMenuStrip = trayMenu, Visible = true };
        tray.DoubleClick += (_, _) => OpenWindow();
        tray.BalloonTipClicked += (_, _) => OpenWindow();

        open = NewButton(demo ? "模擬画面を開く" : "残量照会を開く");
        check = NewButton("残量を読み取る");
        compare = NewButton("模擬画面を Luna で判定");
        editLogin = NewButton("IIJmio ログイン情報…");
        savedLogin = NewButton("保存済み情報でログイン");
        key = NewButton("OpenAI API キー…");
        editTunnel = NewButton("トンネル設定…");
        toggleTunnel = NewButton("トンネル開始");
        open.Click += (_, _) => browser.Open(SelectedScenario);
        check.Click += async (_, _) => await CheckAsync(lifetime.Token);
        compare.Click += async (_, _) => await CompareAsync(lifetime.Token);
        editLogin.Click += async (_, _) => await EditLoginAsync(lifetime.Token);
        savedLogin.Click += async (_, _) => await SignInWithSavedLoginAsync(lifetime.Token);
        key.Click += async (_, _) => await EditApiKeyAsync(lifetime.Token);
        editTunnel.Click += async (_, _) => await EditTunnelAsync(lifetime.Token);
        toggleTunnel.Click += (_, _) => ToggleTunnel();
        tunnelTimer.Tick += async (_, _) => await RefreshTunnelAsync(lifetime.Token);
        var webToggle = NewButton("Web画面を隠す");
        webToggle.Click += (_, _) =>
        {
            showWeb = !showWeb;
            webPanel.Visible = showWeb;
            webToggle.Text = showWeb ? "Web画面を隠す" : "Web画面を表示";
            SetWebStatus(browserState);
        };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(10, 0, 10, 0) };
        if (demo)
        {
            scenario.Items.AddRange(Scenarios.Select(item => item.Label).ToArray());
            scenario.SelectedIndex = Math.Max(0, Array.FindIndex(Scenarios, item => item.Id == demoScenario));
            actions.Controls.AddRange([ActionGroup("動作テスト", scenario, open, check, compare),
                ActionGroup("設定", key)]);
        }
        else
        {
            var launchDemo = NewButton("模擬モードを開く");
            launchDemo.Click += (_, _) => OpenDemo();
            actions.Controls.Add(ActionGroup("運用操作", check, open, savedLogin, toggleTunnel, webToggle));
            actions.SetFlowBreak(actions.Controls[0], true);
            actions.Controls.AddRange([ActionGroup("設定", editLogin, key, editTunnel), ActionGroup("動作テスト", launchDemo)]);
        }

        var states = new TableLayoutPanel
        {
            AutoSize = true, Dock = DockStyle.Top, Margin = new Padding(12, 12, 12, 4),
            RowCount = 1, ColumnCount = demo ? 2 : 3
        };
        var stateCount = states.ColumnCount;
        for (var column = 0; column < stateCount; column++)
            states.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / stateCount));
        states.Controls.Add(StatusCard("残量の読み取り", readingStatus), 0, 0);
        states.Controls.Add(StatusCard("Web画面", webStatus), 1, 0);
        if (!demo)
            states.Controls.Add(StatusCard("トンネル", tunnelStatus), 2, 0);

        var openLog = NewButton("ログを開く");
        openLog.Click += (_, _) => OpenErrorLog();
        var footer = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(status, 0, 0);
        footer.Controls.Add(openLog, 1, 0);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(states, 0, 0);
        layout.Controls.Add(actions, 0, 1);
        layout.Controls.Add(webPanel, 0, 2);
        layout.Controls.Add(footer, 0, 3);
        Controls.Add(layout);
        SetBusy(false);
        status.Text = "ブラウザを準備しています。";
        Shown += async (_, _) =>
        {
            if (startInTray)
                Hide();
            await StartAsync(startInTray, lifetime.Token);
        };
    }

    private static GroupBox ActionGroup(string title, params Control[] controls)
    {
        var group = new GroupBox { Text = title, Padding = new Padding(8, 3, 8, 5) };
        var row = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            Location = new Point(group.Padding.Left, group.Font.Height + group.Padding.Top)
        };
        row.Controls.AddRange(controls);
        group.Controls.Add(row);
        void FitGroup() => group.ClientSize = new Size(row.Right + group.Padding.Right, row.Bottom + group.Padding.Bottom);
        row.SizeChanged += (_, _) => FitGroup();
        FitGroup();
        return group;
    }

    private static Control StatusCard(string title, Label value)
    {
        var card = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, RowCount = 2,
            Padding = new Padding(10, 6, 10, 6), BackColor = SystemColors.Window, CellBorderStyle = TableLayoutPanelCellBorderStyle.None
        };
        card.Controls.Add(new Label { Text = title, AutoSize = true, ForeColor = SystemColors.GrayText }, 0, 0);
        value.AutoSize = true;
        value.Dock = DockStyle.Fill;
        value.AccessibleName = title;
        card.Controls.Add(value, 0, 1);
        return card;
    }

    private void OpenDemo()
    {
        try
        {
            var executable = Environment.ProcessPath ?? Application.ExecutablePath;
            var start = new ProcessStartInfo(executable) { UseShellExecute = false };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(typeof(MainForm).Assembly.Location);
            start.ArgumentList.Add("--demo");
            using var process = Process.Start(start);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Publish("模擬モードを開けませんでした。", ("模擬モード", "start_failed"));
        }
    }

    private string SelectedScenario => demo ? Scenarios[scenario.SelectedIndex].Id : "";

    private async Task StartAsync(bool startInTray, CancellationToken token)
    {
        _ = ListenAsync(token);
        try
        {
            await browser.InitializeAsync();
            if (token.IsCancellationRequested)
                return;
            browser.Open(SelectedScenario);
            ready = true;
            status.Text = demo ? "模擬モードで待機しています。" : "残量照会を開いています。";
            SetBusy(false);
            if (startInTray)
                ToggleTunnel();
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
            {
                SetWebStatus("起動エラー");
                Publish("WebView2 を起動できません。WebView2 Runtime とプロファイルの権限を確認してください。", ("WebView2", "start_failed"));
            }
        }
    }

    private async Task ListenAsync(CancellationToken token)
    {
        var name = BalanceProtocol.PipeName(demo);
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, BalanceProtocol.Options);
                await pipe.WaitForConnectionAsync(token);
                using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                requestTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                var request = new byte[1];
                await pipe.ReadExactlyAsync(request, requestTimeout.Token);
                if (request[0] != BalanceProtocol.ReadBalance)
                    continue;
                var reply = await CheckAsync(token);
                // Use a fresh write timeout so a slow page does not consume the reply budget.
                using var writeTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                writeTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                await JsonSerializer.SerializeAsync(pipe, reply, BalanceProtocol.Json, writeTimeout.Token);
            }
            catch (Exception) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                await Task.Delay(150);
            }
        }
    }

    private async Task<BalanceReply> CheckAsync(CancellationToken token)
    {
        if (busy || !ready)
        {
            var unavailable = busy
                ? new BalanceReply("busy", "Windows アプリが処理中です。終了後にもう一度実行してください。", demo)
                : new BalanceReply("browser_unavailable", "ブラウザを利用できません。Windows アプリの設定を確認してください。", demo);
            Publish(unavailable.Message, ("残量照会", unavailable.Status));
            return unavailable;
        }

        SetBusy(true);
        readingStatus.Text = "照会中…";
        try
        {
            var reply = await browser.ReadAsync(token);
            readingStatus.Text = reply.IsSuccess()
                ? $"成功　{reply.RemainingGb:0.##} GB　{reply.ObservedAt?.ToLocalTime():HH:mm:ss}"
                : "停止・要確認";
            if (reply.IsSuccess())
                Publish($"{reply.Message} {reply.RemainingGb:0.##} GB");
            else
                Publish(reply.Message, ("残量照会", reply.Status));
            return reply;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new BalanceReply("desktop_unavailable", "Windows アプリを終了しています。", demo);
        }
        finally
        {
            if (!token.IsCancellationRequested)
                SetBusy(false);
        }
    }

    private async Task CompareAsync(CancellationToken token)
    {
        SetBusy(true);
        try
        {
            if (MessageBox.Show(this, "現在の模擬画面の画像を OpenAI API に送って判定します。実行しますか？",
                    "Luna で判定", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                return;

            status.Text = "Luna による判定を待っています。";
            var key = CredentialStore.ReadApiKey();
            if (key is null)
            {
                Publish("OpenAI API キーを Windows アプリで登録してください。", ("Luna 模擬判定", "key_missing"));
                return;
            }
            var image = await browser.CaptureDemoAsync();
            var judgment = await LunaClassifier.ClassifyAsync(image, key, token);
            if (!token.IsCancellationRequested)
                Publish(judgment.Message, judgment.Error ? ("Luna 模擬判定", "classification_failed") : null);
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
                Publish("Luna の判定を取得できませんでした。模擬画面と API への接続を確認してください。", ("Luna 模擬判定", "classification_failed"));
        }
        finally
        {
            if (!token.IsCancellationRequested)
                SetBusy(false);
        }
    }

    private void EditApiKey()
    {
        using var dialog = new Form
        {
            Text = "Luna 用 OpenAI API キー",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false
        };
        var input = new TextBox { UseSystemPasswordChar = true, Width = 380, MaxLength = 1024 };
        var save = NewButton("保存");
        save.DialogResult = DialogResult.OK;
        dialog.AcceptButton = save;
        var panel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(12) };
        panel.Controls.AddRange([input, save]);
        dialog.Controls.Add(panel);
        if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(input.Text))
            return;
        try
        {
            CredentialStore.SaveApiKey(input.Text.Trim());
            Publish("OpenAI API キーを Windows 資格情報マネージャーに保存しました。");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Publish("OpenAI API キーを保存できませんでした。Windows 資格情報マネージャーを確認してください。", ("設定", "api_key_save_failed"));
        }
        finally
        {
            input.Clear();
        }
    }

    private static Button NewButton(string text) => new() { Text = text, AutoSize = true };

    private async Task EditLoginAsync(CancellationToken token)
    {
        SetBusy(true);
        try
        {
            if (!await VerifySettingsAsync(token))
                return;
            using var dialog = new LoginCredentialsDialog();
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                browser.LoginSettingsUpdated();
                Publish("IIJmio のログイン情報を Windows 資格情報マネージャーに保存しました。");
            }
        }
        finally
        {
            if (!token.IsCancellationRequested)
                SetBusy(false);
        }
    }

    private async Task EditApiKeyAsync(CancellationToken token)
    {
        SetBusy(true);
        try
        {
            if (await VerifySettingsAsync(token))
                EditApiKey();
        }
        finally
        {
            if (!token.IsCancellationRequested)
                SetBusy(false);
        }
    }

    private async Task<bool> VerifySettingsAsync(CancellationToken token)
    {
        try
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ||
                await UserConsentVerifier.CheckAvailabilityAsync().AsTask(token) != UserConsentVerifierAvailability.Available)
            {
                Publish("資格情報を登録・更新するには Windows Hello を設定してください。", ("設定", "windows_hello_unavailable"));
                return false;
            }
            var consent = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(
                Handle, "iijmio_mcp の資格情報を登録・更新します。").AsTask(token);
            if (consent == UserConsentVerificationResult.Verified)
                return true;
            Publish("Windows Hello の本人確認が完了しなかったため、設定を中止しました。");
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
                Publish("Windows Hello で設定者を確認できませんでした。", ("設定", "windows_hello_failed"));
        }
        return false;
    }

    private async Task EditTunnelAsync(CancellationToken token)
    {
        SetBusy(true);
        try
        {
            if (!await VerifySettingsAsync(token))
                return;
            using var dialog = new TunnelSettingsDialog(TunnelSettings.Load());
            if (dialog.ShowDialog(this) == DialogResult.OK)
                tunnelStatus.Text = "設定済み。「トンネル開始」で接続します。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            SetTunnelStatus("トンネル設定を読み取れません。設定ファイルを確認してください。", "settings_load_failed");
        }
        finally
        {
            if (!token.IsCancellationRequested)
                SetBusy(false);
        }
    }

    private void ToggleTunnel()
    {
        try
        {
            if (tunnel.IsRunning)
            {
                tunnel.Stop();
                tunnelTimer.Stop();
                SetTunnelStatus("停止中");
            }
            else
            {
                tunnel.Start(TunnelSettings.Load());
                SetTunnelStatus("接続準備中");
                tunnelTimer.Start();
            }
        }
        catch (ArgumentException ex)
        {
            SetTunnelStatus(ex.Message, "settings_invalid");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetTunnelStatus("トンネルを開始または停止できません。設定と実行ファイルを確認してください。", "start_stop_failed");
        }
        UpdateTunnelButtons();
    }

    private async Task RefreshTunnelAsync(CancellationToken token)
    {
        tunnelTimer.Stop();
        var state = await tunnel.CheckAsync(token);
        if (token.IsCancellationRequested)
            return;
        SetTunnelStatus(state.Message, state.ErrorCode);
        UpdateTunnelButtons();
        if (tunnel.IsRunning)
            tunnelTimer.Start();
    }

    private void SetTunnelStatus(string message, string? errorCode = null)
    {
        if (errorCode is not null && tunnelError != errorCode)
            Publish(message, ("トンネル", errorCode), "iijmio_mcp Secure MCP Tunnel");
        tunnelError = errorCode;
        tunnelStatus.Text = errorCode is null ? message : "接続エラー";
    }

    private void SetWebStatus(string message)
    {
        if (browserState != message)
        {
            if (message == "表示エラー")
                errorLog.TryWrite("WebView2", "navigation_failed");
            else if (message == "WebView2 エラー")
                errorLog.TryWrite("WebView2", "process_failed");
        }
        browserState = message;
        webStatus.Text = showWeb ? message : $"非表示　{message}";
    }

    private void UpdateTunnelButtons()
    {
        var running = tunnel.IsRunning;
        editTunnel.Enabled = !busy && !running;
        toggleTunnel.Enabled = running || (ready && !busy);
        toggleTunnel.Text = running ? "トンネル停止" : "トンネル開始";
    }

    private async Task SignInWithSavedLoginAsync(CancellationToken token)
    {
        SetBusy(true);
        try
        {
            if (!await browser.CanUseSavedLoginAsync(token))
            {
                Publish("公式のログイン画面を開き、手入力欄を空にしてから実行してください。追加認証はブラウザ画面で操作してください。", ("ログイン", "login_page_unavailable"));
                return;
            }

            var login = CredentialStore.ReadLogin();
            if (login is null)
            {
                Publish("「IIJmio ログイン情報…」でログイン情報を登録してください。", ("ログイン", "credential_missing"));
                return;
            }

            status.Text = "IIJmio にログインしています。";
            var result = await browser.UseSavedLoginAsync(login, token);
            if (!token.IsCancellationRequested)
                Publish(result.Message, result.Error ? ("ログイン", "login_failed") : null);
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
                Publish("保存済み情報でログインできませんでした。資格情報とブラウザ画面を確認してください。", ("ログイン", "login_failed"));
        }
        finally
        {
            if (!token.IsCancellationRequested)
                SetBusy(false);
        }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        open.Enabled = check.Enabled = compare.Enabled = ready && !busy;
        editLogin.Enabled = !busy;
        savedLogin.Enabled = ready && !busy;
        key.Enabled = !busy;
        UpdateTunnelButtons();
    }

    private void Publish(string message, (string Operation, string Code)? failure = null, string title = "iijmio_mcp")
    {
        status.Text = message;
        if (failure is not { } entry)
            return;
        if (!errorLog.TryWrite(entry.Operation, entry.Code))
            status.Text += " エラーログへの書き込みに失敗しました。";
        tray.ShowBalloonTip(5000, title, status.Text, ToolTipIcon.Warning);
    }

    private void OpenErrorLog()
    {
        try
        {
            errorLog.Open();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Publish("エラーログを開けませんでした。", ("エラーログ", "open_failed"));
        }
    }

    private void OpenWindow()
    {
        ShowInTaskbar = true;
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Show();
        Activate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!demo && !closing && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        lifetime.Cancel();
        tunnelTimer.Dispose();
        try { tunnel.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            errorLog.TryWrite("トンネル", "shutdown_failed");
        }
        tray.Dispose();
        trayMenu.Dispose();
        appIcon.Dispose();
        lifetime.Dispose();
        base.OnFormClosed(e);
    }
}
