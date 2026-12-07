using System.Diagnostics;
using System.Net;

namespace IijmioMcp.Desktop;

internal sealed class TunnelClient : IDisposable
{
    private const string RuntimeKey = "CONTROL_PLANE_API_KEY";
    private static readonly string[] ControlledPrefixes =
        ["CONTROL_PLANE_", "MCP_", "HEALTH_", "TUNNEL_CLIENT_", "OPENAI_", "LOG_", "HARPOON_", "CLOUDFLARED_"];
    private readonly HttpClient health = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(2)
    };
    private Process? process;
    private string? healthFile;
    private string? runtimeConfig;
    private DateTimeOffset startedAt;

    public bool IsRunning => process is { HasExited: false };

    public void Start(TunnelSettings settings)
    {
        if (IsRunning)
            return;
        ClearProcess();
        settings.Validate();
        var server = Path.Combine(AppContext.BaseDirectory, "mcp", "IijmioMcp.Server.exe");
        if (!File.Exists(server))
            throw new ArgumentException("同梱の MCP サーバーが見つかりません。アプリをビルドし直してください。");
        var key = CredentialStore.ReadTunnelKey(settings.Id);
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("トンネルの設定画面で実行用 API キーを登録してください。");

        Directory.CreateDirectory(TunnelSettings.DataDirectory);
        var prefix = Path.Combine(TunnelSettings.DataDirectory, "tunnel-" + Guid.NewGuid().ToString("N"));
        healthFile = prefix + ".url";
        runtimeConfig = prefix + ".yaml";
        var start = new ProcessStartInfo(settings.Executable)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var name in start.Environment.Keys.Where(name => ControlledPrefixes.Any(prefix =>
                     name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))).ToArray())
            start.Environment.Remove(name);
        foreach (var argument in new[] {
                     "run", "--config", runtimeConfig, "--control-plane.base-url", "https://api.openai.com",
                     "--control-plane.tunnel-id", settings.Id, "--control-plane.api-key", "env:" + RuntimeKey,
                     "--mcp.command", $"\"{server.Replace('\\', '/')}\"",
                     "--health.listen-addr", "127.0.0.1:0", "--health.url-file", healthFile,
                     "--log.http-raw-unsafe=false" })
            start.ArgumentList.Add(argument);

        start.Environment[RuntimeKey] = key;
        var child = new Process { StartInfo = start };
        child.OutputDataReceived += (_, _) => { };
        child.ErrorDataReceived += (_, _) => { };
        try
        {
            File.WriteAllText(runtimeConfig, "{}\n");
            if (!child.Start())
                throw new InvalidOperationException("トンネルを起動できませんでした。");
            process = child;
            startedAt = DateTimeOffset.UtcNow;
            child.BeginOutputReadLine();
            child.BeginErrorReadLine();
        }
        catch
        {
            if (process is null)
            {
                child.Dispose();
                ClearProcess();
            }
            else
            {
                Stop();
            }
            throw;
        }
        finally
        {
            start.Environment.Remove(RuntimeKey);
        }
    }

    public async Task<(string Message, string? ErrorCode)> CheckAsync(CancellationToken token)
    {
        if (process is not { } child)
            return ("停止中", null);
        if (child.HasExited)
        {
            var exit = child.ExitCode;
            ClearProcess();
            return ($"トンネルが終了しました（コード {exit}）。ID・実行用 API キーと権限を確認してください。", "process_exited");
        }
        if (healthFile is { } file && File.Exists(file))
        {
            try
            {
                var address = (await File.ReadAllTextAsync(file, token)).Trim();
                if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp &&
                    uri.Host == "127.0.0.1" && uri.UserInfo.Length == 0 && !uri.IsDefaultPort)
                {
                    using var reply = await health.GetAsync(new Uri(uri, "/readyz"), token);
                    if (reply.IsSuccessStatusCode && ReferenceEquals(process, child))
                        return ("接続準備完了", null);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or OperationCanceledException)
            {
            }
        }
        if (!ReferenceEquals(process, child))
            return ("停止中", null);
        return DateTimeOffset.UtcNow - startedAt < TimeSpan.FromSeconds(40)
            ? ("接続準備中", null)
            : ("トンネルが未接続です。ID・実行用 API キーと権限、通信状態を確認してください。", "not_ready");
    }

    public void Stop()
    {
        if (process is { HasExited: false } child)
        {
            child.Kill(entireProcessTree: true);
            if (!child.WaitForExit(2000))
                throw new InvalidOperationException("トンネルが停止を完了していません。");
        }
        ClearProcess();
    }

    private void ClearProcess()
    {
        process?.Dispose();
        process = null;
        foreach (var path in new[] { healthFile, runtimeConfig })
        {
            if (path is null)
                continue;
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        healthFile = runtimeConfig = null;
    }

    public void Dispose()
    {
        try { Stop(); }
        finally { health.Dispose(); }
    }
}
