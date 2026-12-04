using VirtualDesktop.Unlock;

namespace SteamVRLibrary;

internal sealed class CustomGameForm : Form
{
    private readonly TextBox executable = new() { Dock = DockStyle.Fill };
    private readonly TextBox name = new() { Dock = DockStyle.Fill };
    private readonly TextBox cover = new() { Dock = DockStyle.Fill };
    private readonly TextBox arguments = new() {Dock=DockStyle.Fill,MaxLength=CustomGameCatalog.MaximumArgumentLength,RightToLeft=RightToLeft.No,AccessibleName="Launch arguments"};
    private readonly ComboBox runtime = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Launch via" };
    private readonly Action<string, string, string?, string, CustomGameRuntime> save;

    internal CustomGameForm(Action<string, string, string?, string, CustomGameRuntime> save)
    {
        this.save = save;
        Text = Localizer.T("Add VR program");
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(680, 390);
        BackColor = Color.FromArgb(14, 20, 31);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 3, RowCount = 8 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        AddRow(layout, 0, "VR executable", executable, () => Browse(executable, "Programs (*.exe)|*.exe"));
        AddRow(layout, 1, "Program name", name, null);
        AddRow(layout, 2, "Cover art (optional)", cover, () => Browse(cover, "Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg"));
        AddRow(layout,3,"Launch arguments (optional)",arguments,null);
        runtime.Items.AddRange(["VDXR", "SteamVR"]);
        runtime.SelectedIndex = 0;
        AddRow(layout, 4, "Launch via", runtime, null);
        var runtimeHint = new Label { Text = Localizer.T("VDXR requires an OpenXR-compatible application."), AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 6) };
        layout.Controls.Add(runtimeHint, 0, 5);
        layout.SetColumnSpan(runtimeHint, 3);
        var hint = new Label { Text = Localizer.T("Without cover art, the executable icon and program name are used."), AutoSize = true,
            Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 12) };
        layout.Controls.Add(hint, 0, 6);
        layout.SetColumnSpan(hint, 3);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
        var add = new Button { Text = Localizer.T("Add"), AutoSize = true };
        var cancel = new Button { Text = Localizer.T("Cancel"), AutoSize = true, DialogResult = DialogResult.Cancel };
        add.Click += (_, _) => Save();
        buttons.Controls.AddRange([add, cancel]);
        layout.Controls.Add(buttons, 0, 7);
        layout.SetColumnSpan(buttons, 3);
        Controls.Add(layout);
        AcceptButton = add;
        CancelButton = cancel;
        executable.TextChanged += (_, _) =>
        {
            if (!File.Exists(executable.Text) || !string.IsNullOrWhiteSpace(name.Text)) return;
            name.Text = Path.GetFileNameWithoutExtension(executable.Text);
            try
            {
                if (System.Diagnostics.FileVersionInfo.GetVersionInfo(executable.Text).ProductName is { Length: > 0 } product)
                    name.Text = product;
            }
            catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            { AppLog.Current.Warning("Could not read the executable product name: " + error.Message); }
        };
        RightToLeft = Localizer.IsRtl ? RightToLeft.Yes : RightToLeft.No;
        RightToLeftLayout = Localizer.IsRtl;
    }

    private static void AddRow(TableLayoutPanel layout, int row, string label, Control field, Action? browse)
    {
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = Localizer.T(label), AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 12, 8) }, 0, row);
        field.Margin = new Padding(0, 5, 8, 5);
        layout.Controls.Add(field, 1, row);
        if (browse == null) { layout.SetColumnSpan(field, 2); return; }
        var button = new Button { Text = Localizer.T("Browse…"), AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
        button.Click += (_, _) => browse();
        layout.Controls.Add(button, 2, row);
    }

    private void Browse(TextBox field, string filter)
    {
        using var dialog = new OpenFileDialog { Filter = filter, CheckFileExists = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) field.Text = dialog.FileName;
    }

    private void Save()
    {
        try
        {
            save(executable.Text.Trim(), name.Text.Trim(), cover.Text.Trim(),arguments.Text,
                runtime.SelectedIndex == 1 ? CustomGameRuntime.SteamVR : CustomGameRuntime.VDXR);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception error) { LocalizedMessageBox.Show(this, error, "Could not add VR program", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }
}

internal sealed class CustomArgumentsForm : Form
{
    internal CustomArgumentsForm(string programName,string current,Action<string> save)
    {
        Text=Localizer.T("Launch arguments…");ClientSize=new Size(620,190);StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;ShowInTaskbar=false;AutoScaleMode=AutoScaleMode.Dpi;
        BackColor=Color.FromArgb(14,20,31);ForeColor=Color.White;Font=new Font("Segoe UI",10);
        var grid=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=1,RowCount=4};
        grid.Controls.Add(new Label {Text=programName,AutoSize=true,MaximumSize=new Size(570,0)},0,0);
        grid.Controls.Add(new Label {Text=Localizer.T("Launch arguments (optional)"),AutoSize=true,Margin=new Padding(0,10,0,5)},0,1);
        var input=new TextBox {Text=current,Dock=DockStyle.Fill,MaxLength=CustomGameCatalog.MaximumArgumentLength,RightToLeft=RightToLeft.No,AccessibleName="Launch arguments"};grid.Controls.Add(input,0,2);
        var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,FlowDirection=FlowDirection.RightToLeft,Margin=new Padding(0,14,0,0)};
        var apply=new Button {Text=Localizer.T("Save"),AutoSize=true,AccessibleName="Save launch arguments"};
        var cancel=new Button {Text=Localizer.T("Cancel"),DialogResult=DialogResult.Cancel,AutoSize=true};
        apply.Click+=(_,_)=>{try{save(input.Text);DialogResult=DialogResult.OK;Close();}catch(Exception error){LocalizedMessageBox.Show(this,error,"Could not save launch arguments",MessageBoxButtons.OK,MessageBoxIcon.Warning);}};
        buttons.Controls.AddRange([apply,cancel]);grid.Controls.Add(buttons,0,3);Controls.Add(grid);AcceptButton=apply;CancelButton=cancel;
        RightToLeft=Localizer.IsRtl?RightToLeft.Yes:RightToLeft.No;RightToLeftLayout=Localizer.IsRtl;
    }
}
