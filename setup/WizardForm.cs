using System.Diagnostics;
using Miso.Patch;

namespace Miso.Setup;

internal sealed class WizardForm : Form
{
    private const int RailWidth = 230;
    private const int ClientW = 860;
    private const int ClientH = 560;

    private readonly Options _options;
    private readonly BufferedPanel _host = new();
    private readonly BufferedPanel[] _pages = new BufferedPanel[5];
    private readonly Label[] _steps = new Label[5];
    private readonly FlatButton _back = new() { Text = "Back", Quiet = true, Width = 108 };
    private readonly FlatButton _next = new() { Text = "Continue", Accent = true, Width = 156 };
    private readonly FlatProgress _progress = new();

    // page 1
    private readonly TextBox _sourceBox = new();
    private readonly Label _srcStatus = Theme.Label("", Theme.Body, Theme.Muted, 0, 0);
    private readonly Label _srcDetail = Theme.Label("", Theme.Small, Theme.Dim, 0, 0);

    // page 2
    private readonly TextBox _destBox = new();
    private readonly FlatCheck _desktop = new() { Text = "Desktop shortcut", Checked = true, Width = 300 };
    private readonly FlatCheck _startMenu = new() { Text = "Start menu shortcut", Checked = true, Width = 300 };
    private readonly FlatCheck _startup = new() { Text = "Start with Windows", Width = 300 };
    private readonly Label _destWarn = Theme.Label("", Theme.Small, Theme.Warn, 0, 0, 562, 20);

    // page 3
    private readonly ListBox _log = new();

    // page 4
    private readonly Label _doneText = Theme.Label("", Theme.Body, Theme.Text, 0, 0, 562, 70);
    private readonly FlatCheck _launch = new() { Text = "Start Miso now", Checked = true, Width = 300 };

    private int _page;
    private bool _busy;
    private bool _finished;
    private string? _installedDir;
    private Installer? _installer;

    public WizardForm(Options options)
    {
        _options = options;

        Text = "Miso Setup";
        ClientSize = new Size(ClientW, ClientH);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Back;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        Icon = AppIcon.Value;

        BuildRail();
        BuildPages();
        BuildNav();

        Controls.Add(_host);
        _host.BringToFront();

        // The host is added last, so it would sit over the nav strip. Put the
        // chrome back on top and stop the pages from running under it.
        _host.Size = new Size(ClientW - RailWidth, ClientH - 74);
        _back.BringToFront();
        _next.BringToFront();
        _progress.BringToFront();

        _options.Destination ??= Install.DefaultDir;
        _destBox.Text = _options.Destination;
        _desktop.Checked = _options.Desktop;
        _startMenu.Checked = _options.StartMenu;
        _startup.Checked = _options.Startup;
        _launch.Checked = _options.Launch;

        PrefillSource();

        // The layout above is authored at 96 dpi. Scale it once for the monitor
        // this runs on; WinForms handles the per-control fonts with it.
        //
        // This has to happen while every page is still parented. Scaling walks
        // the control tree, and a page that has been detached is skipped - its
        // children then keep their 96 dpi coordinates and land in the wrong
        // place when the page is shown.
        AutoScaleDimensions = new SizeF(96f, 96f);
        PerformAutoScale();

        GoTo(0);

        // AutoScale moves and resizes without repainting the old positions.
        Invalidate(invalidateChildren: true);
        Update();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    // ------------------------------------------------------------------ chrome

    private void BuildRail()
    {
        var rail = new Panel
        {
            Location = new Point(0, 0),
            Size = new Size(RailWidth, ClientH),
            BackColor = Theme.Rail,
        };

        rail.Controls.Add(Theme.Label("Miso", new Font("Segoe UI Semibold", 7.5f), Theme.Accent, 26, 30));
        rail.Controls.Add(Theme.Label("Setup", Theme.Title, Theme.Text, 24, 48));

        var rule = new Panel { Location = new Point(26, 96), Size = new Size(RailWidth - 52, 1), BackColor = Theme.Line };
        rail.Controls.Add(rule);

        string[] names = ["Welcome", "App files", "Location", "Install", "Finish"];
        for (int i = 0; i < names.Length; i++)
        {
            _steps[i] = Theme.Label("", Theme.Body, Theme.Muted, 26, 126 + i * 34, RailWidth - 52, 22);
            _steps[i].BackColor = Theme.Rail;
            rail.Controls.Add(_steps[i]);
            _steps[i].Text = names[i];
        }

        var foot1 = Theme.Label($"{Patcher.ExpectedPatchCount} methods patched in place", Theme.Small, Theme.Dim, 26, ClientH - 62);
        foot1.BackColor = Theme.Rail;
        rail.Controls.Add(foot1);

        var foot2 = Theme.Label($"setup {typeof(WizardForm).Assembly.GetName().Version?.ToString(3)}",
            Theme.Small, Theme.Dim, 26, ClientH - 44);
        foot2.BackColor = Theme.Rail;
        rail.Controls.Add(foot2);

        Controls.Add(rail);
    }

    private void BuildNav()
    {
        int y = ClientH - 62;

        _back.Location = new Point(RailWidth + 40, y);
        _back.Click += (_, _) => GoTo(_page - 1);
        Controls.Add(_back);

        _next.Location = new Point(ClientW - 40 - _next.Width, y);
        _next.Click += (_, _) => Next();
        Controls.Add(_next);

        _progress.Location = new Point(RailWidth + 40, ClientH - 78);
        _progress.Width = ClientW - RailWidth - 80;
        _progress.Visible = false;
        Controls.Add(_progress);
    }

    private void BuildPages()
    {
        _host.Location = new Point(RailWidth, 0);
        _host.Size = new Size(ClientW - RailWidth, ClientH);
        _host.BackColor = Theme.Back;

        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i] = new BufferedPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Back,
                Visible = false,
            };
            _host.Controls.Add(_pages[i]);
        }

        BuildWelcome(_pages[0]);
        BuildSource(_pages[1]);
        BuildDestination(_pages[2]);
        BuildInstall(_pages[3]);
        BuildFinish(_pages[4]);
    }

    private static Label Heading(Control page, string title, string sub)
    {
        page.Controls.Add(Theme.Label(title, Theme.Title, Theme.Text, 40, 36));
        var s = Theme.Label(sub, Theme.Body, Theme.Muted, 40, 78, 562, 56);
        page.Controls.Add(s);
        return s;
    }

    private void BuildWelcome(Control page)
    {
        Heading(page, "Install Miso",
            "The app is patched in place and installed under your user profile. Your own copy of the "
            + "files is the source; nothing is downloaded.");

        string[] lines =
        [
            "Licence and integrity checks answered in place, in IL.",
            "Island geometry restored to the full packaged layout.",
            "Desktop and Start menu shortcuts, plus an Apps entry.",
            "An uninstaller that takes the folder and shortcuts with it.",
        ];

        for (int i = 0; i < lines.Length; i++)
        {
            var dot = Theme.Label("·", new Font("Segoe UI Semibold", 16f), Theme.Accent, 40, 150 + i * 34, 20, 26);
            page.Controls.Add(dot);
            page.Controls.Add(Theme.Label(lines[i], Theme.Body, Theme.Text, 62, 158 + i * 34, 540, 24));
        }

        page.Controls.Add(Theme.Label(
            "Close Miso before continuing - the installer replaces the whole folder.",
            Theme.Small, Theme.Warn, 40, 320, 562, 20));
    }

    private void BuildSource(Control page)
    {
        Heading(page, "App files", "The folder that holds Miso.exe and its DLLs.");

        _sourceBox.Location = new Point(40, 142);
        _sourceBox.Size = new Size(430, 26);
        _sourceBox.ReadOnly = true;
        StyleBox(_sourceBox);
        page.Controls.Add(_sourceBox);

        var browse = new FlatButton { Text = "Browse…", Width = 108, Location = new Point(482, 139) };
        browse.Click += (_, _) => BrowseSource();
        page.Controls.Add(browse);

        _srcStatus.Location = new Point(40, 190);
        _srcStatus.Size = new Size(562, 24);
        page.Controls.Add(_srcStatus);

        _srcDetail.Location = new Point(40, 214);
        _srcDetail.Size = new Size(562, 44);
        page.Controls.Add(_srcDetail);
    }

    private void BuildDestination(Control page)
    {
        Heading(page, "Install location", "Pick where the patched copy lives.");

        _destBox.Location = new Point(40, 142);
        _destBox.Size = new Size(430, 26);
        StyleBox(_destBox);
        page.Controls.Add(_destBox);

        var browse = new FlatButton { Text = "Browse…", Width = 108, Location = new Point(482, 139) };
        browse.Click += (_, _) => BrowseDestination();
        page.Controls.Add(browse);

        _desktop.Location = new Point(40, 200);
        _startMenu.Location = new Point(40, 230);
        _startup.Location = new Point(40, 260);
        page.Controls.Add(_desktop);
        page.Controls.Add(_startMenu);
        page.Controls.Add(_startup);

        _destWarn.Location = new Point(40, 310);
        page.Controls.Add(_destWarn);
    }

    private void BuildInstall(Control page)
    {
        page.Controls.Add(Theme.Label("Installing", Theme.Title, Theme.Text, 40, 36));

        _log.Location = new Point(40, 100);
        _log.Size = new Size(562, 330);
        _log.BackColor = Color.FromArgb(0x0B, 0x0C, 0x0E);
        _log.ForeColor = Theme.Muted;
        _log.BorderStyle = BorderStyle.None;
        _log.Font = Theme.Mono;
        _log.SelectionMode = SelectionMode.None;
        _log.IntegralHeight = false;
        page.Controls.Add(_log);
    }

    private void BuildFinish(Control page)
    {
        Heading(page, "Done", "The patched copy is in place and registered. Nothing else is needed.");

        _doneText.Location = new Point(40, 150);
        page.Controls.Add(_doneText);

        // Sits directly under the result text. The top row of a child window can
        // land on a fractional device pixel and only be half covered, letting a
        // trace of the previous page show through; FlatCheck repaints its own top
        // row to keep that to a barely-there hairline.
        _launch.Location = new Point(40, 236);
        page.Controls.Add(_launch);
    }

    private static void StyleBox(TextBox box)
    {
        box.BorderStyle = BorderStyle.FixedSingle;
        box.BackColor = Theme.Field;
        box.ForeColor = Theme.Text;
        box.Font = Theme.Body;
    }

    // ------------------------------------------------------------------ flow

    private void PrefillSource()
    {
        var (dir, origin) = Payload.Locate(_options.Source, _options.SourceOrigin);

        if (dir is not null)
        {
            _options.Source = dir;
            _options.SourceOrigin = origin;
            ShowSource(Patcher.Inspect(dir), origin);
            return;
        }

        if (origin == "bundled inside this installer")
        {
            _sourceBox.Text = "(bundled inside this installer)";
            _srcStatus.ForeColor = Theme.Accent;
            _srcStatus.Text = "Payload is bundled - it unpacks during install.";
            _srcDetail.Text = "";
            _options.Source = null;
            return;
        }

        _srcStatus.ForeColor = Theme.Warn;
        _srcStatus.Text = "No Miso folder found. Pick one.";
        _srcDetail.Text = "A payload folder beside the installer would also work.";
    }

    private void ShowSource(PayloadInfo info, string origin)
    {
        _sourceBox.Text = info.Directory;

        if (!info.Usable)
        {
            _srcStatus.ForeColor = Theme.Warn;
            _srcStatus.Text = info.Problem ?? "that folder cannot be used";
            _srcDetail.Text = "";
            return;
        }

        _srcStatus.ForeColor = Theme.Accent;
        _srcStatus.Text = $"Miso {info.Version}  -  ready to patch";
        _srcDetail.Text = $"{info.FileCount} files, {Patcher.FormatSize(info.Bytes)}  -  {origin}";
    }

    private void BrowseSource()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Pick the folder that holds Miso.exe",
            UseDescriptionForTitle = true,
            SelectedPath = _options.Source ?? AppContext.BaseDirectory,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        var info = Patcher.Inspect(dlg.SelectedPath);
        if (!info.Usable)
        {
            ShowSource(info, "picked by you");
            _options.Source = null;
            return;
        }

        _options.Source = dlg.SelectedPath;
        _options.SourceOrigin = "picked by you";
        ShowSource(info, "picked by you");
    }

    private void BrowseDestination()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Pick the install folder",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_destBox.Text) ? _destBox.Text : Install.DefaultDir,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        _destBox.Text = Path.Combine(dlg.SelectedPath, "Miso");
        if (Directory.Exists(Install.DefaultDir)) return;
    }

    private void GoTo(int index)
    {
        if (index < 0 || index >= _pages.Length) return;

        _page = index;

        // One page in the host at a time. Keeping all five parented and flipping
        // Visible leaves WinForms erasing only the rectangles it is told about,
        // so a control on the old page that overlapped the new one could leave a
        // one-pixel row of its own fill behind. Re-parenting removes the overlap
        // entirely; the arriving page erases its full client area.
        if (!ReferenceEquals(_host.Controls.Count == 1 ? _host.Controls[0] : null, _pages[index]))
        {
            _host.SuspendLayout();
            _host.Controls.Clear();   // Clear does not dispose

            // A parent erases its background only outside its children's rects,
            // so whatever a child last painted stays on screen and shows up as a
            // hairline when the next page's child lands a fraction of a pixel
            // off it. With no children there is nothing to exclude - erase the
            // host completely before the arriving page is parented.
            _host.Invalidate();
            _host.Update();

            _pages[index].Visible = true;
            _host.Controls.Add(_pages[index]);
            _host.ResumeLayout(performLayout: true);
        }

        // A parent's erase is clipped to the area its children do not own, and a
        // child whose top edge lands between two device pixels only covers half
        // of that row. Whatever the previous page left there - a green checkbox
        // fill - survives as a one-pixel seam along the arriving child's edge.
        // Detach the children, erase the page for real, then put them back.
        var kids = _pages[index].Controls;
        for (int i = 0; i < kids.Count; i++) kids[i].Visible = false;
        _pages[index].Invalidate();
        _pages[index].Update();
        for (int i = 0; i < kids.Count; i++) kids[i].Visible = true;

        _pages[index].Invalidate(invalidateChildren: true);
        _host.Update();

        for (int i = 0; i < _steps.Length; i++)
        {
            bool done = i < index;
            bool here = i == index;
            _steps[i].ForeColor = here ? Theme.Text : done ? Theme.Accent : Theme.Dim;
            _steps[i].Text = _steps[i].Text.TrimStart('●', '○', ' ').Trim();
            _steps[i].Text = (here ? "●  " : done ? "●  " : "○  ") + _steps[i].Text;
        }

        _progress.Visible = index == 3;
        _back.Visible = index > 0 && index < 3;
        _back.Enabled = !_busy;

        _next.Visible = true;
        _next.Enabled = !_busy;
        _next.Text = index switch
        {
            0 => "Continue",
            1 => "Continue",
            2 => "Install",
            3 => "Installing\u2026",
            _ => "Finish",
        };

        if (index == 2) RefreshDestinationWarnings();
    }

    private void RefreshDestinationWarnings()
    {
        string dir = _destBox.Text.Trim();

        if (dir.Length == 0)
        {
            _destWarn.Text = "Pick a folder.";
            return;
        }

        if (File.Exists(Path.Combine(dir, Install.ExeName)))
        {
            _destWarn.Text = "An install is already there. It will be replaced.";
            return;
        }

        _destWarn.Text = "";
    }

    private void Next()
    {
        switch (_page)
        {
            case 0:
                GoTo(1);
                break;

            case 1:
                if (_options.Source is null && !Payload.HasBundledPayload(Environment.ProcessPath))
                {
                    _srcStatus.ForeColor = Theme.Warn;
                    _srcStatus.Text = "Pick the Miso folder first.";
                    return;
                }
                GoTo(2);
                break;

            case 2:
                _options.Destination = _destBox.Text.Trim();
                _options.Desktop = _desktop.Checked;
                _options.StartMenu = _startMenu.Checked;
                _options.Startup = _startup.Checked;
                _options.Launch = _launch.Checked;
                if (string.IsNullOrWhiteSpace(_options.Destination)) { RefreshDestinationWarnings(); return; }
                GoTo(3);
                StartInstall();
                break;

            case 3:
                // A failed run leaves the button live; clicking it retries.
                if (!_busy && !_finished)
                {
                    _log.Items.Clear();
                    StartInstall();
                }
                break;

            case 4:
                if (_launch.Checked && _installedDir is not null) Installer.Launch(_installedDir);
                Close();
                break;
        }
    }

    private void StartInstall()
    {
        _busy = true;
        _next.Enabled = false;
        _back.Enabled = false;
        _log.Items.Clear();
        _progress.Value = 0;
        _progress.Indeterminate = false;

        _options.Launch = _launch.Checked;

        var installer = new Installer(
            _options,
            line => Post(() => AppendLog(line)),
            value => Post(() => _progress.Value = value));

        _installer = installer;

        Task.Run(() =>
        {
            InstallResult result;
            try { result = installer.Run(); }
            catch (Exception ex) { result = new InstallResult(false, ex.GetType().Name + ": " + ex.Message); }
            Post(() => Finish(result));
        });
    }

    private void Finish(InstallResult result)
    {
        _busy = false;
        _finished = result.Ok;
        _progress.Value = result.Ok ? 1 : _progress.Value;
        _next.Enabled = true;

        if (!result.Ok)
        {
            AppendLog("");
            AppendLog("FAILED: " + result.Message);
            _next.Text = "Try again";
            return;
        }

        _installedDir = result.InstallDir;
        _doneText.Text = result.Message + "\n\n"
            + "The app runs unpackaged, so notification mirroring is unavailable; everything else is on. "
            + "Re-run this setup any time to replace the install.";

        _launch.Checked = _options.Launch;
        GoTo(4);
    }

    private void AppendLog(string line)
    {
        _log.Items.Add(line);
        _log.TopIndex = Math.Max(0, _log.Items.Count - 1);
    }

    private void Post(Action action)
    {
        if (IsDisposed) return;
        try { BeginInvoke(action); }
        catch (ObjectDisposedException) { }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy && !_finished)
        {
            e.Cancel = true;
            return;
        }
        base.OnFormClosing(e);
    }
}
