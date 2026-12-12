// Windows interface responsibilities for urgent alert form.
using ConnectionWatcher.App.Localization;
using ConnectionWatcher.Core.Models;

namespace ConnectionWatcher.App.UI;

/// <summary>
/// Display a matched urgent connection alert and retain the user's
/// dismissal choice.
/// </summary>
public sealed class UrgentAlertForm : Form
{
    private readonly Label _rulesValue = NewValueLabel();
    private readonly Label _remoteValue = NewValueLabel();
    private readonly Label _localValue = NewValueLabel();
    private readonly Label _programValue = NewValueLabel();
    private readonly Label _firstValue = NewValueLabel();
    private readonly Label _latestValue = NewValueLabel();
    private readonly Label _countValue = NewValueLabel();
    private readonly Label _notice = new();
    private readonly Dictionary<string, Label> _labels = [];
    private readonly HashSet<Guid> _ruleIds = [];
    private DateTimeOffset _firstSeen;
    private int _count;

    /// <summary>
    /// Initialize urgent alert form.
    /// </summary>
    public UrgentAlertForm(ConnectionEvent firstEvent)
    {
        Icon = AppIconProvider.Load();
        BuildInterface();
        AddEvent(firstEvent);
        ApplyLanguage();
        UiFont.Apply(this);
    }

    public event EventHandler? ViewDetailsRequested;

    public IReadOnlyCollection<Guid> RuleIds => _ruleIds;

    /// <summary>
    /// Add event.
    /// </summary>
    public void AddEvent(ConnectionEvent connectionEvent)
    {
        if (_count == 0)
        {
            _firstSeen = connectionEvent.DetectedAt;
        }

        _count++;
        foreach (Guid id in connectionEvent.RuleIds)
        {
            _ruleIds.Add(id);
        }

        _rulesValue.Text = string.Join(" | ", connectionEvent.RuleNames);
        _remoteValue.Text = (
            $"{connectionEvent.RemoteAddress}" + ":" + $"{connectionEvent.RemotePort}"
        );
        _localValue.Text = (
            $"{connectionEvent.LocalAddress}" + ":" + $"{connectionEvent.LocalPort}"
        );
        _programValue.Text = (
            $"{connectionEvent.ProcessName}" + " (PID " + $"{connectionEvent.ProcessId}" + ")"
        );
        _firstValue.Text = _firstSeen.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");
        _latestValue.Text = connectionEvent.DetectedAt.LocalDateTime.ToString(
            "yyyy-MM-dd HH:mm:ss"
        );
        _countValue.Text = $"{_count} {UiText.Get("Times")}";
    }

    /// <summary>
    /// New value label.
    /// </summary>
    private static Label NewValueLabel()
    {
        return new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            MaximumSize = new Size(390, 0),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
        };
    }

    /// <summary>
    /// Build interface.
    /// </summary>
    private void BuildInterface()
    {
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        TopMost = true;
        ShowInTaskbar = false;
        MinimumSize = new Size(560, 440);
        ClientSize = new Size(600, 480);
        Font = new Font("Segoe UI", 9.5F);
        AutoScaleMode = AutoScaleMode.Dpi;
        SizeGripStyle = SizeGripStyle.Show;

        TableLayoutPanel layout = new()
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18),
            ColumnCount = 2,
            RowCount = 9,
            AutoScroll = true,
            GrowStyle = TableLayoutPanelGrowStyle.FixedSize,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < 8; row++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        Label heading = new()
        {
            Name = "Heading",
            AutoSize = true,
            Font = new Font("Segoe UI", 14F, FontStyle.Bold),
            ForeColor = Color.Firebrick,
            Margin = new Padding(0, 0, 0, 14),
        };
        layout.Controls.Add(heading, 0, 0);
        layout.SetColumnSpan(heading, 2);

        AddRow(layout, "RulesLabel", _rulesValue, 1);
        AddRow(layout, "RemoteLabel", _remoteValue, 2);
        AddRow(layout, "LocalLabel", _localValue, 3);
        AddRow(layout, "ProgramLabel", _programValue, 4);
        AddRow(layout, "FirstLabel", _firstValue, 5);
        AddRow(layout, "LatestLabel", _latestValue, 6);
        AddRow(layout, "CountLabel", _countValue, 7);

        TableLayoutPanel footer = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            AutoSize = true,
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _notice.AutoSize = false;
        _notice.Name = "Notice";
        _notice.Dock = DockStyle.Fill;
        _notice.MinimumSize = new Size(0, 44);
        _notice.ForeColor = Color.Firebrick;
        FlowLayoutPanel buttons = new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            WrapContents = true,
            Margin = new Padding(0, 14, 0, 0),
        };
        Button details = new()
        {
            Name = "DetailsButton",
            AutoSize = true,
            MinimumSize = new Size(110, 34),
        };
        Button close = new()
        {
            Name = "CloseButton",
            AutoSize = true,
            MinimumSize = new Size(90, 34),
        };
        details.Click +=
            // Handle the event by calling .invoke.
            (_, _) => ViewDetailsRequested?.Invoke(this, EventArgs.Empty);
        close.Click +=
            // Close this dialog through its ordinary window lifecycle.
            (_, _) => Close();
        buttons.Controls.AddRange([details, close]);
        footer.Controls.Add(_notice, 0, 0);
        footer.Controls.Add(buttons, 0, 1);
        layout.Controls.Add(footer, 0, 8);
        layout.SetColumnSpan(footer, 2);

        Controls.Add(layout);
        Shown +=
            // Handle the event by calling position at bottom right.
            (_, _) => PositionAtBottomRight();
    }

    /// <summary>
    /// Add row.
    /// </summary>
    private void AddRow(TableLayoutPanel layout, string name, Label value, int row)
    {
        Label label = new() { AutoSize = true, Margin = new Padding(0, 6, 8, 6) };
        _labels[name] = label;
        value.Margin = new Padding(0, 6, 0, 6);
        layout.Controls.Add(label, 0, row);
        layout.Controls.Add(value, 1, row);
    }

    /// <summary>
    /// Apply language.
    /// </summary>
    private void ApplyLanguage()
    {
        Text = UiText.Get("UrgentTitle");
        Controls.Find("Heading", true).Single().Text = UiText.Get("UrgentTitle");
        _labels["RulesLabel"].Text = UiText.Get("MatchedRules");
        _labels["RemoteLabel"].Text = UiText.Get("RemoteEndpoint");
        _labels["LocalLabel"].Text = UiText.Get("LocalEndpoint");
        _labels["ProgramLabel"].Text = UiText.Get("Program");
        _labels["FirstLabel"].Text = UiText.Get("FirstSeen");
        _labels["LatestLabel"].Text = UiText.Get("LatestSeen");
        _labels["CountLabel"].Text = UiText.Get("Occurrences");
        _notice.Text = UiText.Get("NotMalwareVerdict");
        Controls.Find("DetailsButton", true).Single().Text = UiText.Get("ViewDetails");
        Controls.Find("CloseButton", true).Single().Text = UiText.Get("Close");
        _countValue.Text = $"{_count} {UiText.Get("Times")}";
    }

    /// <summary>
    /// Position at bottom right.
    /// </summary>
    private void PositionAtBottomRight()
    {
        Rectangle area = Screen.FromControl(this).WorkingArea;
        Location = new Point(area.Right - Width - 16, area.Bottom - Height - 16);
    }
}
