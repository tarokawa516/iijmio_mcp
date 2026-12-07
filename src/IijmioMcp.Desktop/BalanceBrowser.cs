using System.Text.Json;
using IijmioMcp.Protocol;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace IijmioMcp.Desktop;

internal sealed partial class BalanceBrowser(WebView2 view, bool demo)
{
    private const string DemoHost = "iijmio-demo.test";
    private const string LiveHost = "www.iijmio.jp";
    private const string BalancePath = "/service/setup/hdc/couponstatus/";
    private const string LoginPath = "/auth/login/";
    private readonly bool demo = demo;
    private ulong? navigationId;
    private bool loading;
    private bool failed;
    private bool blocked;
    private bool upgradedLoginRedirect;
    private bool usingSavedLogin;
    private bool savedLoginRejected;
    private bool showAfterNavigation;
    private CoreWebView2 Core => view.CoreWebView2;
    public event Action<string>? StatusChanged;

    public async Task InitializeAsync()
    {
        var appData = demo ? Path.GetTempPath() : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var profile = Path.Combine(appData, "IijmioMcp", demo ? "WebView2Demo" : "WebView2");
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile);
        await view.EnsureCoreWebView2Async(environment);
        Core.Settings.AreDevToolsEnabled = false;
        Core.Settings.IsWebMessageEnabled = false;
        Core.Settings.AreHostObjectsAllowed = false;
        Core.Settings.IsPasswordAutosaveEnabled = false;
        Core.Settings.IsGeneralAutofillEnabled = false;
        Core.NewWindowRequested += (_, args) =>
        {
            args.Handled = true;
            blocked = true;
            StatusChanged?.Invoke("別ウィンドウを要求");
        };
        Core.DownloadStarting += (_, args) => args.Cancel = true;
        Core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        Core.NavigationStarting += (_, args) =>
        {
            if (!IsAllowed(args.Uri))
            {
                args.Cancel = true;
                if (!demo && args.IsRedirected && !upgradedLoginRedirect &&
                    Uri.TryCreate(args.Uri, UriKind.Absolute, out var redirect) &&
                    redirect.Scheme == Uri.UriSchemeHttp && redirect.IsDefaultPort && redirect.UserInfo.Length == 0 &&
                    redirect.Host.Equals(LiveHost, StringComparison.OrdinalIgnoreCase) && redirect.AbsolutePath == LoginPath)
                {
                    // The balance page may redirect to HTTP login. Cancel it before issuing a fresh HTTPS GET.
                    upgradedLoginRedirect = true;
                    navigationId = null;
                    var secureLogin = new UriBuilder(redirect) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
                    view.BeginInvoke(() =>
                    {
                        if (!view.IsDisposed)
                            Core.Navigate(secureLogin.AbsoluteUri);
                    });
                }
                else
                {
                    blocked = true;
                    StatusChanged?.Invoke("画面確認が必要");
                }
                return;
            }

            navigationId = args.NavigationId;
            loading = true;
            failed = false;
            blocked = false;
            StatusChanged?.Invoke("読み込み中");
        };
        Core.NavigationCompleted += (_, args) =>
        {
            if (args.NavigationId != navigationId)
                return;
            loading = false;
            failed = !args.IsSuccess;
            StatusChanged?.Invoke(failed ? "表示エラー" : OnLoginPage() ? "ログイン画面" : "表示済み");
            if (showAfterNavigation && args.IsSuccess && !blocked)
            {
                showAfterNavigation = false;
                view.Show();
            }
        };
        Core.ProcessFailed += (_, _) =>
        {
            failed = true;
            StatusChanged?.Invoke("WebView2 エラー");
        };
        if (demo)
            Core.SetVirtualHostNameToFolderMapping(DemoHost, Path.Combine(AppContext.BaseDirectory, "Demo"),
                CoreWebView2HostResourceAccessKind.Deny);
        Core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        Core.WebResourceRequested += (_, args) =>
        {
            if ((demo || usingSavedLogin) && !IsAllowed(args.Request.Uri))
                args.Response = environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
        };
    }

    public void Open(string scenario)
    {
        loading = true;
        upgradedLoginRedirect = false;
        Core.Navigate(demo
            ? $"https://{DemoHost}/index.html?scenario={Uri.EscapeDataString(scenario)}"
            : $"https://{LiveHost}{BalancePath}");
    }

    public void LoginSettingsUpdated() => savedLoginRejected = false;

    public async Task<bool> CanUseSavedLoginAsync(CancellationToken token)
    {
        if (!OnLoginPage())
            return false;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(4));
        var currentNavigation = navigationId;
        var result = await RunLoginScriptAsync("return id.value === '' && password.value === '';", budget.Token);
        return result && OnLoginPage() && navigationId == currentNavigation;
    }

    public async Task<(string Message, bool Error)> UseSavedLoginAsync(IijmioLogin login, CancellationToken token)
    {
        if (!OnLoginPage())
            return ("公式ログイン画面を開いてから実行してください。", true);

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(12));
        var currentNavigation = navigationId;
        usingSavedLogin = true;
        view.Hide();
        try
        {
            var id = JsonSerializer.Serialize(login.Id);
            var password = JsonSerializer.Serialize(login.Password);
            var filled = await RunLoginScriptAsync($$"""
                if (id.value !== '' || password.value !== '') return false;
                const setValue = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
                id.style.setProperty('-webkit-text-security', 'disc', 'important');
                window.addEventListener('pagehide', () => {
                    setValue.call(id, '');
                    setValue.call(password, '');
                }, { once: true });
                setValue.call(id, {{id}});
                setValue.call(password, {{password}});
                id.dispatchEvent(new Event('input', { bubbles: true }));
                password.dispatchEvent(new Event('input', { bubbles: true }));
                return true;
                """, budget.Token);
            if (!filled || !OnLoginPage() || navigationId != currentNavigation ||
                !await RunLoginScriptAsync($$"""
                    if (id.value !== {{id}} || password.value !== {{password}} ||
                        submit.getAttribute('aria-disabled') === 'true') return false;
                    submit.click();
                    return true;
                    """, budget.Token))
                return ("ログイン画面を確認できなかったため、処理を停止しました。", true);

            while (true)
            {
                var page = await ReadDomAsync(budget.Token);
                if (blocked || failed)
                    return ("ログイン後の画面を表示できませんでした。Windows のブラウザ画面を確認してください。", true);
                if (page?.State == "login_rejected")
                {
                    savedLoginRejected = true;
                    return ("IIJmio がログイン情報を受け付けませんでした。「IIJmio ログイン情報…」で更新してください。", true);
                }
                if (page?.State == "additional_auth")
                    return ("追加認証が必要です。Windows のブラウザ画面で対応してください。", false);
                if (page?.State == "maintenance")
                    return ("IIJmio の画面にメンテナンスが表示されています。", true);
                if (!OnLoginPage())
                    return ("IIJmio の画面が切り替わりました。表示された内容を確認してください。", false);
                await Task.Delay(200, budget.Token);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return ("ログイン結果を時間内に確認できませんでした。表示された画面を確認してください。", true);
        }
        finally
        {
            var safeToShow = !token.IsCancellationRequested && await ClearAfterSavedLoginAsync(token);
            usingSavedLogin = false;
            if (safeToShow && !token.IsCancellationRequested)
            {
                view.Show();
            }
            else if (!token.IsCancellationRequested)
            {
                // Keep the WebView hidden until a fresh document replaces the populated login page.
                showAfterNavigation = true;
                Open("");
            }
        }
    }

    private async Task<bool> ClearAfterSavedLoginAsync(CancellationToken token)
    {
        try
        {
            return !IsAllowed(Core.Source) ||
                await Core.ExecuteScriptAsync(ClearLoginFields).WaitAsync(TimeSpan.FromSeconds(2), token) == "true";
        }
        catch (Exception)
        {
            return false;
        }
    }

    private bool IsLoginAddress() => !demo && IsAllowed(Core.Source) && new Uri(Core.Source).AbsolutePath == LoginPath;
    private bool OnLoginPage() => !loading && !failed && !blocked && IsLoginAddress();

    private async Task<bool> RunLoginScriptAsync(string operation, CancellationToken token) =>
        await Core.ExecuteScriptAsync("(() => {" + LoginControls + operation + "})()").WaitAsync(token) == "true";

    public async Task<byte[]> CaptureDemoAsync()
    {
        var source = Core.Source;
        var currentNavigation = navigationId;
        if (!demo || !IsAllowed(source) || new Uri(source).AbsolutePath != "/index.html" || loading || blocked || failed)
            throw new InvalidOperationException();
        using var stream = new MemoryStream();
        await Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        if (loading || blocked || failed || Core.Source != source || navigationId != currentNavigation || stream.Length == 0)
            throw new InvalidOperationException();
        return stream.ToArray();
    }

    private async Task<PageReading?> ReadDomAsync(CancellationToken cancellationToken)
    {
        while (loading && !blocked && !failed)
            await Task.Delay(100, cancellationToken);

        var source = Core.Source;
        if (blocked || failed || !IsAllowed(source))
            return null;

        var currentNavigation = navigationId;
        var json = await Core.ExecuteScriptAsync(InspectPage + "(null)").WaitAsync(cancellationToken);
        if (loading || blocked || failed || Core.Source != source || navigationId != currentNavigation)
            return null;
        return JsonSerializer.Deserialize<PageReading>(json, BalanceProtocol.Json);
    }

    private bool IsAllowed(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Host.Equals(demo ? DemoHost : LiveHost, StringComparison.OrdinalIgnoreCase);

    private const string LoginControls = $$"""
        if (location.origin !== 'https://{{LiveHost}}' || location.pathname !== '{{LoginPath}}') return false;
        const visible = element => element.checkVisibility({ visibilityProperty: true, opacityProperty: true });
        const pageText = document.body.innerText;
        if (!pageText.includes('mioパスワード') ||
            document.querySelector('iframe[src*="captcha" i],input[autocomplete=one-time-code]') ||
            Array.from(document.querySelectorAll('dialog[open],[role=dialog],[role=alertdialog],[aria-modal=true]')).some(visible))
            return false;
        const ids = Array.from(document.querySelectorAll('input[type=text][name=j_username]')).filter(visible);
        const passwords = Array.from(document.querySelectorAll('input[type=password][name=j_password]')).filter(visible);
        const buttons = Array.from(document.querySelectorAll('.login_box a.pink_btn'))
            .filter(element => visible(element) && element.innerText.trim() === 'ログイン');
        if (ids.length !== 1 || passwords.length !== 1 || buttons.length !== 1) return false;
        const [id] = ids;
        const [password] = passwords;
        const [submit] = buttons;
        const box = submit.closest('.login_box');
        if (!box.contains(id) || !box.contains(password) ||
            id.readOnly || id.disabled || password.readOnly || password.disabled ||
            (submit.target && submit.target !== '_self')) return false;
        """;

    private const string ClearLoginFields = $$"""
        (() => {
            if (location.origin !== 'https://{{LiveHost}}') return true;
            for (const input of document.querySelectorAll('input[name=j_username],input[name=j_password]')) {
                Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(input, '');
                input.dispatchEvent(new Event('input', { bubbles: true }));
                if (input.value !== '') return false;
            }
            return true;
        })();
        """;
}
