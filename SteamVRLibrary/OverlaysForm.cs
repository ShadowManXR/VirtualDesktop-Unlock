namespace SteamVRLibrary;

internal sealed class OverlaysForm : Form
{
    private readonly OverlayHost host;
    private OverlaySettings draft;
    private OverlayAnchor selectedAnchor;
    private readonly CheckBox enabled = new() { Name = "enableOverlays", AutoSize = true, Text = "Enable overlays" };
    private readonly ComboBox source = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox target = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly ComboBox anchor = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
    private readonly NumericUpDown captureFps = new() { Name = "captureFps", Minimum = 1, Maximum = 30, Value = 1, Dock = DockStyle.Fill };
    private readonly CheckBox lookToShow = new() { Name = "lookToShow", AccessibleName = "Only show when looking at the overlay", AutoSize = true, Dock = DockStyle.Fill };
    private readonly NumericUpDown lookAngle = new() { Name = "lookAngle", Minimum = 1, Maximum = 90, Value = 15, Dock = DockStyle.Fill };
    private readonly NumericUpDown fade = new() { Name = "fade", Minimum = 0, Maximum = 1, Value = 1, DecimalPlaces = 2, Increment = .05m, Dock = DockStyle.Fill };
    private readonly NumericUpDown[] placement = Enumerable.Range(0, 7).Select(i => new NumericUpDown { Name = "placement" + i, Dock = DockStyle.Fill, DecimalPlaces = 2, Increment = 0.01m, Minimum = -5, Maximum = 5 }).ToArray();
    private readonly Label status = new() { AutoSize = true, Dock = DockStyle.Fill, MaximumSize = new Size(600, 0) };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private readonly Button refresh = new() { Text = "Refresh sources", AutoSize = true,
        BackColor = Color.FromArgb(35, 47, 64), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
    private readonly TableLayoutPanel options;

    internal OverlaysForm(OverlayHost host)
    {
        this.host = host;
        draft = host.Settings with { };
        selectedAnchor = draft.Anchor;
        Text = Localizer.T("Overlays"); BackColor = Color.FromArgb(14, 20, 31); ForeColor = Color.White;
        Font = new Font("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(740, 790); MinimumSize = new Size(650, 720);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 4 };
        root.RowStyles.Add(new(SizeType.AutoSize)); root.RowStyles.Add(new(SizeType.AutoSize));
        root.RowStyles.Add(new(SizeType.Percent, 100)); root.RowStyles.Add(new(SizeType.AutoSize));
        enabled.Checked = host.Settings.Enabled;
        root.Controls.Add(enabled, 0, 0);
        var warning = new Label { Text = "Experimental • 64-bit OpenXR, Direct3D 11/12. First activation or a layer update requires Windows administrator approval. Restart the game after enabling overlays. Keep VD Unlock running. Hand anchors follow controllers. Window capture needs Windows 10 1903 or newer; restore minimized windows. Protected content cannot be captured. Panels are view-only.",
            ForeColor = Color.Orange, AutoSize = true, MaximumSize = new Size(680, 0), Margin = new Padding(0, 12, 0, 12) };
        root.Controls.Add(warning, 0, 1);
        options = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 2 };
        options.ColumnStyles.Add(new(SizeType.Percent, 40)); options.ColumnStyles.Add(new(SizeType.Percent, 60));
        void Row(string text, Control control)
        {
            int row = options.RowCount++;
            options.RowStyles.Add(new(SizeType.AutoSize));
            options.Controls.Add(new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 8, 8) }, 0, row);
            control.Margin = new Padding(0, 4, 0, 4); options.Controls.Add(control, 1, row);
        }
        source.Items.AddRange(new object[] { "Display", "Window", "Monitoring" });
        anchor.Items.AddRange(new object[] { "Headset", "Left hand (controller)", "Right hand (controller)", "Play area center" });
        Row("Source", source); Row("Display / window", target); Row("", refresh); Row("Anchor", anchor);
        string[] labels = [ "X offset (m, right +)", "Y offset (m, up +)", "Z offset (m, forward −)", "Pitch (°)", "Yaw (°)", "Roll (°)", "Panel width (m)" ];
        var s = host.Settings;
        captureFps.Value = s.CaptureFps; lookToShow.Checked = s.LookToShow; lookAngle.Value = s.LookAngleDegrees;
        Row("Capture rate (FPS)", captureFps);
        fade.Value = (decimal)s.Fade;
        Row("Fade (1 = fully visible)", fade);
        Row("Only show when looking", lookToShow);
        Row("Allowable deviation (°)", lookAngle);
        Row("", new Label { Text = "Uses headset direction toward the panel’s center, without eye tracking.", AutoSize = true, MaximumSize = new Size(380, 0), ForeColor = Color.LightGray });
        float[] values = [s.X, s.Y, s.Z, s.Pitch, s.Yaw, s.Roll, s.Width];
        for (int i = 0; i < placement.Length; i++)
        {
            if (i >= 3 && i <= 5) { placement[i].Minimum = -180; placement[i].Maximum = 180; placement[i].Increment = 1; }
            if (i == 6) { placement[i].Minimum = 0.1m; placement[i].Maximum = 3; }
            placement[i].Value = (decimal)values[i]; Row(labels[i], placement[i]);
        }
        source.SelectedIndexChanged += (_, _) => RefreshSources();
        refresh.Click += (_, _) => RefreshSources();
        source.SelectedIndex = (int)s.Source; anchor.SelectedIndex = (int)s.Anchor;
        anchor.SelectedIndexChanged += (_, _) =>
        {
            if (anchor.SelectedIndex < 0) return;
            SavePlacement();
            draft = draft.SelectAnchor((OverlayAnchor)anchor.SelectedIndex);
            selectedAnchor = draft.Anchor;
            float[] current = [draft.X, draft.Y, draft.Z, draft.Pitch, draft.Yaw, draft.Roll, draft.Width];
            for (int i = 0; i < placement.Length; i++) placement[i].Value = (decimal)current[i];
        };
        enabled.CheckedChanged += (_, _) => UpdateEnabled();
        lookToShow.CheckedChanged += (_, _) => UpdateEnabled();
        UpdateEnabled();
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
        scroll.Controls.Add(options);
        root.Controls.Add(scroll, 0, 2);
        status.Margin = new Padding(0, 3, 12, 3);
        status.TextAlign = ContentAlignment.MiddleLeft;
        var buttons = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, RowCount = 1, Margin = new Padding(0, 8, 0, 0) };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var done = new Button { Text = Localizer.T("Done"), AutoSize = true, DialogResult = DialogResult.Cancel,
            BackColor = Color.FromArgb(35, 47, 64), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        var apply = new Button { Text = "Apply", AutoSize = true,
            BackColor = Color.FromArgb(35, 47, 64), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
        apply.Click += (_, _) => Apply();
        buttons.Controls.Add(status, 0, 0); buttons.Controls.Add(apply, 1, 0); buttons.Controls.Add(done, 2, 0);
        buttons.SizeChanged += (_, _) => status.MaximumSize = new Size(Math.Max(120, buttons.ClientSize.Width - apply.PreferredSize.Width - done.PreferredSize.Width - 30), 0);
        root.Controls.Add(buttons, 0, 3);
        Controls.Add(root); CancelButton = done; AcceptButton = apply;
        timer.Tick += (_, _) => UpdateStatus(); timer.Start(); UpdateStatus();
    }

    private void RefreshSources()
    {
        object? previous = target.SelectedItem;
        target.Items.Clear();
        bool display = source.SelectedIndex == 0;
        if (display)
        {
            target.Items.AddRange(Screen.AllScreens.Select(s => (object)s.DeviceName).ToArray());
            target.SelectedItem = previous as string ?? host.Settings.Display;
        }
        else if (source.SelectedIndex == 1)
        {
            var windows = OverlayCapture.Windows(); target.Items.AddRange(windows);
            var old = previous as OverlayWindow;
            target.SelectedItem = windows.FirstOrDefault(w => w.Handle == (old?.Handle ?? (nint)host.Settings.Window) && w.Process == (old?.Process ?? host.Settings.WindowProcess));
        }
        if (target.SelectedIndex < 0 && target.Items.Count > 0) target.SelectedIndex = 0;
        UpdateEnabled();
    }

    private void UpdateEnabled()
    {
        source.Enabled = anchor.Enabled = enabled.Checked;
        captureFps.Enabled = lookToShow.Enabled = enabled.Checked;
        fade.Enabled = enabled.Checked;
        lookAngle.Enabled = enabled.Checked && lookToShow.Checked;
        target.Enabled = refresh.Enabled = enabled.Checked && source.SelectedIndex != 2;
        foreach (var input in placement) input.Enabled = enabled.Checked;
    }

    private void Apply()
    {
        try
        {
            if (enabled.Checked && source.SelectedIndex != 2 && target.SelectedItem == null) throw new InvalidOperationException("Select an available display or window.");
            var window = target.SelectedItem as OverlayWindow;
            SavePlacement();
            host.Apply(draft with
            {
                Enabled = enabled.Checked, Source = (OverlaySource)source.SelectedIndex,
                Display = target.SelectedItem as string ?? host.Settings.Display,
                Window = window?.Handle.ToInt64() ?? host.Settings.Window, WindowProcess = window?.Process ?? host.Settings.WindowProcess,
                Anchor = (OverlayAnchor)anchor.SelectedIndex,
                CaptureFps = (int)captureFps.Value, Fade = (float)fade.Value, LookToShow = lookToShow.Checked, LookAngleDegrees = (int)lookAngle.Value,
                X = (float)placement[0].Value, Y = (float)placement[1].Value, Z = (float)placement[2].Value,
                Pitch = (float)placement[3].Value, Yaw = (float)placement[4].Value, Roll = (float)placement[5].Value, Width = (float)placement[6].Value
            });
            UpdateStatus();
        }
        catch (Exception e) { AppLog.Current.Error("Could not apply overlays", e); MessageBox.Show(this, e.Message, "Overlays", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void SavePlacement()
    {
        var value = new OverlayPlacement((float)placement[0].Value, (float)placement[1].Value, (float)placement[2].Value,
            (float)placement[3].Value, (float)placement[4].Value, (float)placement[5].Value, (float)placement[6].Value);
        draft = draft.StorePlacement(selectedAnchor, value) with { X = value.X, Y = value.Y, Z = value.Z,
            Pitch = value.Pitch, Yaw = value.Yaw, Roll = value.Roll, Width = value.Width };
    }

    private void UpdateStatus()
    {
        string runtime = host.RuntimeStatus();
        status.Text = string.IsNullOrWhiteSpace(host.CaptureStatus) || runtime == host.CaptureStatus
            ? runtime : runtime + Environment.NewLine + host.CaptureStatus;
    }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (StartPosition == FormStartPosition.Manual) return;
        var area = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
        Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
        Location = new Point(Math.Clamp(Left, area.Left, area.Right - Width), Math.Clamp(Top, area.Top, area.Bottom - Height));
    }
    protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }
}
