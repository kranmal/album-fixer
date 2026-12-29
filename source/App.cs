using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AlbumFixer
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first; EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\AlbumFixerShow", out first);
            if (!first) { if (!args.Contains("/tray")) show.Set(); return; }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            var f = new MainForm(AppDomain.CurrentDomain.BaseDirectory, args.Contains("/tray"));
            var h = f.Handle;
            ThreadPool.RegisterWaitForSingleObject(show, delegate { try { f.BeginInvoke((Action)f.Reveal); } catch (InvalidOperationException) { } }, null, -1, false);
            Application.Run(f); GC.KeepAlive(show);
        }
    }

    public class MainForm : Form
    {
        readonly string data; readonly Settings set; readonly bool preview; bool startHidden, busy, quitting, loading, pending;
        string UndoDir { get { return Path.Combine(data, "Undo"); } }
        ScanResult scan;
        readonly Label folder = new Label(), headline = new Label(), note = new Label();
        readonly Button change = new Button(), check = new Button(), fix = new Button(), undo = new Button(), mixes = new Button();
        readonly CheckBox auto = new CheckBox(); readonly ListView list = new ListView(); readonly ProgressBar bar = new ProgressBar();
        readonly NotifyIcon tray = new NotifyIcon(); readonly System.Windows.Forms.Timer quiet = new System.Windows.Forms.Timer { Interval = 45000 };
        FileSystemWatcher watcher;

        public MainForm(string dataDir, bool hidden, bool previewOnly = false)
        {
            data = dataDir; startHidden = hidden; preview = previewOnly; set = Settings.Load(Path.Combine(data, "settings.txt"));
            Text = "Album Fixer"; Font = new Font("Segoe UI", 10f); AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.White; ForeColor = Color.FromArgb(28, 32, 38); StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch (ArgumentException) { }

            var t = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 16), ColumnCount = 1, RowCount = 7 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 7; i++) t.RowStyles.Add(i == 3 ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));

            var top = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            folder.AutoSize = false; folder.Dock = DockStyle.Fill; folder.AutoEllipsis = true; folder.TextAlign = ContentAlignment.MiddleLeft; folder.Margin = new Padding(0);
            Style(change, "Change folder…", false); top.Controls.Add(folder, 0, 0); top.Controls.Add(change, 1, 0); t.Controls.Add(top, 0, 0);

            headline.AutoSize = true; headline.Font = new Font("Segoe UI Semibold", 15f); headline.Margin = new Padding(0, 14, 0, 2); t.Controls.Add(headline, 0, 1);
            note.AutoSize = true; note.ForeColor = Color.FromArgb(90, 98, 110); note.Margin = new Padding(0, 0, 0, 10); t.Controls.Add(note, 0, 2);

            list.Dock = DockStyle.Fill; list.View = View.Details; list.FullRowSelect = true; list.ShowItemToolTips = true; list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            list.BorderStyle = BorderStyle.FixedSingle; list.Margin = new Padding(0); list.AccessibleName = "Albums to fix";
            list.Columns.Add("Album"); list.Columns.Add("Album artist"); list.Columns.Add("Songs", 60, HorizontalAlignment.Right); list.Columns.Add("What is wrong");
            list.Resize += delegate { SizeColumns(); }; t.Controls.Add(list, 0, 3);

            bar.Dock = DockStyle.Fill; bar.Height = 6; bar.Margin = new Padding(0, 8, 0, 0); bar.Visible = false; t.Controls.Add(bar, 0, 4);

            var b = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 12, 0, 0), WrapContents = true, Dock = DockStyle.Fill };
            Style(fix, "Fix albums", true); Style(check, "Check again", false); Style(mixes, "Mix folders…", false); Style(undo, "Undo last fix", false);
            b.Controls.AddRange(new Control[] { fix, check, mixes, undo }); t.Controls.Add(b, 0, 5);

            auto.Text = "Fix new downloads automatically, and start with Windows"; auto.AutoSize = true; auto.Margin = new Padding(2, 12, 0, 0); t.Controls.Add(auto, 0, 6);
            Controls.Add(t); float z; using (var g = CreateGraphics()) z = g.DpiX / 96f; AutoScaleMode = AutoScaleMode.None; ClientSize = new Size((int)(860 * z), (int)(560 * z)); MinimumSize = new Size((int)(660 * z), (int)(440 * z));

            loading = true; auto.Checked = set.Auto; loading = false;
            change.Click += delegate { PickFolder(); }; check.Click += async delegate { await Check(); };
            fix.Click += async delegate { await RunFix(false); }; undo.Click += async delegate { await RunUndo(); };
            mixes.Click += async delegate { if (EditMixes()) await Check(); };
            auto.CheckedChanged += delegate { if (!loading) SetAuto(auto.Checked); };
            quiet.Tick += async delegate { quiet.Stop(); await AutoRun(); };

            var m = new ContextMenuStrip(); m.Items.Add("Open Album Fixer", null, delegate { Reveal(); });
            m.Items.Add("Quit", null, delegate { quitting = true; Close(); });
            tray.ContextMenuStrip = m; tray.Text = "Album Fixer"; tray.Icon = Icon; tray.DoubleClick += delegate { Reveal(); }; tray.BalloonTipClicked += delegate { Reveal(); };
            Show(folder, headline, note);
            if (!preview) { tray.Visible = set.Auto; if (set.Auto) Watch(); }
            if (startHidden && !preview) { if (set.Auto) quiet.Start(); }
        }

        void Show(Label a, Label b, Label c) { a.Text = set.Folder == "" ? "No music folder chosen" : set.Folder; b.Text = "Ready to check"; c.Text = ""; Enable(); }

        static void Style(Button b, string text, bool main)
        {
            b.Text = text; b.AutoSize = true; b.Padding = new Padding(10, 4, 10, 4); b.Margin = new Padding(0, 0, 8, 0); b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = main ? Color.FromArgb(20, 92, 158) : Color.FromArgb(176, 184, 194);
            if (main) { b.BackColor = Color.FromArgb(20, 92, 158); b.ForeColor = Color.White; }
            b.EnabledChanged += delegate { if (main) b.BackColor = b.Enabled ? Color.FromArgb(20, 92, 158) : Color.FromArgb(226, 230, 235); };
        }

        void SizeColumns()
        {
            int w = list.ClientSize.Width; if (w < 100) return;
            list.Columns[0].Width = w * 38 / 100; list.Columns[1].Width = w * 22 / 100; list.Columns[2].Width = w * 9 / 100;
            list.Columns[3].Width = w - w * 38 / 100 - w * 22 / 100 - w * 9 / 100;
        }

        protected override void SetVisibleCore(bool v) { if (startHidden) v = false; base.SetVisibleCore(v); }
        public void Reveal()
        {
            bool was = Visible; startHidden = false; Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate();
            if (!was && !busy) { var ignore = Check(); }
        }
        protected override async void OnShown(EventArgs e) { base.OnShown(e); SizeColumns(); if (!preview && !busy) await Check(); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (preview) { base.OnFormClosing(e); return; }
            if (busy && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; quitting = false; note.Text = "Still working. You can close this in a moment."; return; }
            if (set.Auto && !quitting && e.CloseReason == CloseReason.UserClosing)
            { e.Cancel = true; Hide(); tray.ShowBalloonTip(4000, "Album Fixer is still running", "It will fix new downloads. Right-click its icon here to quit.", ToolTipIcon.Info); return; }
            tray.Visible = false; base.OnFormClosing(e);
        }

        void Enable()
        {
            bool ok = !busy && Directory.Exists(set.Folder);
            change.Enabled = !busy; auto.Enabled = !busy; check.Enabled = ok; mixes.Enabled = ok && scan != null;
            fix.Enabled = ok && scan != null && scan.Changes.Count > 0; undo.Enabled = !busy && Fixer.Runs(UndoDir).Count > 0;
        }
        void Busy(bool on, string head)
        { busy = on; if (head != null) { headline.Text = head; note.Text = ""; } bar.Visible = on; bar.Style = ProgressBarStyle.Marquee; Enable(); }
        Action<int, int> Progress()
        {
            return (i, n) => { if (i % 5 == 0 || i == n) BeginInvoke((Action)delegate { bar.Style = ProgressBarStyle.Continuous; bar.Maximum = n; bar.Value = i; note.Text = i + " of " + n + " songs"; }); };
        }

        public async Task Check(int quietSeconds = 30)
        {
            if (busy) return;
            if (!Directory.Exists(set.Folder)) { scan = null; list.Items.Clear(); headline.Text = "Choose your music folder"; note.Text = set.Folder == "" ? "" : "That folder can't be found."; Enable(); return; }
            Busy(true, "Checking your music…"); string err = null;
            try { scan = await Task.Run(() => Fixer.Scan(set.Folder, set, quietSeconds)); } catch (Exception e) { err = e.Message; scan = null; }
            Busy(false, null); Fill(); if (err != null) { headline.Text = "Couldn't check the folder"; note.Text = err; }
            Enable();
        }

        void Fill()
        {
            list.BeginUpdate(); list.Items.Clear(); if (scan == null) { list.EndUpdate(); return; }
            foreach (var c in scan.Changes)
                list.Items.Add(new ListViewItem(new[] { c.Album, c.AlbumArtist, c.Songs.Count.ToString(), c.Why }) { ToolTipText = string.Join("\n", c.Songs.Take(15).Select(s => Path.GetFileName(s.Path))) + (c.Songs.Count > 15 ? "\n…" : "") });
            foreach (var s in scan.Skipped) list.Items.Add(new ListViewItem(new[] { s, "", "", "Skipped" }) { ForeColor = Color.FromArgb(90, 98, 110), ToolTipText = s });
            list.EndUpdate(); SizeColumns();
            int n = scan.Changes.Sum(c => c.Songs.Count);
            headline.Text = n > 0 ? Count(scan.Changes.Count, "album needs", "albums need") + " fixing" : scan.Songs.Count == 0 ? "No songs to check" : "All albums are fine";
            note.Text = Count(scan.Songs.Count, "song", "songs") + " in " + Count(scan.Albums, "album", "albums") + (n > 0 ? ", " + n + " to change" : "")
                + (scan.Skipped.Count > 0 ? ", " + scan.Skipped.Count + " skipped" : "") + (scan.Waiting > 0 ? ", " + scan.Waiting + " just added or changed (check again in a minute)" : "") + ".";
        }
        static string Count(int n, string one, string many) { return n + " " + (n == 1 ? one : many); }

        async Task RunFix(bool quietly)
        {
            if (busy || scan == null || scan.Changes.Count == 0) return;
            int albums = scan.Changes.Count; var s = scan; Busy(true, "Fixing albums…"); FixResult r = null; string err = null;
            try
            {
                foreach (var m in s.Mixes) set.Mix.Add(m); set.Save();
                r = await Task.Run(() => Fixer.Fix(s, UndoDir, Progress()));
            }
            catch (Exception e) { err = e.Message; }
            Busy(false, null); await Check(0);
            if (err != null) { headline.Text = "The fix stopped early"; note.Text = err; }
            else if (r.Problems.Count > 0) { headline.Text = "Fixed " + Count(r.Done, "song", "songs") + ", but " + r.Problems.Count + " could not be changed"; note.Text = r.Problems[0]; }
            else { headline.Text = "Fixed " + Count(r.Done, "song", "songs") + " in " + Count(albums, "album", "albums"); note.Text = "Now copy the folder to your player again and rescan its library."; }
            if (quietly && !Visible) tray.ShowBalloonTip(6000, "Album Fixer", headline.Text + ". " + (err == null && r.Problems.Count == 0 ? "Copy them to your player when you're ready." : "Open the app to see why."), ToolTipIcon.Info);
        }

        async Task RunUndo()
        {
            if (busy) return;
            if (MessageBox.Show(this, "Put the album tags back to how they were before the last fix?" + (set.Auto ? "\n\nThis also turns off automatic fixing." : ""), "Undo last fix", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            if (set.Auto) { loading = true; auto.Checked = false; loading = false; SetAuto(false); }
            Busy(true, "Undoing…"); FixResult r = null; string err = null;
            try { r = await Task.Run(() => Fixer.UndoLast(UndoDir, Progress())); } catch (Exception e) { err = e.Message; }
            Busy(false, null); await Check(0);
            headline.Text = err != null ? "The undo stopped early" : "Put back " + Count(r.Done, "song", "songs") + (r.Problems.Count > 0 ? ", " + r.Problems.Count + " left alone" : "");
            if (err != null) note.Text = err; else if (r.Problems.Count > 0) note.Text = r.Problems[0];
        }

        async void PickFolder()
        {
            using (var d = new FolderBrowserDialog { Description = "Choose your music folder", SelectedPath = set.Folder, ShowNewFolderButton = false })
                if (d.ShowDialog(this) == DialogResult.OK)
                { set.Folder = d.SelectedPath; set.Save(); folder.Text = set.Folder; if (set.Auto) Watch(); await Check(); }
        }

        bool EditMixes()
        {
            using (var f = new Form { Text = "Mix folders", Font = Font, BackColor = BackColor, ClientSize = new Size(460, 480), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, AutoScaleDimensions = new SizeF(96, 96), AutoScaleMode = AutoScaleMode.Dpi })
            {
                var l = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.None, IntegralHeight = false };
                foreach (var d in Directory.GetDirectories(set.Folder).Select(Path.GetFileName).OrderBy(x => x)) l.Items.Add(d, scan.Mixes.Contains(d, StringComparer.OrdinalIgnoreCase));
                var h = new Label { Dock = DockStyle.Top, Height = 64, Padding = new Padding(12), Text = "Tick playlists and mixes. Every song in a ticked folder shows as one album named after the folder." };
                var p = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, Padding = new Padding(12, 10, 4, 8), FlowDirection = FlowDirection.RightToLeft };
                var ok = new Button { DialogResult = DialogResult.OK }; Style(ok, "Save", true); var no = new Button { DialogResult = DialogResult.Cancel }; Style(no, "Cancel", false);
                p.Controls.Add(ok); p.Controls.Add(no); var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 0) }; pad.Controls.Add(l);
                f.Controls.Add(pad); f.Controls.Add(h); f.Controls.Add(p); f.AcceptButton = ok; f.CancelButton = no;
                if (f.ShowDialog(this) != DialogResult.OK) return false;
                for (int i = 0; i < l.Items.Count; i++)
                {
                    string n = (string)l.Items[i];
                    if (l.GetItemChecked(i)) { set.Mix.Add(n); set.NotMix.Remove(n); } else if (set.Mix.Remove(n) || scan.Mixes.Contains(n)) set.NotMix.Add(n);
                }
                set.Save(); return true;
            }
        }

        // Automatic mode: wait until the folder has been quiet for 45 seconds, then fix.
        void Watch()
        {
            if (watcher != null) { watcher.Dispose(); watcher = null; }
            if (!set.Auto || !Directory.Exists(set.Folder)) return;
            watcher = new FileSystemWatcher(set.Folder) { IncludeSubdirectories = true, SynchronizingObject = this, InternalBufferSize = 65536, NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size };
            FileSystemEventHandler h = delegate { Nudge(); };
            watcher.Created += h; watcher.Changed += h; watcher.Renamed += delegate { Nudge(); }; watcher.Error += delegate { Nudge(); }; watcher.EnableRaisingEvents = true;
        }
        void Nudge() { if (busy) { pending = true; return; } quiet.Stop(); quiet.Start(); }
        async Task AutoRun()
        {
            if (!set.Auto) return; if (busy) { quiet.Start(); return; }
            await Check(); int waiting = scan == null ? 0 : scan.Waiting;
            if (scan != null && scan.Changes.Count > 0 && waiting == 0) await RunFix(true);
            if (waiting > 0 || pending) { pending = false; quiet.Stop(); quiet.Start(); }
        }

        void SetAuto(bool on)
        {
            try { Startup(on); set.Auto = on; set.Save(); }
            catch (Exception e) { MessageBox.Show(this, "Couldn't change that setting: " + e.Message, Text); loading = true; auto.Checked = set.Auto; loading = false; return; }
            tray.Visible = on; Watch(); if (on) { quiet.Stop(); quiet.Start(); } else quiet.Stop();
        }
        public static string StartupLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Album Fixer.lnk"); } }
        public static void Startup(bool on)
        {
            if (!on) { if (File.Exists(StartupLink)) File.Delete(StartupLink); return; }
            string exe = Assembly.GetExecutingAssembly().Location; dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic k = sh.CreateShortcut(StartupLink); k.TargetPath = exe; k.Arguments = "/tray"; k.WorkingDirectory = Path.GetDirectoryName(exe); k.Save();
        }
    }
}
