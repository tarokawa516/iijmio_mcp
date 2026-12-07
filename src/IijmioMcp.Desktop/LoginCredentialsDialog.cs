using System.ComponentModel;

namespace IijmioMcp.Desktop;

internal sealed class LoginCredentialsDialog : Form
{
    private readonly TextBox id = new() { UseSystemPasswordChar = true, Width = 360, MaxLength = 254 };
    private readonly TextBox password = new() { UseSystemPasswordChar = true, Width = 360, MaxLength = 128 };

    public LoginCredentialsDialog()
    {
        Text = "IIJmio ログイン情報を登録・更新";
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        var save = new Button { Text = "保存", AutoSize = true };
        var cancel = new Button { Text = "キャンセル", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true };
        buttons.Controls.AddRange([save, cancel]);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1, Padding = new Padding(12) };
        layout.Controls.Add(new Label { Text = "mioID または登録メールアドレス", AutoSize = true });
        layout.Controls.Add(id);
        layout.Controls.Add(new Label { Text = "mioパスワード", AutoSize = true });
        layout.Controls.Add(password);
        layout.Controls.Add(buttons);
        Controls.Add(layout);
        AcceptButton = save;
        CancelButton = cancel;
        save.Click += Save;
    }

    private void Save(object? sender, EventArgs args)
    {
        if (string.IsNullOrWhiteSpace(id.Text) || password.TextLength == 0)
        {
            MessageBox.Show(this, "mioID（または登録メールアドレス）とパスワードを入力してください。",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try
        {
            CredentialStore.SaveLogin(new IijmioLogin(id.Text.Trim(), password.Text));
            id.Clear();
            password.Clear();
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex) when (ex is Win32Exception or ArgumentException)
        {
            MessageBox.Show(this, "ログイン情報を保存できませんでした。Windows 資格情報マネージャーを確認してください。",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        id.Clear();
        password.Clear();
        base.OnFormClosed(e);
    }
}
