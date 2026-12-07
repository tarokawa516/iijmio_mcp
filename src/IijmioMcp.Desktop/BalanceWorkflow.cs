using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using IijmioMcp.Protocol;

namespace IijmioMcp.Desktop;

internal sealed partial class BalanceBrowser
{
    public async Task<BalanceReply> ReadAsync(CancellationToken cancellationToken)
    {
        var notices = new List<IntermediateNotice>();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(46));
        try
        {
            return (await ReadBalanceAsync(notices, budget.Token)) with { Notices = notices.ToArray() };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Reply("timeout", "残量照会が時間内に終わりませんでした。Windows の画面を確認してください。") with { Notices = notices.ToArray() };
        }
        catch (Win32Exception)
        {
            return Reply("credential_error", "Windows アプリで資格情報を確認してください。") with { Notices = notices.ToArray() };
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException or JsonException)
        {
            return Reply("browser_error", "ブラウザの画面を読み取れませんでした。Windows の画面を確認してください。") with { Notices = notices.ToArray() };
        }
    }

    private async Task<BalanceReply> ReadBalanceAsync(List<IntermediateNotice> notices, CancellationToken token)
    {
        var attemptedLogin = false;
        var openedBalance = false;
        var page = await ReadCurrentScreenAsync(token);
        for (var step = 0; step < 7; step++)
        {
            if (blocked)
                return Reply("manual_action", "ブラウザが別の画面を開こうとしました。Windows の画面を確認してください。");
            if (failed)
                return Reply("browser_error", "残量照会画面を表示できません。通信状態と Windows の画面を確認してください。");

            switch (page?.State)
            {
                case "balance":
                    return ParseBalance(page.Values);
                case "maintenance":
                    notices.Add(new("maintenance", "IIJmio のメンテナンス案内が表示されました。", "stopped"));
                    return Reply("maintenance", "IIJmio の画面にメンテナンスが表示されています。");
                case "additional_auth":
                    notices.Add(new("additional_auth", "IIJmio の追加認証画面が表示されました。", "stopped"));
                    return Reply("additional_auth", "IIJmio の追加認証を Windows のブラウザ画面で完了してください。");
                case "login_rejected":
                    return Reply("login_rejected", "IIJmio がログイン情報を受け付けませんでした。Windows アプリで更新してください。");
                case "login_required" when !demo:
                    if (savedLoginRejected)
                        return Reply("login_rejected", "IIJmio のログイン情報を Windows アプリで更新してください。");
                    if (attemptedLogin)
                        return Reply("login_required", "IIJmio のログインが完了していません。Windows の画面を確認してください。");
                    var login = CredentialStore.ReadLogin();
                    if (login is null)
                        return Reply("login_required", "Windows アプリで IIJmio のログイン情報を登録してください。");
                    attemptedLogin = true;
                    if (!await WaitForLoginControlsAsync(token))
                    {
                        var latest = await ReadDomAsync(token);
                        if (latest is { State: not "login_required" })
                        {
                            page = latest;
                            continue;
                        }
                        return Reply("login_required", "空欄の公式ログイン画面を確認できません。Windows の画面を確認してください。");
                    }
                    var result = await UseSavedLoginAsync(login, token);
                    page = await ReadCurrentScreenAsync(token);
                    if (result.Error && page?.State == "login_required")
                        return Reply(savedLoginRejected ? "login_rejected" : "login_required", result.Message);
                    continue;
                case "member_home" when !openedBalance:
                    openedBalance = true;
                    Open("");
                    page = await ReadCurrentScreenAsync(token);
                    continue;
            }

            if (page?.Screen is not { } screen)
                return Reply("unknown_screen", "画面を判定できませんでした。Windows のブラウザ画面を確認してください。");

            var currentSource = Core.Source;
            var currentNavigation = navigationId;
            var summary = screen.Summary();
            notices.Add(new("unknown", summary, "stopped"));
            var judgment = await ClassifyIntermediateAsync(screen, token);
            var kind = judgment.State ?? "unknown";
            notices[^1] = new(kind, summary, "stopped");

            if (judgment.Error)
                return Reply("luna_unavailable", judgment.Message);

            if (kind is "notice" or "service_inquiry" &&
                !loading && !blocked && !failed && currentNavigation == navigationId && currentSource == Core.Source &&
                await ContinueFromNoticeAsync(screen, kind, openedBalance, token))
            {
                openedBalance |= screen.Action == "open_balance";
                var next = await WaitForDifferentScreenAsync(currentSource, currentNavigation, screen, token);
                if (next is null || (next.Screen?.Stamp == screen.Stamp && currentSource == Core.Source &&
                    currentNavigation == navigationId))
                    return Reply("manual_action", "案内の操作後に画面が変わりませんでした。Windows の画面を確認してください。");
                notices[^1] = new(kind, summary, screen.Action == "dismiss" ? "dismissed" : "continued_to_balance");
                page = next;
                continue;
            }

            return kind switch
            {
                "maintenance" => Reply("maintenance", "Luna がメンテナンスの可能性を判定しました。Windows の画面を確認してください。"),
                "additional_auth" => Reply("additional_auth", "Luna が追加認証の可能性を判定しました。Windows の画面を確認してください。"),
                _ => Reply(page.State == "unknown" ? "unknown_screen" : "manual_action",
                    "案内の内容と続行操作を Windows の画面で確認してください。")
            };
        }
        return Reply("manual_action", "案内が続いたため残量照会を停止しました。Windows の画面を確認してください。");
    }

    private async Task<bool> WaitForLoginControlsAsync(CancellationToken token)
    {
        for (var attempt = 0; attempt < 20 && OnLoginPage(); attempt++)
        {
            if (await CanUseSavedLoginAsync(token))
                return true;
            await Task.Delay(200, token);
        }
        return false;
    }

    private async Task<PageReading?> ReadCurrentScreenAsync(CancellationToken token)
    {
        var page = await ReadDomAsync(token);
        for (var attempt = 0; attempt < 10 && !blocked && !failed &&
             (page is null || page is { State: "unknown" } && page.Screen?.Topics.Length is not > 0); attempt++)
        {
            await Task.Delay(200, token);
            page = await ReadDomAsync(token);
        }
        return page;
    }

    private async Task<bool> ContinueFromNoticeAsync(NoticeScreen screen, string kind, bool openedBalance, CancellationToken token)
    {
        if (screen.Action != "dismiss" && (screen.Action != "open_balance" || openedBalance))
            return false;
        if (screen.Action == "dismiss" && kind != "notice")
            return false;
        var request = JsonSerializer.Serialize(screen.Stamp);
        if (await Core.ExecuteScriptAsync(InspectPage + "(" + request + ")").WaitAsync(token) != "true")
            return false;
        if (screen.Action == "open_balance" && !demo)
            Open("");
        return true;
    }

    private async Task<PageReading?> WaitForDifferentScreenAsync(
        string source, ulong? previousNavigation, NoticeScreen screen, CancellationToken token)
    {
        PageReading? next = null;
        for (var attempt = 0; attempt < 10; attempt++)
        {
            await Task.Delay(120, token);
            next = await ReadDomAsync(token);
            if (next is not null && (next.Screen?.Stamp != screen.Stamp || source != Core.Source || navigationId != previousNavigation))
                break;
            if (failed || blocked)
                break;
        }
        return next;
    }

    private async Task<LunaJudgment> ClassifyIntermediateAsync(NoticeScreen screen, CancellationToken token)
    {
        if (demo)
            return new(screen.DemoClassification(), "");
        if (screen.PublicLabels().Length == 0)
            return new("unknown", "");
        var key = CredentialStore.ReadApiKey();
        if (key is null)
            return new(null, "案内の判定には、Windows アプリで OpenAI API キーを登録してください。", true);

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
        budget.CancelAfter(TimeSpan.FromSeconds(9));
        try
        {
            return await LunaClassifier.ClassifyAsync(screen.CreateImage(), key, budget.Token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested &&
            ex is OperationCanceledException or HttpRequestException or JsonException or InvalidOperationException)
        {
            return new(null, "Luna の案内判定を取得できませんでした。Windows の画面を確認してください。", true);
        }
    }

    private BalanceReply ParseBalance(BalanceValue[]? values)
    {
        var groups = values?.Where(value => value.Scope == "share_group").ToArray();
        var candidate = groups is { Length: 1 } && values!.All(value => value.Scope is "share_group" or "line")
            ? groups[0]
            : values is { Length: 1 } ? values[0] : null;
        if (candidate?.Amount is { } amount && (candidate.Scope == "share_group" || values is { Length: 1 }) &&
            decimal.TryParse(amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var gb) && gb >= 0)
        {
            var wording = candidate.Scope == "share_group" ? "データシェアグループの総残量です。" : "画面に表示された総残量です。";
            return new BalanceReply("ok", demo ? "模擬データの" + wording : "IIJmio の" + wording,
                demo, gb, DateTimeOffset.Now, candidate.Scope == "share_group" ? "share_group" : "displayed_total");
        }
        return Reply("ambiguous_balance", "対象の総残量を一つに特定できませんでした。Windows の残量照会画面を確認してください。");
    }

    private BalanceReply Reply(string status, string message) => new(status, message, demo);
    private sealed record PageReading(string State, BalanceValue[]? Values, NoticeScreen? Screen);
    private sealed record BalanceValue(string Scope, string? Amount);
}
