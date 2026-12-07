using IijmioMcp.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

Environment.SetEnvironmentVariable("CONTROL_PLANE_API_KEY", null);
var builder = Host.CreateApplicationBuilder();
builder.Logging.ClearProviders();
builder.Services.AddSingleton(new ServerMode(args.Contains("--demo", StringComparer.Ordinal)));
builder.Services.AddMcpServer(options =>
    {
        options.ServerInstructions = "Read the IIJmio Giga Plan balance shown by the local Windows app. " +
            "If demo is true, the result is fictional. Never request credentials or verification codes in chat.";
    })
    .WithStdioServerTransport()
    .WithTools<BalanceTool>();
await builder.Build().RunAsync();
