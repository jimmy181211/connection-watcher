// Windows interface responsibilities for startup splash form.
using ConnectionWatcher.App.Localization;

namespace ConnectionWatcher.App.UI;

/// <summary>
/// Present localized startup status while initialization is
/// underway.
/// </summary>
public sealed class StartupSplashForm : Form
{
    private readonly IReadOnlyList<string> _messages;
    private readonly Label _message = new()
    {
        Name = "StartupMessage",
        AutoSize = false,
        TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Color.FromArgb(74, 85, 104),
        Dock = DockStyle.Fill,
    };
    private readonly System.Windows.Forms.Timer _messageTimer = new() { Interval = 2300 };
    private int _messageIndex;
    private readonly Icon _icon;
    private readonly Bitmap _iconBitmap;

    /// <summary>
    /// Initialize startup splash form.
    /// </summary>
    public StartupSplashForm(StartupPresentation presentation, string language)
    {
        _messages = presentation.Messages;
        _icon = AppIconProvider.Load();
        using Icon largeIcon = new(_icon, 72, 72);
        _iconBitmap = largeIcon.ToBitmap();

        Name = "StartupSplashForm";
        Text = "SocketSight";
        Icon = _icon;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        ClientSize = new Size(540, 250);
        BackColor = Color.FromArgb(247, 249, 252);
        Padding = new Padding(1);
        Font = new Font(FontFamily(language), 9F, FontStyle.Regular);

        Panel border = new()
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(210, 220, 232),
            Padding = new Padding(1),
        };
        Panel surface = new()
        {
            Dock = DockStyle.Fill,
            BackColor = BackColor,
            Padding = new Padding(44, 20, 44, 20),
        };
        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            BackColor = BackColor,
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 39));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 9));

        PictureBox logo = new()
        {
            Name = "StartupLogo",
            Image = _iconBitmap,
            SizeMode = PictureBoxSizeMode.CenterImage,
            Dock = DockStyle.Fill,
        };
        Label brand = new()
        {
            Name = "StartupBrand",
            Text = "SocketSight",
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(17, 43, 73),
            Font = new Font(FontFamily(language), 22F, FontStyle.Bold),
        };
        Label tagline = new()
        {
            Name = "StartupTagline",
            Text = presentation.Tagline,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(45, 111, 157),
            Font = new Font(FontFamily(language), 10.5F, FontStyle.Regular),
        };
        _message.Font = new Font(FontFamily(language), 10F, FontStyle.Regular);
        _message.Text = _messages.FirstOrDefault() ?? string.Empty;
        ProgressBar progress = new()
        {
            Name = "StartupProgress",
            Anchor = AnchorStyles.Left | AnchorStyles.Right,
            Height = 7,
            Margin = new Padding(42, 1, 42, 1),
            Style = ProgressBarStyle.Marquee,
            MarqueeAnimationSpeed = 28,
        };

        layout.Controls.Add(logo, 0, 0);
        layout.Controls.Add(brand, 0, 1);
        layout.Controls.Add(tagline, 0, 2);
        layout.Controls.Add(_message, 0, 3);
        layout.Controls.Add(progress, 0, 4);
        surface.Controls.Add(layout);
        border.Controls.Add(surface);
        Controls.Add(border);

        _messageTimer.Tick +=
            // Handle the event by calling show next message.
            (_, _) => ShowNextMessage();
        _messageTimer.Start();
    }

    /// <summary>
    /// Font family.
    /// </summary>
    private static string FontFamily(string language) =>
        language.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? "Microsoft YaHei UI"
            : "Segoe UI";

    /// <summary>
    /// Show next message.
    /// </summary>
    private void ShowNextMessage()
    {
        if (_messages.Count == 0)
        {
            return;
        }

        _messageIndex = (_messageIndex + 1) % _messages.Count;
        _message.Text = _messages[_messageIndex];
    }

    /// <summary>
    /// Release the resources owned by this instance.
    /// </summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _messageTimer.Stop();
            _messageTimer.Dispose();
            _iconBitmap.Dispose();
            _icon.Dispose();
        }

        base.Dispose(disposing);
    }
}
