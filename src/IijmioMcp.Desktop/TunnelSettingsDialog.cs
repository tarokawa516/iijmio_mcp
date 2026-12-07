using System.ComponentModel;

namespace IijmioMcp.Desktop;

internal sealed class TunnelSettingsDialog : Form
{
    private readonly TextBox executable = new() { Width = 410 };
    private readonly TextBox id = new() { Width = 410, MaxLength = 44 };
    private readonly TextBox key = new() { Width = 410, MaxLength = 1024, UseSystemPasswordChar = true };

    public TunnelSettingsDialog(TunnelSettings settings)
    {
        Text = "Secure MCP Tunnel の設定";
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        executable.Text = settings.Executable;
        id.Text = settings.Id;

        var browse = new Button { Text = "参照…", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var chooser = new OpenFileDialog { Filter = "実行ファイル (*.exe)|*.exe", CheckFileExists = true };
            if (chooser.ShowDialog(this) == DialogResult.OK)
                executable.Text = chooser.FileName;
        };
        var pathRow = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        pathRow.Controls.AddRange([executable, browse]);
        var save = new Button { Text = "保存", AutoSize = true };
        var cancel = new Button { Text = "キャンセル", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
        buttons.Controls.AddRange([save, cancel]);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, Padding = new Padding(12)
        };
        layout.Controls.Add(new Label { Text = "公式 tunnel-client の実行ファイル", AutoSize = true });
        layout.Controls.Add(pathRow);
        layout.Controls.Add(new Label { Text = "Platform のトンネル ID", AutoSize = true });
        layout.Controls.Add(id);
        layout.Controls.Add(new Label { Text = "トンネル実行用 API キー（登録済みなら空欄で保持）", AutoSize = true });
        layout.Controls.Add(key);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = save;
        CancelButton = cancel;
        save.Click += Save;
    }

    private void Save(object? sender, EventArgs args)
    {
        try
        {
            var input = key.Text.Trim();
            if (input.Any(char.IsWhiteSpace))
                throw new ArgumentException("トンネル実行用 API キーの空白を確認してください。");
            new TunnelSettings(executable.Text.Trim(), id.Text.Trim()).Save(input);
            key.Clear();
            DialogResult = DialogResult.OK;
        }
        catch (ArgumentException ex)
        {
            MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, "トンネル設定を保存できません。Windows の資格情報マネージャーと設定フォルダーを確認してください。",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        key.Clear();
        base.OnFormClosed(e);
    }
}
