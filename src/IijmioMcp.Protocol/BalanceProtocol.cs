using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IijmioMcp.Protocol;

public sealed record BalanceReply(
    string Status, string Message, bool Demo,
    decimal? RemainingGb = null, DateTimeOffset? ObservedAt = null,
    string? BalanceScope = null, IReadOnlyList<IntermediateNotice>? Notices = null)
{
    public bool IsSuccess() => Status == "ok";
}

public sealed record IntermediateNotice(string Kind, string Summary, string Handling);

public static class BalanceProtocol
{
    // The request is one byte. Neither URLs nor account data cross this pipe.
    public const byte ReadBalance = 1;
    public const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string PipeName(bool demo)
    {
        using var process = Process.GetCurrentProcess();
        using var user = WindowsIdentity.GetCurrent();
        var sid = user.User?.Value ?? throw new InvalidOperationException("Windows user unavailable.");
        return $"IijmioMcp.{sid}.{process.SessionId}.{(demo ? "demo" : "live")}";
    }
}
