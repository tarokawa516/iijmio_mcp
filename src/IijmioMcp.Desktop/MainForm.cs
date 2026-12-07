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
    private readonly ComboBox scenario = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly Label status = new() { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(10, 7, 10, 7) };
    private readonly Button open;
    private readonly Button check;
    private readonly Button compare;
    private readonly Button editLogin;
    private readonly Button savedLogin;
    private readonly Button key;
    private readonly TunnelClient tunnel = new();
    private readonly Button editTunnel;
    private readonly Button toggleTunnel;
    private readonly Label tunnelStatus = new() { AutoSize = true, Padding = new Padding(6, 7, 6, 0), Text = "トンネル停止中" };
    private readonly System.Windows.Forms.Timer tunnelTimer = new() { Interval = 2000 };
    private bool ready;
    private bool busy;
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

    public MainForm(string? demoScenario)
    {
        demo = demoScenario is not null;
        Text = demo ? "iijmio_mcp — 模擬モード" : "iijmio_mcp — IIJmio 残量照会";
        Icon = SystemIcons.Application;
        ClientSize = new Size(960, 650);
        MinimumSize = new Size(760, 420);
        var view = new WebView2 { Dock = DockStyle.Fill };
        browser = new BalanceBrowser(view, demo);
        tray = new NotifyIcon { Icon = Icon, Text = "iijmio_mcp", Visible = true };
        tray.DoubleClick += (_, _) => OpenWindow();
        tray.BalloonTipClicked += (_, _) => OpenWindow();

        open = NewButton(demo ? "模擬画面を開く" : "残量照会を開く");
        check = NewButton("残量を読み取る");
        compare = NewButton("模擬画面を Luna で判定");
        editLogin = NewButton("IIJmio ログイン情報を登録・更新");
        savedLogin = NewButton("保存済み情報でログイン");
        key = NewButton("OpenAI API キーを登録・更新");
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
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(7) };
        toolbar.Controls.AddRange([open, check]);
        if (demo)
        {
            scenario.Items.AddRange(Scenarios.Select(item => item.Label).ToArray());
            scenario.SelectedIndex = Math.Max(0, Array.FindIndex(Scenarios, item => item.Id == demoScenario));
            toolbar.Controls.AddRange([scenario, compare, key]);
        }
        else
        {
            toolbar.Controls.AddRange([editLogin, savedLogin, key]);
        }

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = demo ? 3 : 4 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(toolbar, 0, 0);
        layout.Controls.Add(view, 0, 1);
        layout.Controls.Add(status, 0, 2);
        if (!demo)
        {
            var tunnelBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(7, 0, 7, 7) };
            tunnelBar.Controls.AddRange([editTunnel, toggleTunnel, tunnelStatus]);
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(tunnelBar, 0, 3);
        }
        Controls.Add(layout);
        SetBusy(false);
        status.Text = "ブラウザを準備しています。";
        Shown += async (_, _) => await StartAsync(lifetime.Token);
    }

    private string SelectedScenario => demo ? Scenarios[scenario.SelectedIndex].Id : "";

    private async Task StartAsync(CancellationToken token)
    {
        _ = ListenAsync(token);
        try
        {
            await browser.InitializeAsync();
            if (token.IsCancellationRequested)
                return;
            browser.Open(SelectedScenario);
            ready = true;
            status.Text = demo ? "模擬モードで待機しています。" : "残量照会を開いています。ログインはこの画面で行ってください。";
            SetBusy(false);
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
                Publish("WebView2 を起動できません。WebView2 Runtime とプロファイルの権限を確認してください。", error: true);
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
            Publish(unavailable.Message, error: true);
            return unavailable;
        }

        SetBusy(true);
        try
        {
            var reply = await browser.ReadAsync(token);
            Publish(reply.IsSuccess() ? $"{reply.Message} {reply.RemainingGb:0.##} GB" : reply.Message, !reply.IsSuccess());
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
                Publish("OpenAI API キーを Windows アプリで登録してください。", error: true);
                return;
            }
            var image = await browser.CaptureDemoAsync();
            var judgment = await LunaClassifier.ClassifyAsync(image, key, token);
            if (!token.IsCancellationRequested)
                Publish(judgment.Message, judgment.Error);
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
                Publish("Luna の判定を取得できませんでした。模擬画面と API への接続を確認してください。", error: true);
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
            Publish("OpenAI API キーを Windows 資格情報マネージャーに保存しました。", error: false);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Publish("OpenAI API キーを保存できませんでした。Windows 資格情報マネージャーを確認してください。", error: true);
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
                Publish("IIJmio のログイン情報を Windows 資格情報マネージャーに保存しました。", error: false);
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
                Publish("資格情報を登録・更新するには Windows Hello を設定してください。", error: true);
                return false;
            }
            var consent = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(
                Handle, "iijmio_mcp の資格情報を登録・更新します。").AsTask(token);
            if (consent == UserConsentVerificationResult.Verified)
                return true;
            Publish("Windows Hello の本人確認が完了しなかったため、設定を中止しました。", error: false);
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
                Publish("Windows Hello で設定者を確認できませんでした。", error: true);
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
            SetTunnelStatus("トンネル設定を読み取れません。設定ファイルを確認してください。", true);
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
                tunnelStatus.Text = "トンネル停止中";
            }
            else
            {
                tunnel.Start(TunnelSettings.Load());
                tunnelStatus.Text = "接続準備中";
                tunnelTimer.Start();
            }
        }
        catch (ArgumentException ex)
        {
            SetTunnelStatus(ex.Message, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetTunnelStatus("トンネルを開始または停止できません。設定と実行ファイルを確認してください。", true);
        }
        UpdateTunnelButtons();
    }

    private async Task RefreshTunnelAsync(CancellationToken token)
    {
        tunnelTimer.Stop();
        var state = await tunnel.CheckAsync(token);
        if (token.IsCancellationRequested)
            return;
        SetTunnelStatus(state.Message, state.Error);
        UpdateTunnelButtons();
        if (tunnel.IsRunning)
            tunnelTimer.Start();
    }

    private void SetTunnelStatus(string message, bool error)
    {
        if (error && tunnelStatus.Text != message)
            tray.ShowBalloonTip(5000, "iijmio_mcp Secure MCP Tunnel", message, ToolTipIcon.Warning);
        tunnelStatus.Text = message;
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
                Publish("公式のログイン画面を開き、手入力欄を空にしてから実行してください。追加認証はブラウザ画面で操作してください。", error: true);
                return;
            }

            var login = CredentialStore.ReadLogin();
            if (login is null)
            {
                Publish("「IIJmio ログイン情報を登録・更新」でログイン情報を登録してください。", error: true);
                return;
            }

            status.Text = "IIJmio にログインしています。";
            var result = await browser.UseSavedLoginAsync(login, token);
            if (!token.IsCancellationRequested)
                Publish(result.Message, result.Error);
        }
        catch (Exception)
        {
            if (!token.IsCancellationRequested)
                Publish("保存済み情報でログインできませんでした。資格情報とブラウザ画面を確認してください。", error: true);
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

    private void Publish(string message, bool error)
    {
        status.Text = message;
        if (error)
            tray.ShowBalloonTip(5000, "iijmio_mcp", message, ToolTipIcon.Warning);
    }

    private void OpenWindow()
    {
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        lifetime.Cancel();
        tunnelTimer.Dispose();
        try { tunnel.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        tray.Dispose();
        lifetime.Dispose();
        base.OnFormClosed(e);
    }
}
