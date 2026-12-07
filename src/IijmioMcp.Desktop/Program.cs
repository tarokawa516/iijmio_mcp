using IijmioMcp.Protocol;

namespace IijmioMcp.Desktop;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        string? demoScenario = args.FirstOrDefault(arg => arg.StartsWith("--demo=", StringComparison.Ordinal))?[7..];
        if (args.Contains("--demo", StringComparer.Ordinal))
            demoScenario ??= "notice";

        ApplicationConfiguration.Initialize();
        using var instance = new Mutex(true, @"Local\" + BalanceProtocol.PipeName(demoScenario is not null), out var first);
        if (!first)
        {
            MessageBox.Show("同じモードの iijmio_mcp がすでに起動しています。", "iijmio_mcp");
            return;
        }

        Application.Run(new MainForm(demoScenario));
    }
}
