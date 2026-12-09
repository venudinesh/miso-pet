using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Miso.Setup;

/// <summary>
/// The uninstall page: the same window as the installer, one page, one question.
/// </summary>
internal sealed class UninstallForm : Ui.UiWindow
{
    private const int W = 640;
    private const int H = 420;

    private const int HeadBand = 95;
    private const int FootBand = 320;

    private readonly Ui.UiPill  _pill = new();
    private readonly Ui.CatMark _mark = new();
    private readonly Label     _wordmark = new();
    private readonly Label     _kicker = new();
    private readonly Label     _title = new();
    private readonly Label     _where = new();
    private readonly Label     _status = new();
    private readonly Panel     _dot = new();

    private readonly Ui.UiCheck _data = new("Also delete the saved pet data");
    private readonly Ui.UiButton _go;
    private readonly Ui.UiButton _close;
    private readonly Ui.UiButton _details;

    private readonly Panel   _logPanel = new();
    private readonly TextBox _log = new();

    private readonly string _target;
    private bool _busy;
    private bool _done;

    public UninstallForm(string target)
    {
        _target = target;

        Text       = "Uninstall Miso";
        ClientSize = new Size(S(W), S(H));

        _go      = new Ui.UiButton("Remove", Ui.Kind.Primary);
        _close   = new Ui.UiButton("Cancel", Ui.Kind.Ghost);
        _details = new Ui.UiButton("Details", Ui.Kind.Quiet);

        Build();

        _go.Click      += (_, _) => Run();
        _close.Click   += (_, _) => { if (!_busy) Close(); };
        _details.Click += (_, _) => ToggleDetails();

        AcceptButton = _go;
        CancelButton = _close;

        Ui.NoMnemonic(this);
    }

    private int S(double v) => Ui.Px(this, v);

    private void Build()
    {
        _pill.Location = new Point((S(W) - S(220)) / 2, 0);
        _pill.Size     = new Size(S(220), S(32));
        _pill.Step     = "Remove";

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

        var rule = new Panel
        {
            BackColor = Ui.Hair,
            Location  = new Point(0, S(92)),
            Size      = new Size(S(W), S(3)),
        };

        var footRule = new Panel
        {
            BackColor = Ui.Hair,
            Location  = new Point(0, S(FootBand)),
            Size      = new Size(S(W), 1),
        };

        _kicker.Text        = Ui.Spaced("REMOVE");
        _kicker.Font        = Ui.MicroFont;
        _kicker.ForeColor   = Ui.Cat;
        _kicker.BackColor   = Ui.Ink;
        _kicker.AutoSize    = true;
        _kicker.UseMnemonic = false;
        _kicker.Location    = new Point(S(44), S(HeadBand + 22));

        _title.Text        = "Remove the pet?";
        _title.Font        = Ui.DisplayBig;
        _title.ForeColor   = Ui.Bone;
        _title.BackColor   = Ui.Ink;
        _title.AutoSize    = true;
        _title.UseMnemonic = false;
        _title.Location    = new Point(S(44), S(HeadBand + 40));

        _where.Text         = _target;
        _where.Font         = Ui.MicroFont;
        _where.ForeColor    = Ui.Ash;
        _where.BackColor    = Ui.Ink;
        _where.AutoSize     = false;
        _where.AutoEllipsis = true;
        _where.UseMnemonic  = false;
        _where.Location     = new Point(S(44), S(HeadBand + 100));
        _where.Size         = new Size(S(W - 88), S(18));

        _data.Location = new Point(S(44), S(HeadBand + 136));
        _data.Checked  = false;

        _logPanel.Location  = new Point(S(44), S(HeadBand + 128));
        _logPanel.Size      = new Size(S(W - 88), S(140));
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

        _dot.Size      = new Size(S(7), S(7));
        _dot.BackColor = Ui.Ash;
        _dot.Location  = new Point(S(44), S(FootBand) + S(47));

        _status.Text        = "Ready";
        _status.Font        = Ui.BodySmall;
        _status.ForeColor   = Ui.Ash;
        _status.BackColor   = Ui.Ink;
        _status.AutoSize    = true;
        _status.UseMnemonic = false;
        _status.Location    = new Point(S(60), S(FootBand) + S(42));

        var y = S(FootBand) + (S(100) - S(36)) / 2;

        _go.Location      = new Point(S(W) - S(44) - _go.Width, y);
        _close.Location   = new Point(_go.Left - S(12) - _close.Width, y);
        _details.Location = new Point(_close.Left - S(12) - _details.Width, y);

        Controls.AddRange(new Control[]
        {
            _pill, _mark, _wordmark, close, rule, footRule,
            _kicker, _title, _where, _data, _logPanel,
            _dot, _status, _details, _close, _go,
        });

        _data.BringToFront();
    }

    private void ToggleDetails()
    {
        var show = !_logPanel.Visible;

        _logPanel.Visible = show;
        _data.Visible     = !show;
        _where.Visible    = !show;
        _details.Text     = show ? "Hide" : "Details";

        Invalidate(true);
        Update();
    }

    private void SetStatus(string text, Color color)
    {
        _status.Text      = text;
        _status.ForeColor = color == Ui.Ash ? Ui.Ash : Color.FromArgb(198, 201, 204);
        _dot.BackColor    = color;
    }

    private async void Run()
    {
        if (_busy || _done) return;

        _busy = true;

        _go.Enabled      = false;
        _close.Enabled   = false;
        _details.Visible = false;

        _pill.Busy  = true;
        _pill.Stage = "Starting";

        SetStatus("Starting", Ui.Cat);

        var logFile = new Action<string>(line => Post(() => _log.AppendText(line + Environment.NewLine)));
        var stage   = new Action<string>(text => Post(() => { _pill.Stage = text; SetStatus(text, Ui.Cat); }));

        var error = "";

        try
        {
            await Task.Run(() => Installer.Uninstall(_target, _data.Checked, logFile, stage,
                                                     deferSelfRemoval: true));
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            _busy = false;

            _pill.Busy  = false;
            _pill.Stage = "";

            _go.Enabled    = true;
            _close.Enabled = true;
        }

        _done = true;

        if (error.Length == 0)
        {
            _title.Text      = "Removed";
            _where.Text      = "The shell is back to stock.";
            _where.ForeColor = Ui.Ash;
            _kicker.Text     = Ui.Spaced("DONE");
            _pill.Step       = "Done";
            _close.Kind      = Ui.Kind.Primary;
            SetStatus("Done", Ui.Cat);
        }
        else
        {
            _title.Text      = "Stopped";
            _title.ForeColor = Ui.Bad;
            _where.Text      = error;
            _where.ForeColor = Ui.Bad;
            SetStatus("Stopped", Ui.Bad);

            _logPanel.Visible = true;
            _logPanel.BringToFront();
            _details.Visible  = false;
        }

        _data.Visible = false;

        _go.Visible       = false;
        _details.Visible  = false;
        _close.Text       = "Close";
        _close.Width      = _go.Width;
        _close.Location   = new Point(_go.Left, _close.Top);

        Invalidate(true);
        Update();
    }

    private void Post(Action action)
    {
        if (IsDisposed) return;

        try
        {
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    /// <summary>
    /// The folder to uninstall from. The uninstaller lives in its own folder
    /// inside the NotchPixel folder, so the target is that folder's parent; a
    /// caller that passes a folder gets it as it is.
    /// </summary>
    public static string ResolveTarget(string? asked)
    {
        if (!string.IsNullOrWhiteSpace(asked) && Directory.Exists(asked)) return asked!;

        var dir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

        var parent = Path.GetDirectoryName(dir);
        if (parent is not null
            && string.Equals(Path.GetFileName(dir), Installer.PetFolder, StringComparison.OrdinalIgnoreCase)
            && File.Exists(Path.Combine(parent, "NotchPixel.exe")))
            return parent;

        return dir.TrimEnd(Path.DirectorySeparatorChar);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true;
            return;
        }

        base.OnFormClosing(e);

        // The page is going away; now the executable can go too.
        Installer.FinishSelfRemoval();
    }
}
