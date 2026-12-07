using System.Text.Json;
using System.Text.RegularExpressions;
using IijmioMcp.Protocol;

namespace IijmioMcp.Desktop;

internal sealed record TunnelSettings(string Executable, string Id)
{
    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IijmioMcp");

    private static string SettingsFile => Path.Combine(DataDirectory, "tunnel.json");

    public static TunnelSettings Load()
    {
        try
        {
            return JsonSerializer.Deserialize<TunnelSettings>(File.ReadAllText(SettingsFile), BalanceProtocol.Json)
                ?? new("", "");
        }
        catch (FileNotFoundException) { return new("", ""); }
        catch (DirectoryNotFoundException) { return new("", ""); }
    }

    public void Validate()
    {
        if (string.IsNullOrEmpty(Executable) || !Path.IsPathFullyQualified(Executable) ||
            !Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(Executable) ||
            !Regex.IsMatch(Id ?? "", @"\Atunnel_(?:[a-z0-9]{4}_)?[a-z0-9]{32}\z", RegexOptions.CultureInvariant))
            throw new ArgumentException("公式 tunnel-client の実行ファイルと、Platform に表示されたトンネル ID を指定してください。");
    }

    public void Save(string newKey)
    {
        Validate();
        if (newKey.Length == 0)
        {
            if (string.IsNullOrEmpty(CredentialStore.ReadTunnelKey(Id)))
                throw new ArgumentException("このトンネルの実行用 API キーを入力してください。");
        }
        else
        {
            CredentialStore.SaveTunnelKey(Id, newKey);
        }

        Directory.CreateDirectory(DataDirectory);
        var temp = SettingsFile + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this, BalanceProtocol.Json));
            File.Move(temp, SettingsFile, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}
