namespace SteamVRLibrary;

internal sealed class ControllersForm : Form
{
    internal ControllersForm(Game game, string? directory = null, Action? register = null)
    {
        var settings = ControllerOffsets.Load(game, directory);
        Text = Localizer.T("Controllers");
        BackColor = Color.FromArgb(14, 20, 31); ForeColor = Color.White;
        Font = new Font("Segoe UI", 10); ClientSize = new Size(660, 540);
        MinimumSize = new Size(620, 560); StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.Dpi;
        RightToLeft = Localizer.IsRtl ? RightToLeft.Yes : RightToLeft.No; RightToLeftLayout = Localizer.IsRtl;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new(SizeType.Absolute, 40)); layout.RowStyles.Add(new(SizeType.Absolute, 40));
        layout.RowStyles.Add(new(SizeType.Percent, 100)); layout.RowStyles.Add(new(SizeType.Absolute, 90)); layout.RowStyles.Add(new(SizeType.Absolute, 42));
        Controls.Add(layout);
        layout.Controls.Add(new Label { Text = game.Name, Dock = DockStyle.Fill, AutoEllipsis = true, Font = new Font(Font, FontStyle.Bold) });
        var enabled = new CheckBox { Text = Localizer.T("Enable controller offsets"), Checked = settings.Enabled, Dock = DockStyle.Fill };
        layout.Controls.Add(enabled);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 3, RowCount = 8 };
        grid.RowStyles.Add(new(SizeType.Absolute, 28));
        for (int i = 0; i < 6; i++) grid.RowStyles.Add(new(SizeType.Absolute, 34));
        grid.RowStyles.Add(new(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new(SizeType.Percent, 44)); grid.ColumnStyles.Add(new(SizeType.Percent, 28)); grid.ColumnStyles.Add(new(SizeType.Percent, 28));
        grid.Controls.Add(new Label { Text = Localizer.T("Left controller"), AutoSize = true }, 1, 0);
        grid.Controls.Add(new Label { Text = Localizer.T("Right controller"), AutoSize = true }, 2, 0);
        var fields = new NumericUpDown[2, 6];
        string[] labels = ["X (m)", "Y (m)", "Z (m)", "Pitch (°)", "Yaw (°)", "Roll (°)"];
        for (int i = 0; i < 6; i++)
        {
            grid.Controls.Add(new Label { Text = labels[i], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, i + 1);
            for (int hand = 0; hand < 2; hand++)
            {
                var offset = (hand == 0 ? settings.Left : settings.Right) ?? new();
                var field = new NumericUpDown { Minimum = i < 3 ? -1 : -180, Maximum = i < 3 ? 1 : 180,
                    DecimalPlaces = i < 3 ? 3 : 1, Increment = i < 3 ? 0.005m : 1m,
                    Value = (decimal)offset.Values[i], Dock = DockStyle.Fill, AccessibleName = (hand == 0 ? "Left " : "Right ") + labels[i] };
                grid.Controls.Add(field, hand + 1, i + 1); fields[hand, i] = field;
            }
        }
        grid.Enabled = enabled.Checked; enabled.CheckedChanged += (_, _) => grid.Enabled = enabled.Checked;
        layout.Controls.Add(grid);
        layout.Controls.Add(new Label { Text = Localizer.T("Experimental: SteamVR and VDXR via Streamer integration. Update the integration and restart Streamer after upgrading. Axes: +X right, +Y up, -Z forward. Save before launching the game."), Dock = DockStyle.Fill, ForeColor = Color.Orange });
        var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var save = new Button { Text = Localizer.T("Save preset"), AutoSize = true, Height = 34 };
        var cancel = new Button { Text = Localizer.T("Cancel"), AutoSize = true, Height = 34, DialogResult = DialogResult.Cancel };
        var reset = new Button { Text = Localizer.T("Reset offsets"), AutoSize = true, Height = 34 };
        reset.Click += (_, _) => { foreach (var field in fields) field.Value = 0; };
        save.Click += (_, _) =>
        {
            try
            {
                ControllerOffset Read(int hand) => new((float)fields[hand, 0].Value, (float)fields[hand, 1].Value, (float)fields[hand, 2].Value,
                    (float)fields[hand, 3].Value, (float)fields[hand, 4].Value, (float)fields[hand, 5].Value);
                if (enabled.Checked) register?.Invoke();
                new ControllerOffsets(enabled.Checked, Read(0), Read(1)).Save(game, directory);
                DialogResult = DialogResult.OK; Close();
            }
            catch (Exception error) { LocalizedMessageBox.Show(this, error, "Controllers", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        footer.Controls.AddRange([save, cancel, reset]); layout.Controls.Add(footer); CancelButton = cancel;
    }
}
