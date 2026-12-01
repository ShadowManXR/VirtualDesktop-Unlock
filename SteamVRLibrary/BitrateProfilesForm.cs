using System.Collections.Generic;
using VirtualDesktop.Unlock;

namespace SteamVRLibrary;

public sealed class BitrateProfilesForm : Form
{
    private TableLayoutPanel? root;private readonly Size baseClient;
    public BitrateProfilesForm(BitratePreferences preferences)
    {
        Text = "Bitrate profiles — Virtual Desktop Unlock";
        BackColor = Color.FromArgb(14, 20, 31); ForeColor = Color.White; Font = new Font("Segoe UI", 10);
        ClientSize = new Size(720, 560); FormBorderStyle = FormBorderStyle.FixedDialog; AutoScroll = true;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.Dpi;
        var config = preferences.Configuration.Copy();
        root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(24), ColumnCount = 2, RowCount = 15 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58)); root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        for (int i = 0; i < root.RowCount; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);
        var title = new Label { Text = "Limits by headset and codec", AutoSize = true, Font = new Font(Font.FontFamily, 17, FontStyle.Bold) };
        root.Controls.Add(title, 0, 0); root.SetColumnSpan(title, 2);
        var headsets = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right, AccessibleName = "Headset bitrate profile", DisplayMember = "Value", ValueMember = "Key", DataSource = BitrateConfiguration.Headsets.ToArray() };
        root.Controls.Add(headsets, 0, 2); root.SetColumnSpan(headsets, 2);
        var connection = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top,
            AccessibleName = "Active connection profile" };
        connection.Items.AddRange(["Wi-Fi", "Ethernet"]);
        connection.SelectedIndex = (int)config.Connection;
        root.Controls.Add(new Label { Text = "Active connection profile", Dock = DockStyle.Top, AutoSize = true }, 0, 1);
        root.Controls.Add(connection, 1, 1);
        var custom = new CheckBox { Text = "Use custom limits for this headset", AutoSize = true, Anchor = AnchorStyles.Left, AccessibleName = "Custom headset limits" };
        root.Controls.Add(custom, 0, 3); root.SetColumnSpan(custom, 2);
        NumericUpDown Limit(string name, int row)
        {
            root.Controls.Add(new Label { Text = Localizer.T(name) + " (" + Localizer.T("Mbps") + ")", Dock = DockStyle.Top, AutoSize = true, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft }, 0, row);
            var value = new NumericUpDown { Minimum = 10, Maximum = 2000, Increment = 25, ThousandsSeparator = true, Dock = DockStyle.Fill, AccessibleName = name };
            root.Controls.Add(value, 1, row); return value;
        }
        var h264 = Limit("H.264 / H.264+", 4); var hevc = Limit("H.265 / HEVC 10-bit", 5); var av1 = Limit("AV1 / AV1 10-bit", 6);
        var desktopOverride=new CheckBox {Text="Override monitor bitrate",AutoSize=true,AccessibleName="Override monitor bitrate"};
        root.Controls.Add(desktopOverride,0,7);root.SetColumnSpan(desktopOverride,2);
        var desktop=Limit("Monitor stream (total)",8);
        var desktopNote=new Label {Text="Total bitrate shared across all streamed monitors.",AutoSize=true,Dock=DockStyle.Top,ForeColor=Color.FromArgb(255,171,83)};
        root.Controls.Add(desktopNote,0,9);root.SetColumnSpan(desktopNote,2);
        var warningColor = Color.FromArgb(255, 171, 83);
        var note = new Label { Text = "Unconfigured headsets keep stock limits. The bitrate slider and automatic network limiting still apply.", Dock = DockStyle.Top, AutoSize = true, ForeColor = warningColor };
        root.Controls.Add(note, 0, 10); root.SetColumnSpan(note, 2);
        var quest3 = BitrateConfiguration.CreateQuest3Profile();
        var clientNote = new Label
        {
            Text = "With custom limits enabled, the client still displays the stock bitrate. The actual stream bitrate can be higher.",
            Dock = DockStyle.Top, AutoSize = true, ForeColor = warningColor
        };
        root.Controls.Add(clientNote, 0, 11); root.SetColumnSpan(clientNote, 2);
        var recommendation = new Label
        {
            Text = Localizer.T("Recommended for Quest 3: H.264 {0} Mbps, H.265 {1} Mbps, AV1 {2} Mbps.",
                quest3.H264Mbps, quest3.HevcMbps, quest3.Av1Mbps),
            Dock = DockStyle.Top, AutoSize = true, ForeColor = Color.FromArgb(123, 220, 136)
        };
        root.Controls.Add(recommendation, 0, 12); root.SetColumnSpan(recommendation, 2);
        int previous = -1; bool loading = false;
        void Commit()
        {
            if (previous < 0) return;
            if (custom.Checked) config.Profiles[previous] = new BitrateProfile((int)h264.Value, (int)hevc.Value, (int)av1.Value, desktopOverride.Checked?(int)desktop.Value:0);
            else config.Profiles.Remove(previous);
        }
        void LoadHeadset()
        {
            if (loading || connection.SelectedIndex < 0 || headsets.SelectedItem is not KeyValuePair<int, string> selected) return;
            Commit();
            config.Connection = (BitrateConnection)connection.SelectedIndex;
            previous = selected.Key;
            loading = true;
            var exists = config.Profiles.TryGetValue(previous, out var p);
            p ??= previous == BitrateConfiguration.Quest3 ? quest3 : new BitrateProfile(1000, 300, 250);
            custom.Checked = exists; h264.Value = p.H264Mbps; hevc.Value = p.HevcMbps; av1.Value = p.Av1Mbps;
            desktopOverride.Checked=p.DesktopMbps!=0;desktop.Value=p.DesktopMbps!=0?p.DesktopMbps:BitrateConfiguration.DefaultDesktopMbps;
            desktopOverride.Enabled=exists;desktop.Enabled=exists && desktopOverride.Checked;
            h264.Enabled = hevc.Enabled = av1.Enabled = exists; loading = false;
        }
        custom.CheckedChanged += (_, _) => { if (!loading) {h264.Enabled = hevc.Enabled = av1.Enabled = custom.Checked;desktopOverride.Enabled=custom.Checked;desktop.Enabled=custom.Checked && desktopOverride.Checked;} };
        desktopOverride.CheckedChanged+=(_,_)=>{if(!loading)desktop.Enabled=custom.Checked && desktopOverride.Checked;};
        headsets.SelectedIndexChanged += (_, _) => LoadHeadset();
        connection.SelectedIndexChanged += (_, _) => LoadHeadset();
        headsets.BindingContext = new BindingContext();
        headsets.SelectedValue = BitrateConfiguration.Quest3; LoadHeadset();
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Dock = DockStyle.Top, AutoSize = true };
        var limits = new Button { Dock = DockStyle.Top, AutoSize = true, FlatStyle = FlatStyle.Flat, AccessibleName = "Toggle bitrate limits" };
        void RefreshLimits(object? sender, EventArgs e)
        {
            config.Enabled = preferences.Configuration.Enabled;
            Localizer.SetText(limits, config.Enabled ? "Restore bitrate limits" : "Remove bitrate limits");
            limits.BackColor = config.Enabled ? Color.FromArgb(108, 218, 188) : Color.FromArgb(35, 47, 64);
            limits.ForeColor = config.Enabled ? BackColor : Color.White;
        }
        limits.Click += (_, _) =>
        {
            try { preferences.Toggle(); }
            catch (Exception e) { LocalizedMessageBox.Show(this, e, "Could not change bitrate limits", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        preferences.Changed += RefreshLimits;
        Disposed += (_, _) => preferences.Changed -= RefreshLimits;
        RefreshLimits(null, EventArgs.Empty);
        root.Controls.Add(limits, 0, 13); root.SetColumnSpan(limits, 2);
        var save = new Button { Text = "Save profiles", Dock = DockStyle.Top, AutoSize = true, BackColor = Color.FromArgb(108, 218, 188), ForeColor = BackColor, FlatStyle = FlatStyle.Flat, AccessibleName = "Save bitrate profiles" };
        save.Click += (_, _) =>
        {
            try { Commit(); preferences.Save(config); DialogResult = DialogResult.OK; Close(); }
            catch (Exception e) { LocalizedMessageBox.Show(this, e, "Could not save bitrate profiles", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        root.Controls.Add(cancel, 0, 14); root.Controls.Add(save, 1, 14);
        AcceptButton = save; CancelButton = cancel;
        Localizer.Apply(this);
        baseClient = ClientSize;
        Shown += (_, _) => ReconcileLayout();
    }
    // Drops stale TableLayoutPanel per-control measurements: a Dock round-trip
    // (None -> saved) is visually a no-op but forces the grid to re-measure
    // rows with the scaled fonts. Needed after DPI transitions and on first
    // show when the process started on a high-DPI screen.
    void ReconcileLayout()
    {
        if (IsDisposed || !IsHandleCreated) return;
        var grids = new System.Collections.Generic.List<TableLayoutPanel>();
        void Walk(Control x)
        {
            if (x is TableLayoutPanel t) grids.Add(t);
            foreach (Control ch in x.Controls) Walk(ch);
        }
        Walk(this);
        foreach (var tlp in grids)
        {
            tlp.SuspendLayout();
            foreach (Control c in tlp.Controls)
            {
                // NOTE: assigning the same Dock value is a no-op in WinForms,
                // so round-trip through the OPPOSITE value to guarantee a
                // genuine change (only genuine Dock changes drop the stale
                // per-control measurements). Visually a no-op.
                var d = c.Dock;
                var a = c.Anchor;
                c.Dock = d == DockStyle.None ? DockStyle.Fill : DockStyle.None;
                c.Dock = d;
                c.Anchor = a;
            }
            tlp.ResumeLayout(true);
        }
        FitContent();
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        // Base first: scale fonts/bounds. The TableLayoutPanel rows go stale
        // across the transition (children keep their old Y positions while
        // fonts grow -> overlapping rows). Reconcile once processed.
        base.OnDpiChanged(e);
        BeginInvoke(new Action(() =>
        {
            if (IsDisposed) return;
            ReconcileLayout();
        }));
    }
    void FitContent()
    {
        if (root is null || !IsHandleCreated) return;
        var area = Screen.FromHandle(Handle).WorkingArea;
        int maxW = (int)(area.Width * 0.94), maxH = (int)(area.Height * 0.92);
        var pref = root.GetPreferredSize(new Size(Math.Max(ClientSize.Width, baseClient.Width), 0));
        int w = Math.Min(Math.Max(pref.Width, baseClient.Width), maxW);
        ClientSize = new Size(w, ClientSize.Height);
        int avail = Math.Max(200, ClientSize.Width - root.Padding.Horizontal);
        foreach (var lbl in root.Controls.OfType<Label>())
            lbl.MaximumSize = new Size(root.GetColumnSpan(lbl) > 1 ? avail : (int)(avail * 0.55), 0);
        var pref2 = root.GetPreferredSize(new Size(ClientSize.Width, 0));
        int h = Math.Min(Math.Max(pref2.Height, baseClient.Height), maxH);
        ClientSize = new Size(w, h);
    }
}
