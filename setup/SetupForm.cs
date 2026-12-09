using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Miso.Setup;

/// <summary>
/// The install wizard: find the folder, choose what to add, run it.
///
/// The form owns no install logic. <see cref="Installer"/> does the work, so a
/// silent run and a wizard run leave the machine in the same state. What the
/// window shows is the step, the stage, and what went wrong.
/// </summary>
internal sealed class SetupForm : Ui.UiWindow
{
    private const int W = 760;
    private const int H = 448;

    private const int HeadBand = 95;   // where the pages start
    private const int FootBand = 348;  // where the footer rule sits

    private readonly Panel   _host  = new();
    private readonly Panel[] _pages = new Panel[3];
    private readonly Label[] _kicks = new Label[3];

    private readonly Ui.UiPill  _pill = new();
    private readonly Ui.UiRail  _rail = new();
    private readonly Ui.CatMark _mark = new();
    private readonly Label     _wordmark = new();
    private readonly Label     _status = new();
    private readonly Panel     _dot = new();

    private readonly Ui.UiButton _back;
    private readonly Ui.UiButton _next;
    private readonly Ui.UiButton _cancel;
    private readonly Ui.UiButton _details;

    private readonly Ui.UiField _field = new();
    private readonly Label     _found = new();

    private readonly Ui.UiCheck _desktop   = new("Add a shortcut on the desktop");
    private readonly Ui.UiCheck _startMenu = new("Add a Start menu shortcut");
    private readonly Ui.UiCheck _launch    = new("Open the pet when this finishes");
    private readonly Ui.UiCheck _close     = new("Close Miso if it is running");

    private readonly Panel   _logPanel = new();
    private readonly TextBox _log = new();

    private readonly Label _resultTitle = new();
    private readonly Label _resultLine  = new();
    private readonly Label _resultNote  = new();

    private int _step;
    private bool _busy;
    private bool _loading = true;
    private string _effective = "";
    private readonly string? _startDir;

    public SetupForm(string? startDir = null)
    {
        _startDir = startDir;

        Text       = "Miso Setup";
        ClientSize = new Size(S(W), S(H));

        _back    = new Ui.UiButton("Back", Ui.Kind.Ghost);
        _next    = new Ui.UiButton("Continue", Ui.Kind.Primary);
        _cancel  = new Ui.UiButton("Cancel", Ui.Kind.Ghost);
        _details = new Ui.UiButton("Details", Ui.Kind.Quiet);

        BuildChrome();
        BuildPages();

        _back.Click    += (_, _) => Go(_step - 1);
        _next.Click    += (_, _) => Next();
        _cancel.Click  += (_, _) => Close();
        _details.Click += (_, _) => ToggleDetails();

        AcceptButton = _next;
        CancelButton = _cancel;

        Go(0);
        Ui.NoMnemonic(this);

        Shown += (_, _) =>
        {
            AutoDetect();
            Invalidate(true);
            Update();
        };
    }

    private int S(double v) => Ui.Px(this, v);

    // ------------------------------------------------------------------ chrome

    private void BuildChrome()
    {
        _pill.Location = new Point((S(W) - S(240)) / 2, 0);
        _pill.Size     = new Size(S(240), S(32));
        _pill.Step     = "Find";

        _mark.Location = new Point(S(44), S(30));
        _mark.Size     = new Size(S(19), S(19));

        _wordmark.Text        = "Miso";
        _wordmark.Font        = Ui.DisplayMid;
        _wordmark.ForeColor   = Ui.Bone;
        _wordmark.BackColor   = Ui.Ink;
        _wordmark.AutoSize    = true;
        _wordmark.UseMnemonic = false;
        _wordmark.Location    = new Point(S(74), S(26));

        var close = new Ui.UiClose
        {
            Location = new Point(S(W) - S(44) - S(28), S(28)),
            Size     = new Size(S(28), S(28)),
        };

        close.Click += (_, _) => { if (!_busy) Close(); };

        _host.Location  = new Point(0, S(HeadBand));
        _host.Size      = new Size(S(W), S(FootBand - HeadBand));
        _host.BackColor = Ui.Ink;

        _rail.Location = new Point(0, S(92));
        _rail.Size     = new Size(S(W), S(3));
        _rail.At       = 0;

        var footRule = new Panel
        {
            BackColor = Ui.Hair,
            Location  = new Point(0, S(FootBand)),
            Size      = new Size(S(W), 1),
        };

        _dot.Size      = new Size(S(7), S(7));
        _dot.BackColor = Ui.Ash;
        _dot.Location  = new Point(S(44), S(FootBand) + S(47));

        _status.Text        = "";
        _status.Font        = Ui.BodySmall;
        _status.ForeColor   = Ui.Ash;
        _status.BackColor   = Ui.Ink;
        _status.AutoSize    = true;
        _status.UseMnemonic = false;
        _status.Location    = new Point(S(60), S(FootBand) + S(42));

        var y = S(FootBand) + (S(100) - S(36)) / 2;

        _next.Location    = new Point(S(W) - S(44) - _next.Width, y);
        _back.Location    = new Point(_next.Left - S(12) - _back.Width, y);
        _cancel.Location  = new Point(_next.Left - S(12) - _cancel.Width, y);
        _details.Location = new Point(_back.Left - S(12) - _details.Width, y);

        Controls.AddRange(new Control[]
        {
            _pill, _mark, _wordmark, close, _rail, _host, footRule,
            _dot, _status, _details, _cancel, _back, _next,
        });
    }

    // ------------------------------------------------------------------- pages

    private void BuildPages()
    {
        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i] = new Panel
            {
                BackColor = Ui.Ink,
                Location  = new Point(0, 0),
                Size      = _host.ClientSize,
                Visible   = i == 0,
            };

            _kicks[i] = new Label
            {
                Text        = "",
                Font        = Ui.MicroFont,
                ForeColor   = Ui.Cat,
                BackColor   = Ui.Ink,
                AutoSize    = true,
                UseMnemonic = false,
                Location    = new Point(S(44), S(22)),
            };

            _pages[i].Controls.Add(_kicks[i]);
            _host.Controls.Add(_pages[i]);
        }

        // ---- find

        var title = Heading(38, "Where is Miso?");
        var hint  = Body(88, Payload.HasShell
            ? "Pick the folder to install into. Miso goes in, cat and all."
            : "The folder that holds NotchPixel.exe. The pet is added to it.");

        _field.Location = new Point(S(44), S(128));
        _field.Size     = new Size(S(448), S(40));
        _field.Anchor   = AnchorStyles.Top | AnchorStyles.Left;
        _field.Placeholder = Installer.DefaultFolder;
        _field.Input.TextChanged += (_, _) => { CheckFolder(); Render(); };

        var browse = new Ui.UiButton("Browse", Ui.Kind.Ghost);
        browse.Height   = S(40);
        browse.Width    = S(120);
        browse.Location = new Point(S(504), S(128));
        browse.Click   += (_, _) => Browse();

        _found.Location    = new Point(S(44), S(182));
        _found.Font        = Ui.BodySmall;
        _found.ForeColor   = Ui.Ash;
        _found.BackColor   = Ui.Ink;
        _found.AutoSize    = true;
        _found.UseMnemonic = false;

        _pages[0].Controls.AddRange(new Control[]
        {
            title, hint, _field, browse, _found,
        });

        // ---- install

        title = Heading(38, "What should it do?");

        var note = Body(88, "The cat moves into Miso. The shell keeps its look.");

        _desktop.Location   = new Point(S(44), S(120));
        _startMenu.Location = new Point(S(44), S(154));
        _launch.Location    = new Point(S(44), S(188));
        _close.Location     = new Point(S(44), S(222));

        _desktop.Checked   = true;
        _startMenu.Checked = true;
        _launch.Checked    = true;
        _close.Checked     = true;

        _logPanel.Location  = new Point(S(44), S(112));
        _logPanel.Size      = new Size(S(672), S(136));
        _logPanel.BackColor = Ui.Void;
        _logPanel.Visible   = false;
        _logPanel.Paint    += (_, e) =>
        {
            using var pen = new Pen(Ui.Hair);
            e.Graphics.DrawRectangle(pen, 0, 0, _logPanel.Width - 1, _logPanel.Height - 1);
        };

        _log.Multiline   = true;
        _log.ReadOnly    = true;
        _log.BorderStyle = BorderStyle.None;
        _log.BackColor   = Ui.Void;
        _log.ForeColor   = Ui.Ash;
        _log.Font        = Ui.MicroFont;
        _log.ScrollBars  = ScrollBars.Vertical;
        _log.Location    = new Point(S(12), S(10));
        _log.Anchor      = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom;
        _log.Size        = new Size(_logPanel.Width - S(24), _logPanel.Height - S(20));

        _logPanel.Controls.Add(_log);

        _pages[1].Controls.AddRange(new Control[]
        {
            title, note, _desktop, _startMenu, _launch, _close, _logPanel,
        });

        // ---- result

        _resultTitle.Location    = new Point(S(44), S(46));
        _resultTitle.Font        = Ui.DisplayBig;
        _resultTitle.ForeColor   = Ui.Bone;
        _resultTitle.BackColor   = Ui.Ink;
        _resultTitle.AutoSize    = true;
        _resultTitle.UseMnemonic = false;

        _resultLine.Location    = new Point(S(44), S(112));
        _resultLine.Font        = Ui.BodySmall;
        _resultLine.ForeColor   = Ui.Ash;
        _resultLine.BackColor   = Ui.Ink;
        _resultLine.AutoSize    = true;
        _resultLine.UseMnemonic = false;
        _resultLine.MaximumSize = new Size(S(672), 0);

        _resultNote.Location    = new Point(S(44), S(196));
        _resultNote.Font        = Ui.MicroFont;
        _resultNote.ForeColor   = Ui.Ash;
        _resultNote.BackColor   = Ui.Ink;
        _resultNote.AutoSize    = true;
        _resultNote.UseMnemonic = false;

        _pages[2].Controls.AddRange(new Control[] { _resultTitle, _resultLine, _resultNote });
    }

    private Label Heading(int top, string text) => new()
    {
        Text        = text,
        Font        = Ui.DisplayBig,
        ForeColor   = Ui.Bone,
        BackColor   = Ui.Ink,
        AutoSize    = true,
        UseMnemonic = false,
        MaximumSize = new Size(S(W - 88), 0),
        Location    = new Point(S(44), S(top)),
    };

    private Label Body(int top, string text) => new()
    {
        Text        = text,
        Font        = Ui.BodySmall,
        ForeColor   = Ui.Ash,
        BackColor   = Ui.Ink,
        AutoSize    = true,
        UseMnemonic = false,
        MaximumSize = new Size(S(W - 88), 0),
        Location    = new Point(S(44), S(top)),
    };

    // -------------------------------------------------------------------- flow

    private void Next()
    {
        if (_busy) return;

        switch (_step)
        {
            case 0:
                if (!CheckFolder()) return;
                Go(1);
                return;

            case 1:
                RunInstall();
                return;

            default:
                Close();
                return;
        }
    }

    private static readonly string[] Kickers = { "FIND", "INSTALL", "DONE" };

    private void Go(int step)
    {
        step = Math.Clamp(step, 0, 2);

        _step = step;
        _rail.At = step;

        for (int i = 0; i < _pages.Length; i++)
        {
            _pages[i].Visible = i == step;
            _kicks[i].Text    = Ui.Spaced(Kickers[i]);
        }

        _cancel.Visible  = step == 0;
        _back.Visible    = step == 1;
        _details.Visible = step == 1 && !_busy;
        _next.Visible    = step < 2;
        _next.Text       = step == 0 ? "Continue" : "Install";

        _pill.Step = step switch { 0 => "Find", 1 => "Install", _ => "Done" };

        if (step == 1)
        {
            _desktop.Visible   = true;
            _startMenu.Visible = true;
            _launch.Visible    = true;
            _close.Visible     = true;
            _logPanel.Visible  = false;
            _details.Text      = "Details";
        }

        SetStatus("Ready", Ui.Ash);

        Invalidate(true);
        Update();
    }

    private void SetStatus(string text, Color color)
    {
        _status.Text      = text;
        _status.ForeColor = color == Ui.Ash ? Ui.Ash : Color.FromArgb(198, 201, 204);
        _dot.BackColor    = color;
    }

    private void ToggleDetails()
    {
        var show = !_logPanel.Visible;

        _logPanel.Visible  = show;
        _desktop.Visible   = !show;
        _startMenu.Visible = !show;
        _launch.Visible    = !show;
        _close.Visible     = !show;
        _details.Text      = show ? "Hide" : "Details";

        Invalidate(true);
        Update();
    }

    // --------------------------------------------------------------- detection

    private void AutoDetect()
    {
        var asked  = _startDir is not null && _startDir.Trim().Length > 0;
        var folder = asked ? _startDir!.Trim() : Installer.DetectShell() ?? Installer.DefaultFolder;

        _field.Input.Text = folder;
        _loading = false;

        // Let the box describe whatever it landed on: an install, or a folder
        // the setup will create. Nothing goes red on the first render.
        CheckFolder();
    }

    private void Browse()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description            = "Pick the folder that holds NotchPixel.exe",
            UseDescriptionForTitle = true,
            ShowNewFolderButton    = false,
        };

        var current = _field.Input.Text.Trim();
        if (current.Length > 0 && Directory.Exists(current)) dlg.SelectedPath = current;

        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _field.Input.Text = dlg.SelectedPath;
            CheckFolder();
        }
    }

    private bool CheckFolder()
    {
        var dir = _field.Input.Text.Trim();

        // The first render puts a default in the box; a default that is not
        // there yet is not an error, so nothing goes red until the user acts.
        if (_loading)
        {
            _found.Text = "";
            _effective  = File.Exists(Path.Combine(dir, "NotchPixel.exe")) && dir.Length > 0 ? dir : "";
            SetStatus("Ready", Ui.Ash);
            return _effective.Length > 0;
        }

        if (dir.Length == 0)
        {
            _found.Text = "";
            _effective  = "";
            if (_step == 0) SetStatus("Ready", Ui.Ash);
            return false;
        }

        if (!File.Exists(Path.Combine(dir, "NotchPixel.exe")))
        {
            // A fresh install is the normal case for a setup that carries the
            // shell: an empty or missing folder is where it goes.
            var empty = !Directory.Exists(dir) ||
                        !Directory.EnumerateFileSystemEntries(dir).Any();

            if (Payload.HasShell && empty)
            {
                _effective       = dir;
                _found.Text      = "Miso is not here yet. The setup installs it.";
                _found.ForeColor = Ui.Ash;

                if (_step == 0) SetStatus("Ready", Ui.Cat);
                return true;
            }

            _found.Text      = Directory.Exists(dir)
                ? "There is no NotchPixel.exe in that folder."
                : "That folder does not exist.";
            _found.ForeColor = Ui.Bad;
            _effective       = "";

            if (_step == 0) SetStatus("Not found", Ui.Bad);
            return false;
        }

        if (Installer.CanWrite(dir))
        {
            _effective       = dir;
            _found.Text      = "Miso found. The cat goes here.";
            _found.ForeColor = Ui.Ash;
        }
        else
        {
            // Program Files, which is the default. Writable from the install
            // step, where rights are asked for once.
            _effective       = dir;
            _found.Text      = "Miso found. Administrator rights are needed here.";
            _found.ForeColor = Ui.Ash;
        }

        if (_step == 0) SetStatus("Ready", Ui.Cat);
        return true;
    }

    private void Render()
    {
        if (_step == 1 && _next.Visible) _next.Enabled = !_busy;
    }

    // ----------------------------------------------------------------- install

    private async void RunInstall()
    {
        if (_busy) return;

        var folder = _field.Input.Text.Trim();

        if (!CheckFolder() || _effective.Length == 0)
        {
            Go(0);
            return;
        }

        _busy = true;

        _back.Enabled    = false;
        _next.Enabled    = false;
        _details.Visible = false;

        _pill.Busy  = true;
        _pill.Stage = "Starting";

        SetStatus("Starting", Ui.Cat);

        var logFile = new Action<string>(line => Post(() =>
        {
            _log.AppendText(line + Environment.NewLine);
        }));

        var stage = new Action<string>(text => Post(() =>
        {
            _pill.Stage = text;
            SetStatus(text, Ui.Cat);
        }));

        var error = "";

        try
        {
            if (!Installer.CanWrite(folder))
            {
                // Program Files needs rights this process does not have. The
                // same executable runs the install again, elevated, and the
                // wizard reports what came back.
                stage("Administrator rights");

                logFile($"  '{folder}' needs administrator rights");

                // The elevated pass writes only; this process starts the app
                // afterwards so NotchPixel does not inherit administrator rights.
                var relaunch = SilentArguments(folder, includeLaunch: false);
                var code = await Task.Run(() => Installer.RunElevated(relaunch, logFile));

                if (code != 0)
                    throw new InstallException(
                        "The install did not finish. Run the setup as administrator and try again.");

                if (_launch.Checked)
                {
                    stage("Starting the pet");
                    await Task.Run(() => Installer.Launch(folder, logFile));
                }
            }
            else
            {
                await Task.Run(() => Installer.Install(
                    folder,
                    desktop:    _desktop.Checked,
                    startMenu:  _startMenu.Checked,
                    launch:     _launch.Checked,
                    closeShell: _close.Checked,
                    logFile,
                    stage));
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Debug.WriteLine(ex);
        }
        finally
        {
            _busy = false;
            _back.Enabled = true;
            _next.Enabled = true;

            _pill.Busy  = false;
            _pill.Stage = "";

            Payload.Cleanup();
        }

        ShowResult(error.Length == 0, error);
    }

    /// <summary>
    /// Arguments that repeat this wizard's choices for an elevated, silent run.
    /// The elevated pass never starts NotchPixel: the wizard does that itself,
    /// without rights, so the app does not inherit them.
    /// </summary>
    private string SilentArguments(string folder, bool includeLaunch = true)
    {
        var parts = new List<string>
        {
            "/elevated",
            "/silent",
            $"/dir:\"{folder}\"",
            _desktop.Checked   ? "/desktop"     : "/nodesktop",
            _startMenu.Checked ? "/startmenu"   : "/nostartmenu",
            _launch.Checked && includeLaunch ? "/launch" : "/nolaunch",
            _close.Checked     ? "/close"       : "/noclose",
        };

        return string.Join(" ", parts);
    }

    private void Post(Action action)
    {        if (IsDisposed) return;

        try
        {
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private void ShowResult(bool ok, string error)
    {
        if (ok)
        {
            _resultTitle.Text      = "Installed";
            _resultTitle.ForeColor = Ui.Bone;
            _resultLine.Text       = "Hover the notch, then click the cat.";
            _resultNote.Text       = "";
            _logPanel.Visible      = false;
            _pages[2].Controls.Remove(_logPanel);
        }
        else
        {
            _resultTitle.Text      = "Stopped";
            _resultTitle.ForeColor = Ui.Bad;
            _resultLine.Text       = error;
            _resultNote.Text       = "Nothing in Miso was changed. Try again.";

            // A failure is the one time the log earns its place without a click.
            _pages[2].Controls.Add(_logPanel);
            _logPanel.Location = new Point(S(44), S(150));
            _logPanel.Size     = new Size(S(672), S(104));
            _logPanel.Visible  = true;
            _logPanel.BringToFront();

            _resultNote.Location = new Point(S(44), S(258));
        }

        Go(2);

        _next.Visible    = false;
        _back.Visible    = false;
        _details.Visible = false;

        _cancel.Text     = "Close";
        _cancel.Kind     = ok ? Ui.Kind.Primary : Ui.Kind.Ghost;
        _cancel.Width    = _next.Width;
        _cancel.Location = new Point(S(W) - S(44) - _cancel.Width, _cancel.Top);
        _cancel.Visible  = true;

        SetStatus(ok ? "Done" : "Stopped", ok ? Ui.Cat : Ui.Bad);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true;
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        Payload.Cleanup();
    }
}
