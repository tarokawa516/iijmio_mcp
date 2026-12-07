using System.ComponentModel;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using IijmioMcp.Protocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IijmioMcp.Server;

internal sealed record ServerMode(bool Demo);

[McpServerToolType]
internal sealed class BalanceTool(ServerMode mode)
{
    [McpServerTool(Name = "get_packet_balance", ReadOnly = true, Destructive = false, OpenWorld = true)]
    [Description("Read the IIJmio Giga Plan balance, its scope, and intermediate notices seen during this lookup. The Windows app can sign in with its saved credentials. Demo results are fictional.")]
    public async Task<CallToolResult> GetPacketBalance(CancellationToken cancellationToken)
    {
        var reply = await RequestAsync(cancellationToken);
        return new CallToolResult
        {
            IsError = !reply.IsSuccess(),
            StructuredContent = JsonSerializer.SerializeToElement(reply, BalanceProtocol.Json),
            Content = [new TextContentBlock { Text = JsonSerializer.Serialize(reply, BalanceProtocol.Json) }]
        };
    }

    private async Task<BalanceReply> RequestAsync(CancellationToken cancellationToken)
    {
        using var pipe = new NamedPipeClientStream(".", BalanceProtocol.PipeName(mode.Demo),
            PipeDirection.InOut, BalanceProtocol.Options, TokenImpersonationLevel.Identification);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(55));
        try
        {
            await pipe.ConnectAsync(2000, timeout.Token);
            await pipe.WriteAsync(new byte[] { BalanceProtocol.ReadBalance }, timeout.Token);
            return await JsonSerializer.DeserializeAsync<BalanceReply>(pipe, BalanceProtocol.Json, timeout.Token)
                ?? Error("desktop_unavailable", "Windows アプリから応答を受け取れませんでした。");
        }
        catch (TimeoutException)
        {
            return Error("desktop_unavailable", "同じ Windows セッションで対応するモードの iijmio_mcp を起動してください。");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Error("timeout", "Windows アプリからの応答が時間内に届きませんでした。アプリの画面を確認してください。");
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return Error("desktop_unavailable", "Windows アプリと通信できません。同じユーザーと権限で起動してください。");
        }
    }

    private BalanceReply Error(string code, string message) => new(code, message, mode.Demo);
}
