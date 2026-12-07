using System.Drawing.Imaging;

namespace IijmioMcp.Desktop;

internal sealed record NoticeScreen(string[] Topics, string Surface, string? Action, string Stamp)
{
    private static readonly (string Code, string Label)[] Labels =
    [
        ("mio_coupon", "mio優待券のお知らせ"),
        ("service", "サービス照会"),
        ("campaign", "キャンペーン"),
        ("notice", "お知らせ"),
        ("maintenance", "メンテナンス"),
        ("authentication", "追加認証"),
        ("confirmation", "同意・契約変更・購入などの確認")
    ];

    public string[] PublicLabels() => Labels
        .Where(item => Topics.Contains(item.Code, StringComparer.Ordinal) &&
            (item.Code != "notice" || !Topics.Any(topic => topic is "mio_coupon" or "campaign" or "service")))
        .Select(item => item.Label).ToArray();

    public string Summary()
    {
        var labels = PublicLabels();
        return labels.Length == 0 ? "内容を特定できない案内画面が表示されました。" : string.Join("、", labels) + "が表示されました。";
    }

    public string DemoClassification() =>
        Topics.Contains("confirmation") ? "requires_confirmation" :
        Topics.Contains("service") ? "service_inquiry" :
        Topics.Any(topic => topic is "mio_coupon" or "campaign" or "notice") ? "notice" : "unknown";

    public byte[] CreateImage()
    {
        // Rebuild a view from fixed labels. No browser pixels or page text enter this image.
        using var bitmap = new Bitmap(920, 450);
        using var graphics = Graphics.FromImage(bitmap);
        using var heading = new Font("Yu Gothic UI", 25, FontStyle.Bold);
        using var body = new Font("Yu Gothic UI", 20);
        graphics.Clear(Color.White);
        graphics.DrawString(Surface == "dialog" ? "IIJmio 画面の案内ダイアログ" : "IIJmio のページ", heading, Brushes.Black, 36, 28);
        graphics.DrawString(string.Join("\n", PublicLabels()), body, Brushes.Black, 36, 102);
        if (Action is "dismiss" or "open_balance")
        {
            graphics.DrawString(Action == "dismiss" ? "［閉じる・後で］" : "［データ残量照会へのリンク］",
                body, Brushes.Black, 36, 370);
        }
        using var buffer = new MemoryStream();
        bitmap.Save(buffer, ImageFormat.Png);
        return buffer.ToArray();
    }
}
