using System.Diagnostics;
using VirtualDesktop.Unlock;

namespace SteamVRLibrary;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error) AppLog.Current.Error("Unhandled exception", error);
        };
        if (args.SequenceEqual(new[] { "--restart-streamer" })) return StreamerControl.RestartInstalledStreamer();
        ApplicationConfiguration.Initialize();
        if (args.Contains("--self-test")) return SelfTests.Run();
        Application.ThreadException += (_, e) =>
        {
            AppLog.Current.Error("Unhandled desktop UI exception", e.Exception);
            if (!SystemInformation.UserInteractive) return;
            using var dialog = new ThreadExceptionDialog(e.Exception);
            if (dialog.ShowDialog() == DialogResult.Abort) Application.Exit();
        };
        AppLog.Current.Info("Starting VD Unlock " + Application.ProductVersion);
        Localizer.Initialize();
        using var mutex = new Mutex(true, SingleInstance.MutexName, out var first);
        if (!first)
        {
            if (!SingleInstance.ActivateExisting())
            {
                AppLog.Current.Warning("Could not activate the running VD Unlock window.");
                LocalizedMessageBox.Show("The existing library window did not respond. Close that instance in Task Manager and try again.", "Virtual Desktop Unlock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return 0;
        }
        using var mainForm = new LibraryForm();
        StartupLog("Form constructed on desktop " + NativeWindowActivation.DesktopName);
        // Ensure activation requests can be marshalled to the UI thread before the message loop starts.
        _ = mainForm.Handle;
        StartupLog("Form handle created");
        using var activation = new SingleInstance(mainForm);
        StartupLog("Activation listener started");
        EventHandler? showOnIdle = null;
        showOnIdle = (_, _) =>
        {
            Application.Idle -= showOnIdle;
            mainForm.RestoreAndActivate();
            StartupLog($"Restored: visible={mainForm.Visible}; bounds={mainForm.Bounds}; state={mainForm.WindowState}");
        };
        Application.Idle += showOnIdle;
        mainForm.Shown += (_, _) => StartupLog($"Shown: visible={mainForm.Visible}; bounds={mainForm.Bounds}");
        StartupLog("Starting message loop");
        Application.Run(mainForm);
        StartupLog("Message loop exited");
        return 0;
    }

    private static void StartupLog(string text)
    {
        AppLog.Current.Info(text);
        try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "startup.log"), $"{DateTimeOffset.Now:O} [{Environment.ProcessId}] {text}{Environment.NewLine}"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

public sealed class LibraryForm : Form
{
    private static readonly Color Background = Color.FromArgb(14, 20, 31);
    private static readonly Color Card = Color.FromArgb(23, 32, 47);
    private static readonly Color Muted = Color.FromArgb(159, 176, 199);
    private static readonly Color Accent = Color.FromArgb(108, 218, 188);
    private readonly bool preview;
    private readonly TraySettings traySettings;
    private readonly BitratePreferences bitratePreferences;
    private readonly Button bitrateProfiles = MakeButton("Bitrate profiles…");
    private readonly Button monitoringButton = MakeButton("Monitoring");
    private readonly Button overlaysButton = MakeButton("Overlays");
    private OverlayHost? overlayHost;
    private readonly MonitoringHistory monitoringHistory = new();
    private MonitoringForm? monitoringWindow;
    private readonly Button launchPresets = MakeButton("Launch Preset");
    private readonly LaunchPresetStore launchPresetStore;
    private readonly Label bitrateStatus = TextLabel("Stock bitrate limits", Muted, 9);
    private readonly NotifyIcon trayIcon = new();
    private readonly StatusIcons statusIcons = new();
    internal ConnectionIcon CurrentIconState { get; private set; } = ConnectionIcon.Unloaded;
    private readonly ContextMenuStrip trayMenu = new();
    private bool exiting;
    private readonly LibraryStore store;
    private readonly SharedOverrides sharedOverrides;
    private readonly CustomGames customGames;
    private readonly Button addProgram = MakeButton("Add VR program");
    private readonly Button deleteProgram = MakeButton("Delete");
    private readonly ListView steam = MakeList();
    private readonly ListView vr = MakeList();
    private readonly TextBox search = new() { PlaceholderText = "games or Steam app ID…", BorderStyle = BorderStyle.None, Dock = DockStyle.Fill };
    private readonly Label steamCount = TextLabel("Loading installed games…", Muted, 9);
    private readonly Label vrCount = TextLabel("Saved on this PC", Muted, 9);
    private readonly Label status = TextLabel("Loading…", Muted, 9);
    private readonly Label connectionStatus = TextLabel("", Accent, 10);
    private readonly LinkLabel restart = new() { Text = "Restart Streamer and reconnect to apply custom additions", Dock = DockStyle.Top, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, LinkColor = Accent, ActiveLinkColor = Color.White, VisitedLinkColor = Accent, Visible = false, AccessibleName = "Restart Streamer" };
    private readonly LinkLabel installIntegration = new()
    {
        Dock = DockStyle.Top, AutoSize = true, Visible = false, AccessibleName = "Install Virtual Desktop integration",
        LinkColor = Color.FromArgb(255, 171, 83), VisitedLinkColor = Color.FromArgb(255, 171, 83), ActiveLinkColor = Color.White
    };
    private readonly IStreamerControl streamerControl;
    private readonly FoveaSizePreferences foveaPreferences;
    private readonly System.Windows.Forms.Timer restartTimer = new() { Interval = 3000 };
    private uint[]? syncedIds;
    private readonly Button add = MakeButton("Add to VR  →", primary: true);
    private readonly Button remove = MakeButton("←  Remove");
    private readonly Button refresh = MakeButton("Refresh");
    private readonly Button details = MakeButton("Scan details");
    private readonly Button controllers = MakeButton("Controllers");
    private readonly Button remapButtons = MakeButton("Remap Buttons");
    private readonly ToolTip tip = new() { AutoPopDelay = 10000 };
    private ColumnStyle transferColumn = null!;
    private ScanResult scan = new([], [], []);
    private LibraryState state = new();
    private bool updating;
    private bool ready;
    private bool busy;

    public LibraryForm(bool preview = false, string? libraryPath = null, IStreamerControl? streamerControl = null, TraySettings? traySettings = null, BitratePreferences? bitrateSettings = null)
    {
        this.preview = preview;
        this.streamerControl = streamerControl ?? new StreamerControl();
        store = new LibraryStore(libraryPath ?? (File.Exists(Path.Combine(AppContext.BaseDirectory, "installed.txt"))
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Virtual Desktop Unlock", "library.json")
            : Path.Combine(AppContext.BaseDirectory, "Data", "library.json")));
        customGames = new CustomGames(preview || libraryPath != null
            ? Path.Combine(Path.GetDirectoryName(store.Path)!, "CustomGames.xml") : CustomGameCatalog.DefaultPath);
        foveaPreferences = new FoveaSizePreferences(preview || libraryPath != null
            ? Path.Combine(Path.GetDirectoryName(store.Path)!, "FoveaSize.txt") : FoveaSizePreferences.DefaultPath);
        launchPresetStore = new LaunchPresetStore(preview || libraryPath != null
            ? Path.Combine(Path.GetDirectoryName(store.Path)!, "LaunchPresets.xml") : VirtualDesktop.Unlock.LaunchPresetConfiguration.DefaultPath);
        this.traySettings = traySettings ?? new TraySettings(preview || libraryPath != null
            ? Path.Combine(Path.GetDirectoryName(store.Path)!, "Settings.json") : TraySettings.DefaultPath);
        bitratePreferences = bitrateSettings ?? new BitratePreferences(preview || libraryPath != null
            ? Path.Combine(Path.GetDirectoryName(store.Path)!, "BitrateOverrides.xml") : VirtualDesktop.Unlock.BitrateConfiguration.DefaultPath);
        bitratePreferences.Changed += BitrateChanged;
        monitoringHistory.CollectionChanged += FeatureStateChanged;
        Localizer.Changed += LanguageChanged;
        sharedOverrides = new SharedOverrides(preview || libraryPath != null
            ? Path.Combine(Path.GetDirectoryName(store.Path)!, "GameOverrides.xml") : SharedOverrides.DefaultPath);
        Text = "Virtual Desktop Unlock — v" + Application.ProductVersion.Split('+')[0];
        Icon = statusIcons[ConnectionIcon.Unloaded];
        trayIcon.Icon = Icon;
        trayIcon.Text = "Virtual Desktop Unlock";
        trayMenu.Items.Add("Open", null, (_, _) => RestoreAndActivate());
        trayMenu.Items.Add("Monitoring", null, (_, _) => OpenMonitoring());
        trayMenu.Items.Add("Settings", null, (_, _) => OpenSettings());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("Exit", null, (_, _) => ExitApplication());
        trayIcon.ContextMenuStrip = trayMenu;
        trayIcon.DoubleClick += (_, _) => RestoreAndActivate();
        this.traySettings.Changed += TraySettingChanged;
        trayIcon.Visible = !preview && this.traySettings.Enabled;
        BackColor = Background;
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10);
        ClientSize = new Size(1160, 754);
        MinimumSize = new Size(990, 664);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(28, 22, 28, 18), ColumnCount = 1, RowCount = 10, BackColor = Background, AutoSize = false };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        var titleRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        titleRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var title = new LinkLabel
        {
            Text = "Virtual Desktop Unlock", LinkColor = Color.White, ActiveLinkColor = Accent,
            VisitedLinkColor = Color.White, LinkBehavior = LinkBehavior.NeverUnderline,
            Font = new Font("Segoe UI", 24, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft,
            AccessibleName = "About Virtual Desktop Unlock", Cursor = Cursors.Hand
        };
        title.LinkClicked += (_, _) =>
        {
            using var about = new AboutForm { Icon = Icon };
            about.ShowDialog(this);
            search.Focus();
        };
        title.AutoSize = true;
        title.AutoEllipsis = true;
        title.Dock = DockStyle.Fill;
        title.Margin = new Padding(0, 0, 10, 0);
        title.MinimumSize = new Size(200, 44);
        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        heading.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        heading.Controls.Add(title, 0, 0);
        var settings = MakeButton("⚙");
        settings.AutoSize = true;
        settings.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        settings.MinimumSize = new Size(40, 40);
        settings.Margin = new Padding(0, 0, 0, 0);
        settings.Font = new Font("Segoe UI Symbol", 21);
        settings.AccessibleName = "Settings";
        Localizer.SetToolTip(tip, settings, "Settings");
        settings.Click += (_, _) => OpenSettings();
        heading.Controls.Add(settings, 1, 0);
        titleRow.Controls.Add(heading, 0, 0);
        bitrateProfiles.Dock = monitoringButton.Dock = overlaysButton.Dock = DockStyle.Fill;
        foreach(var button in new[]{bitrateProfiles,monitoringButton,overlaysButton}) { button.AutoSize = true; button.AutoSizeMode = AutoSizeMode.GrowAndShrink; button.Padding = new Padding(8,0,8,0); }
        bitrateProfiles.Margin = monitoringButton.Margin = overlaysButton.Margin = new Padding(8, 3, 0, 8);
        titleRow.Controls.Add(overlaysButton, 1, 0);
        titleRow.Controls.Add(bitrateProfiles, 2, 0);
        titleRow.Controls.Add(monitoringButton, 3, 0);
        overlaysButton.Click += (_, _) =>
        {
            if (preview) return;
            try
            {
                using var dialog = new OverlaysForm(EnsureOverlayHost()) { Icon = Icon };
                dialog.ShowDialog(this);
            }
            catch (Exception e) { AppLog.Current.Error("Could not open overlays", e); LocalizedMessageBox.Show(this, e, "Overlays", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        monitoringButton.Click += (_, _) => OpenMonitoring();
        root.Controls.Add(titleRow, 0, 0);
        root.Controls.Add(TextLabel("Choose the games you want to play in VR.", Muted, 11), 0, 1);

        connectionStatus.Padding = new Padding(14, 0, 8, 0);
        connectionStatus.Margin = new Padding(0, 5, 0, 7);
        connectionStatus.AccessibleName = "Virtual Desktop status";
        Localizer.SetToolTip(tip, connectionStatus, "Streamer and library status. Use the restart link to apply pending changes.");
        root.Controls.Add(connectionStatus, 0, 2);
        search.BackColor = Card;
        search.ForeColor = Color.White;
        search.Font = new Font("Segoe UI", 11);
        search.Margin = new Padding(0, 4, 0, 6);
        search.AccessibleName = "Search games";
        var searchInput = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, RowCount = 1, BorderStyle = BorderStyle.FixedSingle,
            BackColor = Card, Padding = new Padding(8, 1, 8, 1), Margin = search.Margin
        };
        searchInput.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        search.Margin = Padding.Empty;
        searchInput.Controls.Add(search, 0, 0);
        var searchRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        searchRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var searchLabel = TextLabel("Search", Muted, 10);
        searchLabel.Dock = DockStyle.Fill;
        searchLabel.Margin = new Padding(0, searchInput.Margin.Top, 8, searchInput.Margin.Bottom);
        searchRow.Controls.Add(searchLabel, 0, 0);
        searchRow.Controls.Add(searchInput, 1, 0);
        root.Controls.Add(searchRow, 0, 3);

        var lists = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
        lists.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        lists.ColumnStyles.Add(transferColumn = new ColumnStyle(SizeType.Absolute, 154));
        lists.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var steamCard = (TableLayoutPanel)MakeCard("Steam games", "Not in your VR library", steamCount, steam);
        var customActions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty, Padding = new Padding(0, 12, 0, 0) };
        addProgram.AutoSize = deleteProgram.AutoSize = true;
        addProgram.Margin = new Padding(0, 0, 8, 0);
        deleteProgram.Margin = Padding.Empty;
        deleteProgram.Visible = false;
        customActions.Controls.AddRange([addProgram, deleteProgram]);
        lists.Controls.Add(steamCard, 0, 0);
        addProgram.Click += (_, _) =>
        {
            using var dialog = new CustomGameForm((exe, name, cover, arguments) => AddCustomProgram(exe, name, cover, arguments)) { Icon = Icon };
            dialog.ShowDialog(this);
        };
        foreach(var list in new[]{steam,vr})
        {
            var menu=new ContextMenuStrip();var edit=new ToolStripMenuItem(Localizer.T("Launch arguments…"));menu.Items.Add(edit);
            list.Disposed+=(_,_)=>menu.Dispose();
            menu.Opening+=(_,e)=>{menu.RightToLeft=Localizer.IsRtl?RightToLeft.Yes:RightToLeft.No;edit.Text=Localizer.T("Launch arguments…");e.Cancel=!ready || busy || list.SelectedItems.Count!=1 || !((Game)list.SelectedItems[0].Tag!).IsCustom;};
            edit.Click+=(_,_)=>{
                if(list.SelectedItems.Count!=1 || !((Game)list.SelectedItems[0].Tag!).IsCustom)return;
                var selected=(Game)list.SelectedItems[0].Tag!;
                var entry=customGames.Entries.Single(item=>item.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)==selected.Id);
                using var dialog=new CustomArgumentsForm(entry.Name,entry.Arguments,value=>{customGames.SetArguments(entry.Id,value);UpdateButtons();}) {Icon=Icon};
                dialog.ShowDialog(this);
            };
            list.ContextMenuStrip=menu;
        }
        deleteProgram.Click += (_, _) =>
        {
            try { DeleteCustomPrograms(); }
            catch (Exception error) { LocalizedMessageBox.Show(this, error, "Could not delete VR program", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        lists.Controls.Add(MakeCard("VD cache games", "Selected for the headset Games panel", vrCount, vr), 2, 0);
        var center = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(12, 0, 12, 0) };
        center.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        center.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        center.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        center.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        center.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        add.Dock = remove.Dock = refresh.Dock = DockStyle.Fill;
        add.Margin = new Padding(0, 0, 0, 8);
        remove.Margin = new Padding(0, 0, 0, 8);
        refresh.Margin = new Padding(0, 0, 0, 8);
        center.Controls.Add(add, 0, 1);
        center.Controls.Add(remove, 0, 2);
        center.Controls.Add(refresh, 0, 3);
        lists.Controls.Add(center, 1, 0);
        root.Controls.Add(lists, 0, 4);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 12, 0, 0), WrapContents = false, Margin = Padding.Empty };
        details.Width = 110;
        launchPresets.Width = 160;
        actions.Controls.AddRange([launchPresets, details, remapButtons, controllers]);
        controllers.Click += (_, _) =>
        {
            if (!ready || busy || vr.SelectedItems.Count != 1) return;
            try
            {
                using var dialog = new ControllersForm((Game)vr.SelectedItems[0].Tag!) { Icon = Icon };
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    Localizer.SetText(status, "Controller offsets saved. Launch the game through Virtual Desktop to apply them.");
            }
            catch (Exception error) { LocalizedMessageBox.Show(this, error, "Controllers", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        remapButtons.Click += (_, _) =>
        {
            if (!ready || busy || vr.SelectedItems.Count != 1) return;
            try
            {
                using var dialog = new ButtonRemapForm((Game)vr.SelectedItems[0].Tag!, ButtonRemapProfile.DefaultDirectory) { Icon = Icon };
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    Localizer.SetText(status, "Button remaps saved for the next launch.");
            }
            catch (Exception error)
            {
                LocalizedMessageBox.Show(this, error, "Could not open button remaps", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        launchPresets.Click += (_, _) =>
        {
            if (!ready || busy || vr.SelectedItems.Count != 1) return;
            try
            {
                var game = (Game)vr.SelectedItems[0].Tag!;
                using var dialog = new LaunchPresetsForm(game, launchPresetStore) { Icon = Icon };
                if (dialog.ShowDialog(this) == DialogResult.OK) Localizer.SetText(status, "Launch presets saved. Applied the next time each game launches from VD.");
            }
            catch (Exception e) { LocalizedMessageBox.Show(this, e, "Could not open launch presets", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        };
        bitrateProfiles.Click += (_, _) => { using var dialog = new BitrateProfilesForm(bitratePreferences); dialog.Icon = Icon; dialog.ShowDialog(this); };
        Localizer.SetToolTip(tip, bitrateProfiles, "Configure codec bitrate ceilings. Requires a compatible helper; headset behavior still needs testing.");
        var actionRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.AutoSize = true;
        actionRow.Controls.Add(customActions, 0, 0);
        actionRow.Controls.Add(actions, 1, 0);
        root.Controls.Add(actionRow, 0, 5);
        status.AutoEllipsis = true;
        root.Controls.Add(status, 0, 6);
        root.Controls.Add(restart, 0, 7);
        root.Controls.Add(bitrateStatus, 0, 8);
        Localizer.SetText(installIntegration, "Virtual Desktop integration is not installed. Click to install.");
        root.Controls.Add(installIntegration, 0, 9);
        installIntegration.LinkClicked += async (_, _) => await InstallIntegrationAsync();
        Localizer.SetToolTip(tip, restart, "Close and relaunch Streamer, then reconnect your headset. Windows may request administrator permission.");
        restart.LinkClicked += async (_, _) => await RestartStreamerAsync();
        restartTimer.Tick += (_, _) => UpdateRestartNotice();
        if (!preview) restartTimer.Start();
        steam.AccessibleName = "Installed Steam games not in your VR library";
        vr.AccessibleName = "VD cache games";
        Localizer.SetToolTip(tip, add, "Add selected games to the headset library. Restart Streamer to apply.");
        Localizer.SetToolTip(tip, remove, "Remove custom additions. Native VR games may still appear automatically.");
        search.TextChanged += (_, _) => Populate();
        steam.SelectedIndexChanged += (_, _) => SelectionChanged(steam, vr);
        vr.SelectedIndexChanged += (_, _) => SelectionChanged(vr, steam);
        add.Click += (_, _) => MoveGames(true);
        remove.Click += (_, _) => MoveGames(false);
        refresh.Click += async (_, _) => await ReloadAsync();
        steam.DoubleClick += (_, _) => MoveGames(true);
        vr.DoubleClick += (_, _) => MoveGames(false);
        details.Click += async (_, _) => await ScanGameApiAsync();
        if (!preview) Shown += async (_, _) => await ReloadAsync();
        Localizer.Apply(this); Localizer.ApplyMenu(trayMenu);
        AdjustLocalizedLayout();
        UpdateButtons();
    }

    private static Label TextLabel(string text, Color color, float size, FontStyle style = FontStyle.Regular) => new()
    { Text = text, ForeColor = color, Font = new Font("Segoe UI", size, style), Dock = DockStyle.Top, AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty };

    private static Button MakeButton(string text, bool primary = false)
    {
        var b = new ThemeButton { Text = text, Height = 34, Width = 128, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, BackColor = primary ? Accent : Card, ForeColor = primary ? Background : Color.White, Font = new Font("Segoe UI", 10, FontStyle.Bold), Margin = new Padding(8, 0, 0, 0), UseVisualStyleBackColor = false };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(140, 236, 209) : Color.FromArgb(40, 54, 76);
        return b;
    }

    private static ListView MakeList()
    {
        var list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = true, BorderStyle = BorderStyle.None, BackColor = Card, ForeColor = Color.FromArgb(231, 237, 245), HeaderStyle = ColumnHeaderStyle.None, ShowItemToolTips = true, Font = new Font("Segoe UI", 10), Margin = Padding.Empty };
        list.Columns.Add("Game", 320);
        list.Columns.Add("Status", 90);
        list.Resize += (_, _) => { if (list.Columns.Count == 2) list.Columns[0].Width = Math.Max(180, list.ClientSize.Width - list.Columns[1].Width); };
        return list;
    }

    private static Control MakeCard(string heading, string subtitle, Label count, ListView list)
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Card, Padding = new Padding(16, 12, 16, 10), ColumnCount = 1, RowCount = 4, Margin = Padding.Empty, AutoSize = false };
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var headingLabel = TextLabel(heading, Color.White, 16, FontStyle.Bold);
        var subtitleLabel = TextLabel(subtitle, Muted, 9);
        foreach (var label in new[]{headingLabel, subtitleLabel, count}) { label.Dock = DockStyle.Top; label.AutoSize = true; }
        panel.Controls.Add(headingLabel, 0, 0);
        panel.Controls.Add(subtitleLabel, 0, 1);
        panel.Controls.Add(list, 0, 2);
        panel.Controls.Add(count, 0, 3);
        return panel;
    }

    private async Task ReloadAsync()
    {
        busy = true; Localizer.SetText(status, "Scanning installed Steam games…"); UpdateButtons();
        try
        {
            var next = await Task.Run(() => SteamScanner.Scan());
            customGames.Reload();
            next = next with { Games = next.Games.Concat(customGames.Games).ToList() };
            foreach (var warning in next.Warnings)
                AppLog.Current.Warning("Library scan: " + warning);
            var saved = store.Load();
            bool saveRequired = saved == null;
            if (saved == null)
            {
                // A saved empty library remains empty on refresh and next launch.
                saved = new LibraryState { Games = next.Games.Where(g => !g.IsCustom && next.CachedVrIds.Contains(g.Id)).Select(g => g with { Origin = "Imported from Virtual Desktop cache" }).ToList() };
            }
            if (customGames.RestoreSelection(saved)) saveRequired = true;
            if (saveRequired) store.Save(saved);
            scan = next; state = saved; ready = true;
            Populate();
            SyncOverrides("Loaded library");
        }
        catch (Exception e)
        { ready = false; Localizer.SetText(status, "Could not load the library. Your saved selections were left unchanged."); LocalizedMessageBox.Show(this, e, "Could not load library", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { busy = false; UpdateButtons(); }
    }

    public void LoadPreview(ScanResult? previewScan = null)
    {
        scan = previewScan ?? SteamScanner.Scan();
        customGames.Reload();
        scan = scan with { Games = scan.Games.Where(game => !game.IsCustom).Concat(customGames.Games).ToList() };
        state = store.Load() ?? new LibraryState { Games = scan.Games.Where(g => scan.CachedVrIds.Contains(g.Id)).Select(g => g with { Origin = "Imported from Virtual Desktop cache" }).ToList() };
        customGames.RestoreSelection(state);
        ready = true;
        Populate();
        Localizer.SetText(status, "Saved automatically  ·  Connect Virtual Desktop before launching a VR game.");
        PerformLayout();
    }

    private void Populate()
    {
        updating = true;
        try
        {
            var selectedSteam = steam.SelectedItems.Cast<ListViewItem>().Select(x => ((Game)x.Tag!).Id).ToHashSet();
            var selectedVr = vr.SelectedItems.Cast<ListViewItem>().Select(x => ((Game)x.Tag!).Id).ToHashSet();
            var ids = state.Games.Select(g => g.Id).ToHashSet();
            var installed = scan.Games.ToDictionary(g => g.Id);
            var left = scan.Games.Where(g => !ids.Contains(g.Id)).ToList();
            var right = state.Games.Select(g => installed.TryGetValue(g.Id, out var current) ? current with { Origin = g.Origin } : g).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            bool Match(Game g) => g.Name.Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) || g.Id.Contains(search.Text.Trim());
            Fill(steam, left.Where(Match), selectedSteam);
            Fill(vr, right.Where(Match), selectedVr);
            Localizer.SetText(steamCount,"{0} of {1} games",steam.Items.Count,left.Count);
            Localizer.SetText(vrCount,"{0} of {1} games",vr.Items.Count,right.Count);
        }
        finally { updating = false; UpdateButtons(); }
    }

    private void Fill(ListView list, IEnumerable<Game> games, HashSet<string> selected)
    {
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (var game in games)
            {
                var item = new ListViewItem(game.Name) { Tag = game, ForeColor = GameColor(list, game),
                    ToolTipText = game.IsCustom ? game.ExecutablePath : Localizer.T("Steam app {0}",game.Id)+$"\n{game.InstallDirectory}\n{Localizer.T(game.Origin)}", Selected = selected.Contains(game.Id) };
                item.SubItems.Add(Localizer.T(game.Installed ? "Installed" : "Not installed"));
                list.Items.Add(item);
            }
        }
        finally { list.EndUpdate(); }
    }

    private Color GameColor(ListView list, Game game) => game.IsCustom ? Color.FromArgb(0, 128, 64) : list != vr ? list.ForeColor
        : !scan.CachedVrIds.Contains(game.Id) ? Color.FromArgb(255, 192, 105)
        : scan.MetadataVrIds.Contains(game.Id) ? Color.FromArgb(105, 177, 255) : list.ForeColor;

    private void UpdateGameColors()
    {
        if (!ready) return;
        if (!preview)
        {
            try { scan = scan with { CachedVrIds = SteamScanner.ReadVrCache(SteamScanner.CachePath) }; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            { return; } // Retain the last complete cache snapshot while Streamer is writing it.
        }
        foreach (ListViewItem item in vr.Items)
            if (item.Tag is Game game)
            {
                var color = GameColor(vr, game);
                if (item.ForeColor != color) item.ForeColor = color;
            }
    }

    private void SelectionChanged(ListView source, ListView other)
    {
        if (updating) return;
        if (source.SelectedItems.Count > 0)
        { updating = true; foreach (var item in other.SelectedItems.Cast<ListViewItem>().ToArray()) item.Selected = false; updating = false; }
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        UpdateRestartNotice();
        restart.Enabled = ready && !busy;
        installIntegration.Enabled = !busy;
        bitrateProfiles.Enabled = !busy;
        controllers.Enabled = ready && !busy && vr.SelectedItems.Count == 1;
        launchPresets.Enabled = remapButtons.Enabled = ready && !busy && vr.SelectedItems.Count == 1 && !((Game)vr.SelectedItems[0].Tag!).IsCustom;
        addProgram.Enabled = ready && !busy;
        deleteProgram.Visible = steam.SelectedItems.Count > 0 && steam.SelectedItems.Cast<ListViewItem>().All(item => ((Game)item.Tag!).IsCustom);
        deleteProgram.Enabled = ready && !busy;
        details.Enabled = ready && !busy && SelectedGameForDetails() != null;
        add.Enabled = ready && !busy && steam.SelectedItems.Count > 0;
        remove.Enabled = ready && !busy && vr.SelectedItems.Count > 0;
        refresh.Enabled = !busy;
        search.Enabled = ready && !busy;
    }

    private Game? SelectedGameForDetails()
    {
        if (steam.SelectedItems.Count + vr.SelectedItems.Count != 1) return null;
        return (steam.SelectedItems.Count == 1 ? steam.SelectedItems[0] : vr.SelectedItems[0]).Tag as Game;
    }

    private async Task ScanGameApiAsync()
    {
        if (!ready || busy || SelectedGameForDetails() is not { } game) return;
        busy = true;
        UpdateButtons();
        try
        {
            var library = scan.Games;
            var vdxrLog = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Virtual Desktop", "OpenXR.log");
            var result = await Task.Run(() => GameApiScan.Scan(game, library, SteamScanner.InstallationPath, vdxrLog));
            if (!IsDisposed) ShowScanDetails(result.Describe(game));
        }
        catch (Exception error)
        {
            const string message = "Could not scan the game’s VR API";
            AppLog.Current.Error(message, error);
            if (!IsDisposed) ShowScanDetails(Localizer.T(message) + Environment.NewLine + Localizer.T(error.Message));
        }
        finally
        {
            busy = false;
            if (!IsDisposed) UpdateButtons();
        }
    }

    private void ShowScanDetails(string text)
    {
        using var dialog = new Form
        {
            Text = Localizer.T("Scan details"), Icon = Icon, ShowInTaskbar = false,
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false, MaximizeBox = false, AutoScaleMode = AutoScaleMode.Dpi,
            ClientSize = new Size(520, 275), BackColor = Background, ForeColor = Color.White,
            RightToLeft = RightToLeft, RightToLeftLayout = RightToLeftLayout, Font = Font
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(16) };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var content = new TextBox
        {
            Text = text, Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            BackColor = Card, ForeColor = Color.White, AccessibleName = dialog.Text
        };
        var close = MakeButton(Localizer.T("Close"));
        close.Anchor = AnchorStyles.Right;
        close.DialogResult = DialogResult.Cancel;
        layout.Controls.Add(content, 0, 0);
        layout.Controls.Add(close, 0, 1);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = dialog.CancelButton = close;
        dialog.ActiveControl = close;
        dialog.ShowDialog(this);
    }

    private void MoveGames(bool toVr)
    {
        if (!ready || busy) return;
        var selected = (toVr ? steam : vr).SelectedItems.Cast<ListViewItem>().Select(x => (Game)x.Tag!).ToList();
        if (selected.Count == 0) return;
        var ids = selected.Select(g => g.Id).ToHashSet();
        var next = new LibraryState { Games = toVr
            ? state.Games.Concat(selected.Where(g => !state.Games.Any(x => x.Id == g.Id)).Select(g => g with { Origin = "Added by you" })).ToList()
            : state.Games.Where(g => !ids.Contains(g.Id)).ToList() };
        try
        {
            store.Save(next);
            try { customGames.SyncSelection(next); }
            catch
            {
                try { store.Save(state); }
                catch (Exception error) { AppLog.Current.Error("Could not restore the local library after a custom selection save failed", error); }
                throw;
            }
            state = next; Populate();
            SyncOverrides(toVr ? "Saved additions: {0}" : "Saved removals: {0}",selected.Count);
        }
        catch (Exception e) { LocalizedMessageBox.Show(this, e, "Could not save — move cancelled", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    internal Game AddCustomProgram(string executable, string name, string? cover, string arguments = "")
    {
        var game = customGames.Add(executable, name, cover, scan.Games.Select(game => game.Id),arguments);
        scan = scan with { Games = scan.Games.Where(game => !game.IsCustom).Concat(customGames.Games).ToList() };
        Populate();
        return game;
    }

    internal void DeleteCustomPrograms()
    {
        var selected = steam.SelectedItems.Cast<ListViewItem>().Select(item => (Game)item.Tag!).ToList();
        if (selected.Count == 0 || selected.Any(game => !game.IsCustom)) return;
        customGames.Delete(selected.Select(game => game.Id));
        scan = scan with { Games = scan.Games.Where(game => !game.IsCustom).Concat(customGames.Games).ToList() };
        Populate();
    }

    private void SyncOverrides(string action, params object[] args)
    {
        try
        {
            sharedOverrides.Save(state);
            syncedIds = state.Games.Where(g => !g.IsCustom).Select(g => uint.Parse(g.Id)).Distinct().Order().ToArray();
            Localizer.SetText(status,action,args);
            UpdateRestartNotice();
        }
        catch (Exception e)
        {
            Localizer.SetText(status, "Saved locally; Virtual Desktop sync failed. Refresh to retry.");
            LocalizedMessageBox.Show(this, e, "Could not sync Virtual Desktop overrides", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void UpdateRestartNotice()
    {
        UpdateGameColors();
        bool installed = streamerControl.IntegrationInstalled;
        bool updateRequired = streamerControl.IntegrationUpdateRequired;
        UpdateConnectionStatus(installed);
        Localizer.SetText(installIntegration, updateRequired
            ? "Virtual Desktop integration needs an update. Click to update."
            : "Virtual Desktop integration is not installed. Click to install.");
        installIntegration.Visible = !installed || updateRequired;
        UpdateFeatureButtons();
        bitrateStatus.Text = bitratePreferences.StatusText;
        if (!busy)
        {
            bool foveaPending = FoveaSizeRequiresRestart();
            Localizer.SetText(restart, !streamerControl.IsRunning ? "Run Streamer" : foveaPending
                ? "Restart Streamer to apply the Fovea Size change."
                : "Restart Streamer and reconnect to apply custom additions");
            restart.Visible = installed && !updateRequired && (CustomGamesRequireRestart() || foveaPending || (syncedIds != null && !streamerControl.IsApplied(syncedIds)) ||
                bitratePreferences.RequiresRestart);
        }
    }

    private bool FoveaSizeRequiresRestart()
    {
        try { return foveaPreferences.Read() is int size && !streamerControl.IsFoveaSizeApplied(size); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
    }

    private bool RestartChangesPending() =>
        (syncedIds != null && !streamerControl.IsApplied(syncedIds)) ||
        bitratePreferences.RequiresRestart || FoveaSizeRequiresRestart() || CustomGamesRequireRestart();

    private bool CustomGamesRequireRestart() => File.Exists(customGames.Path) &&
        !streamerControl.IsCustomGamesApplied(CustomGameCatalog.Fingerprint(customGames.Path));

    internal void UpdateConnectionStatus() => UpdateConnectionStatus(streamerControl.IntegrationInstalled);

    private void UpdateConnectionStatus(bool integrationInstalled)
    {
        bool running = streamerControl.IsRunning;
        bool updateRequired = streamerControl.IntegrationUpdateRequired;
        var iconState = StatusIcons.Select(running, ready);
        if (iconState != CurrentIconState)
        {
            CurrentIconState = iconState;
            Icon = statusIcons[iconState];
            trayIcon.Icon = Icon;
        }
        string trayText = "Virtual Desktop Unlock — "+Localizer.T(iconState == ConnectionIcon.Unloaded ? "Library not loaded" : iconState == ConnectionIcon.Stopped ? "Streamer stopped" : "Ready");
        trayIcon.Text = trayText.Length > 63 ? trayText[..63] : trayText;
        bool steamInstalled = File.Exists(Path.Combine(SteamScanner.InstallationPath, "steam.exe"));
        bool ventureInstalled = File.Exists(VirtualDesktop.Unlock.VenturePreferences.LauncherPath);
        Localizer.SetText(connectionStatus, "VIRTUAL DESKTOP   ·   Streamer: {0}   ·   Library: {1}   ·   {2}   ·   {3}   ·   {4}",
            Localizer.T(running ? "Running" : "Not running"),
            Localizer.T(ready ? "Loaded" : "Not loaded"),
            Localizer.T(steamInstalled ? "{0} detected" : "{0} not detected", "Steam"),
            Localizer.T(ventureInstalled ? "{0} detected" : "{0} not detected", "Venture"),
            Localizer.T(updateRequired ? "Integration update required" : integrationInstalled ? "Integration installed" : "Integration not installed"));
        connectionStatus.BackColor = !ready || !integrationInstalled || updateRequired ? Color.FromArgb(83, 52, 18)
            : running ? Color.FromArgb(22, 48, 49) : Color.FromArgb(77, 28, 36);
        connectionStatus.ForeColor = !ready || !integrationInstalled || updateRequired ? Color.FromArgb(255, 192, 105)
            : running ? Accent : Color.FromArgb(255, 151, 160);
    }

    internal async Task InstallIntegrationAsync()
    {
        if (busy || (streamerControl.IntegrationInstalled && !streamerControl.IntegrationUpdateRequired)) return;
        busy = true;
        UpdateButtons();
        try { await streamerControl.InstallIntegrationAsync(); }
        catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode == 1223) { }
        catch (Exception error)
        {
            if (!IsDisposed) LocalizedMessageBox.Show(this, error, "Could not start the Streamer setup.",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            busy = false;
            if (!IsDisposed) UpdateButtons();
        }
    }

    internal async Task RestartStreamerAsync()
    {
        if (streamerControl.IntegrationUpdateRequired) { await InstallIntegrationAsync(); return; }
        if (busy || (syncedIds == null && !FoveaSizeRequiresRestart() && !CustomGamesRequireRestart())) return;
        busy = true; UpdateButtons(); Localizer.SetText(status, "Restarting Streamer…");
        try
        {
            await streamerControl.RestartAsync();
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (RestartChangesPending() && DateTime.UtcNow < deadline) await Task.Delay(250);
            if (RestartChangesPending()) throw new IOException(Localizer.T("Streamer restarted, but the helper has not confirmed your changes. Check the integration installation."));
            Localizer.SetText(status, "Streamer restarted. Reconnect your headset and reopen Games.");
        }
        catch (Exception e)
        {
            Localizer.SetText(status, "Streamer restart was not completed. Click the restart message to retry.");
            if (!preview) LocalizedMessageBox.Show(this, e, "Could not apply library changes", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { busy = false; UpdateButtons(); UpdateRestartNotice(); }
    }

    public void RestoreAndActivate()
    {
        if (IsDisposed || Disposing) return;
        ShowInTaskbar = true;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Show();
        // A process launcher can request SW_HIDE. Explicitly show the window again after startup.
        NativeWindowActivation.ShowWindow(Handle, WindowState == FormWindowState.Maximized ? 3 : 9);
        if (!Screen.AllScreens.Any(s => Rectangle.Intersect(s.WorkingArea, Bounds) is var overlap && overlap.Width >= 100 && overlap.Height >= 80))
        {
            var area = Screen.PrimaryScreen?.WorkingArea ?? SystemInformation.WorkingArea;
            Location = new Point(area.Left + Math.Max(0, (area.Width - Width) / 2), area.Top + Math.Max(0, (area.Height - Height) / 2));
        }
        if (WindowState == FormWindowState.Normal)
        {
            var area = Screen.FromRectangle(Bounds).WorkingArea;
            Location = new Point(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)),
                Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        }
        BringToFront();
        Activate();
        NativeWindowActivation.SetForegroundWindow(Handle);
    }

    private void OpenMonitoring()
    {
        if (monitoringWindow == null || monitoringWindow.IsDisposed)
        {
            monitoringWindow = new MonitoringForm(monitoringHistory, collect: !preview) { Icon = Icon };
            var opened = monitoringWindow;
            opened.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(monitoringWindow, opened)) monitoringWindow = null;
                UpdateFeatureButtons();
            };
        }
        // Keep Monitoring independent so it can open while the main window is hidden in the tray.
        monitoringWindow.Show();
        monitoringWindow.WindowState = FormWindowState.Normal;
        monitoringWindow.Activate();
        UpdateFeatureButtons();
    }

    private OverlayHost EnsureOverlayHost()
    {
        if (overlayHost == null)
        {
            overlayHost = new OverlayHost(monitoringHistory);
            overlayHost.Changed += FeatureStateChanged;
            UpdateFeatureButtons();
        }
        return overlayHost;
    }

    private void FeatureStateChanged(object? sender, EventArgs e)
    {
        if (IsDisposed || Disposing) return;
        if (InvokeRequired) { BeginInvoke(new Action(UpdateFeatureButtons)); return; }
        UpdateFeatureButtons();
    }

    private void UpdateFeatureButtons()
    {
        if (IsDisposed || Disposing) return;
        void State(Button button, bool active)
        {
            button.BackColor = active ? Accent : Card;
            button.ForeColor = active ? Background : Color.White;
            button.FlatAppearance.MouseOverBackColor = active ? Color.FromArgb(140, 236, 209) : Color.FromArgb(40, 54, 76);
            button.Invalidate();
        }
        State(overlaysButton, overlayHost?.Settings.Enabled == true);
        State(bitrateProfiles, bitratePreferences.Configuration.Enabled);
        State(monitoringButton, monitoringHistory.IsCollecting || monitoringWindow is { IsDisposed: false, Visible: true });
    }

    private void OpenSettings()
    {
        RestoreAndActivate();
        using var dialog = new SettingsForm(new WindowsStartupRegistration(), traySettings: traySettings,
            bitratePreferences: bitratePreferences,
            venturePreferences: new VirtualDesktop.Unlock.VenturePreferences(VirtualDesktop.Unlock.VenturePreferences.DefaultPath),
            foveaPreferences: foveaPreferences);
        dialog.Icon = Icon;
        dialog.ShowDialog(this);
        UpdateRestartNotice();
    }

    private void TraySettingChanged(object? sender, EventArgs e)
    {
        if (!traySettings.Enabled && !Visible) RestoreAndActivate();
        trayIcon.Visible = !preview && traySettings.Enabled;
    }

    private void BitrateChanged(object? sender, EventArgs e) { UpdateButtons(); }

    private void LanguageChanged(object? sender, EventArgs e)
    {
        Localizer.Apply(this); Localizer.ApplyMenu(trayMenu);
        AdjustLocalizedLayout();
        if (ready) Populate();
        UpdateRestartNotice();
    }

    private void AdjustLocalizedLayout()
    {
        int WidthFor(Button b) => TextRenderer.MeasureText(b.Text,b.Font).Width+24;
        transferColumn.Width = Math.Max(154,new[] { add, remove, refresh }.Max(WidthFor)+24);
        details.Width=Math.Max(110,WidthFor(details));
        controllers.Width = Math.Max(120, WidthFor(controllers));
        remapButtons.Width=Math.Max(140,WidthFor(remapButtons));
        launchPresets.Width=Math.Max(160,WidthFor(launchPresets));
        addProgram.Width = WidthFor(addProgram);
        deleteProgram.Width = WidthFor(deleteProgram);
        int statusWidth=Math.Max(105,Math.Max(TextRenderer.MeasureText(Localizer.T("Installed"),steam.Font).Width,TextRenderer.MeasureText(Localizer.T("Not installed"),steam.Font).Width)+18);
        foreach(var list in new[]{steam,vr}) { list.Columns[1].Width=statusWidth;list.Columns[0].Width=Math.Max(180,list.ClientSize.Width-statusWidth); }
        int actionWidth = addProgram.Width + deleteProgram.Width + controllers.Width + remapButtons.Width + details.Width + launchPresets.Width + 120;
        MinimumSize=new Size(Math.Max(actionWidth,Math.Max(990,bitrateProfiles.PreferredSize.Width+monitoringButton.PreferredSize.Width+overlaysButton.PreferredSize.Width+540)),664);
        int BtnH(Button b) => Math.Max(34, TextRenderer.MeasureText("Ag", b.Font).Height + 18);
        addProgram.Height = deleteProgram.Height = details.Height = launchPresets.Height = controllers.Height = remapButtons.Height =
            new[] { addProgram, deleteProgram, controllers, remapButtons, details, launchPresets }.Max(BtnH);
        int actionH = Math.Max(details.Height, launchPresets.Height);
        if (actionH > 0 && status.Parent is TableLayoutPanel rt && rt.RowStyles.Count > 5) { rt.RowStyles[5].SizeType = SizeType.Absolute; rt.RowStyles[5].Height = actionH + 12 + 8; }
    }

    internal void ExitApplication()
    {
        exiting = true;
        Close();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!preview && overlayHost == null)
        {
            try { EnsureOverlayHost(); }
            catch (Exception error) { AppLog.Current.Error("Could not initialize overlays", error); }
        }
        AdjustLocalizedLayout();
        FitToScreen();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        AdjustLocalizedLayout();
        FitToScreen();
    }

    // At 150%+ the scaled window (1160x754 logical) is taller/wider than many
    // screens and MinimumSize blocks shrinking it: clamp both to the working area.
    private void FitToScreen()
    {
        if (!IsHandleCreated) return;
        var area = Screen.FromHandle(Handle).WorkingArea;
        MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width), Math.Min(MinimumSize.Height, area.Height));
        if (Width > area.Width || Height > area.Height)
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && traySettings.Enabled && !exiting)
        {
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            traySettings.Changed -= TraySettingChanged;
            bitratePreferences.Changed -= BitrateChanged;
            monitoringHistory.CollectionChanged -= FeatureStateChanged;
            Localizer.Changed -= LanguageChanged;
            monitoringWindow?.Dispose();
            if (overlayHost != null) { overlayHost.Changed -= FeatureStateChanged; overlayHost.Dispose(); }
            trayIcon.Visible = false;
            trayIcon.Dispose(); trayMenu.Dispose(); restartTimer.Dispose(); tip.Dispose();
            statusIcons.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class ThemeButton : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var hovered = Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
        e.Graphics.Clear(!Enabled ? Color.FromArgb(28, 37, 52) : hovered ? FlatAppearance.MouseOverBackColor : BackColor);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle,
            Enabled ? ForeColor : Color.FromArgb(137, 152, 174), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | (Localizer.IsRtl ? TextFormatFlags.RightToLeft : 0));
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -3, -3));
    }
}
