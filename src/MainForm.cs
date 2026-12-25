// VAG M73 Cluster Tool - main window
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Ports;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("VAG M73 Cluster Tool")]
[assembly: AssemblyProduct("VAG M73 Cluster Tool")]
[assembly: AssemblyVersion("2.5.0.0")]

class MainForm : Form
{
    const string Name_ = "VAG M73 Cluster Tool", Version_ = "2.5", Dash = "\u2014";
    const int W = 620, Pad = 28, H = 610, LogH = 190;

    readonly PortButton port = new PortButton();
    readonly FlatButton btIdent, btRead, btSave, btOpen, btApply, btRewrite, btFinish;
    readonly Label source, vPart, vSoft, vKm, vCoding, vFlash, status;
    readonly OptionBox[] boxes = new OptionBox[3];      // needle sweep, needle lighting, trip computer
    readonly Label[] states = new Label[3];
    readonly StatusDot[] dots = new StatusDot[3];
    readonly TextLink lkEeprom;
    readonly ThinBar bar = new ThinBar();
    readonly TextBox log = new TextBox();
    readonly ToolTip tips = new ToolTip();
    readonly StringBuilder report = new StringBuilder();
    readonly string folder;
    ClusterInfo info;
    Thread worker;
    volatile Engine engine;

    [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint f);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    static int S(float v) { return Theme.S(v); }

    // ------------------------------------------------------------------ layout
    Label Lab(string t, int x, int y, int w, int h, Font f, Color c)
    {
        Label l = new Label();
        l.Text = t; l.Font = f; l.ForeColor = c; l.AutoEllipsis = true; l.UseMnemonic = false;
        l.TextAlign = ContentAlignment.MiddleLeft; l.SetBounds(S(x), S(y), S(w), S(h));
        Controls.Add(l);
        return l;
    }
    FlatButton Tile(string t, string hint, string tip, int col, EventHandler h)
    {
        const int gap = 10, w = (W - 2 * Pad - 3 * gap) / 4;
        FlatButton b = new FlatButton();
        b.Text = t; b.Font = Theme.Bold(14); b.Hint = hint; b.HintFont = Theme.Regular(12);
        b.SetBounds(S(Pad + col * (w + gap)), S(88), S(w), S(56)); b.Click += h;
        tips.SetToolTip(b, tip);
        Controls.Add(b);
        return b;
    }
    // buttons that write, on the "Options" line; "right" is the distance from the right edge
    FlatButton HeadButton(string t, int right, bool primary, string tip, MethodInvoker h)
    {
        FlatButton b = new FlatButton();
        b.Text = t; b.Font = Theme.Regular(13.5f); b.Primary = primary;
        int w = TextRenderer.MeasureText(t, b.Font).Width + S(24);
        b.SetBounds(S(W - Pad - right) - w, S(354), w, S(32)); b.Click += delegate { h(); }; b.Visible = false;
        tips.SetToolTip(b, tip); Controls.Add(b);
        return b;
    }
    TextLink Link(string t, int right, int y, MethodInvoker h)
    {
        TextLink l = new TextLink();
        l.Text = t; l.Font = Theme.Regular(12.5f);
        int w = TextRenderer.MeasureText(t, l.Font).Width + S(6);
        l.SetBounds(S(right) - w, S(y), w, S(22)); l.Click += delegate { h(); };
        Controls.Add(l);
        return l;
    }
    void Line(int y) { Rule r = new Rule(); r.SetBounds(S(Pad), S(y), S(W - 2 * Pad), Math.Max(1, S(1))); Controls.Add(r); }
    Label Row(string name, int y)
    {
        Lab(name, Pad, y, 130, 24, Theme.Regular(13.5f), Theme.Soft);
        return Lab(Dash, Pad + 136, y, W - 2 * Pad - 136, 24, Theme.Regular(13.5f), Theme.Text);
    }

    void Option(int i, string name, string hint, int y)
    {
        OptionBox b = new OptionBox();
        b.Text = name; b.Font = Theme.Regular(14); b.Hint = hint; b.HintFont = Theme.Regular(12.5f); b.Enabled = false;
        b.SetBounds(S(Pad), S(y), S(420), S(42)); b.CheckedChanged += delegate { ShowApply(); };
        Controls.Add(b); boxes[i] = b;
        StatusDot d = new StatusDot(); d.SetBounds(S(W - Pad - 122), S(y + 16), S(9), S(9)); d.Visible = false; Controls.Add(d); dots[i] = d;
        states[i] = Lab(Dash, W - Pad - 106, y + 8, 106, 24, Theme.Regular(13.5f), Theme.Soft);
    }

    MainForm(string com)
    {
        folder = PickFolder();
        Text = Name_;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Theme.Back; ForeColor = Theme.Text; Font = Theme.Regular(13.5f);
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(W), S(H));
        AllowDrop = true;
        tips.AutoPopDelay = 15000;

        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png"))
        {
            PictureLogo logo = new PictureLogo(new Bitmap(s)); logo.SetBounds(S(Pad), S(22), S(44), S(44)); Controls.Add(logo);
        }
        Lab(Name_, Pad + 58, 20, 300, 28, Theme.Bold(20), Theme.Text);
        Lab("Magneti Marelli M73 instrument clusters", Pad + 58, 46, 320, 20, Theme.Regular(12.5f), Theme.Soft);
        port.Font = Theme.Regular(13.5f); port.SetBounds(S(W - Pad - 104), S(29), S(104), S(30)); port.List = Ports; Controls.Add(port);
        tips.SetToolTip(port, "Serial port of the diagnostic cable");

        btIdent = Tile("Identify", "Read only, 5 s", "Asks the cluster for its part number, coding and WSC.\nNothing is loaded and it does not restart. Works on any KW1281 cluster.", 0,
            delegate { Run("identify", delegate(Engine e) { return e.Identify(); }); });
        btRead = Tile("Read options", "Read only, 10 s", "Shows the mileage, the state of the flash and the installed options. About 10 seconds.\nRead only. The cluster restarts at the end. Its EEPROM is saved in the Backups folder.\n8D0920900M D56 only.", 1,
            delegate { Run("read", delegate(Engine e) { return e.Read(); }); });
        btSave = Tile("Full backup", "Read only, 3 min", "Saves the whole memory of the cluster to your computer:\nflash (128 KB) and EEPROM (2 KB), checked against the cluster. Read only.\nAlso works on other M73 clusters with 128 KB of flash.", 2,
            delegate { Run("backup", delegate(Engine e) { return e.Backup(); }); });
        btOpen = Tile("Open a dump", "From this PC", "Opens a 128 KB flash dump and shows the installed options.\nNo car needed. You can also drop the file on this window.", 3, delegate { Browse(false); });

        Line(166);
        Lab("Cluster", Pad, 178, 130, 26, Theme.Bold(15), Theme.Text);
        source = Lab("Nothing loaded", Pad + 136, 178, W - 2 * Pad - 136, 26, Theme.Regular(12.5f), Theme.Soft);
        vPart = Row("Part number", 208);
        vSoft = Row("Software", 232);
        vKm = Row("Mileage", 256);
        vCoding = Row("Coding", 280);
        vFlash = Row("Flash", 304);
        lkEeprom = Link("Open EEPROM file...", W - Pad, 257, delegate { Browse(true); });
        lkEeprom.Visible = false; lkEeprom.BringToFront();

        Line(344);
        Lab("Options", Pad, 356, 130, 26, Theme.Bold(15), Theme.Text);
        Option(0, "Needle sweep", "Both needles sweep when the ignition is turned on", 392);
        Option(1, "Needle lighting", "Needles light up with the ignition, headlights off", 440);
        Option(2, "Trip computer", "Trip button: short press next page, long press reset", 488);
        btApply = HeadButton("Write options...", 0, true, "Writes the ticked options to the cluster. Nothing is erased. You are asked to confirm first.", delegate { Apply(); });
        btRewrite = HeadButton("Erase and rewrite...", 134, false, "Experimental. Erases the options area and writes it again with only the ticked options.\nRemoves leftovers of earlier changes and frees all the option slots.\nFull backup and rehearsal first. You are asked to confirm before each risky step.",
            delegate { int o = Ticked; Run("rewrite", delegate(Engine e) { return e.Rewrite(o); }); });
        btFinish = HeadButton("Finish the rewrite...", 0, true, "A rewrite was interrupted. This finds the cluster and finishes the job.", delegate { Run("resume", delegate(Engine e) { return e.Resume(); }); });
        btFinish.Visible = File.Exists(Engine.Pending(folder));

        Line(544);
        status = Lab("Ignition on, engine off, VCDS closed.", Pad, 554, W - 2 * Pad - 130, 22, Theme.Regular(12.5f), Theme.Soft);
        Link("Backups", W - Pad - 46, 554, OpenFolder);
        Link("Log", W - Pad, 554, ToggleLog);
        bar.SetBounds(S(Pad), S(584), S(W - 2 * Pad), S(3)); Controls.Add(bar);

        log.Multiline = true; log.ReadOnly = true; log.ScrollBars = ScrollBars.Vertical; log.BorderStyle = BorderStyle.None; log.TabStop = false;
        log.BackColor = Color.FromArgb(18, 18, 20); log.ForeColor = Color.FromArgb(190, 190, 197); log.Font = new Font("Consolas", S(12), GraphicsUnit.Pixel);
        log.SetBounds(S(Pad), S(H - 4), S(W - 2 * Pad), S(LogH - 20)); log.Visible = false; Controls.Add(log);

        DragEnter += delegate(object o, DragEventArgs a) { if (!Working && a.Data.GetDataPresent(DataFormats.FileDrop)) a.Effect = DragDropEffects.Copy; };
        DragDrop += delegate(object o, DragEventArgs a) { string[] f = a.Data.GetData(DataFormats.FileDrop) as string[]; if (f != null && f.Length > 0) OpenFiles(f); };
        FormClosing += Closing_;
        string[] all = Ports();
        port.Pick(com ?? (all.Length > 0 ? all[0] : ""));
        ActiveControl = btIdent;
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitle(this); }

    static string PickFolder()
    {
        string d = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Backups");
        try
        {
            Directory.CreateDirectory(d);
            string t = Path.Combine(d, "test.tmp"); File.WriteAllText(t, "x"); File.Delete(t);
            return d;
        }
        catch (Exception)
        {
            d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VAG M73 Cluster Tool");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    // ------------------------------------------------------------------ display
    static bool CanBackUp(ClusterInfo c) { return c.Support == Support.Backup || c.Support == Support.Untested; }

    void ShowInfo()
    {
        ClusterInfo c = info;
        source.Text = c.Source;
        vPart.Text = c.Part == null ? Dash : c.Part + (c.Support == Support.Full ? "" : CanBackUp(c) ? "  (backup only)" : "  (not supported)");
        vPart.ForeColor = c.Support == Support.Full ? Theme.Text : Theme.Amber;
        vSoft.Text = c.Software ?? Dash;
        vKm.Text = c.Km >= 0 ? c.Km.ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ') + " km" : Dash;
        vCoding.Text = c.Coding >= 0 ? c.Coding.ToString("D5") + "  (WSC " + c.Wsc.ToString("D5") + ")" : Dash;
        lkEeprom.Visible = !c.Live && c.Km < 0 && !c.Other;

        string f = Dash;
        if (c.Crc != null)
        {
            List<string> p = new List<string>();
            for (int i = 0; i < 8; i++) if (c.Crc[i] != Firmware.OrigCrc[i]) p.Add(i.ToString());
            f = p.Count == 0 ? "Stock" : (c.State >= 0 ? "Modified by this tool" : "Unknown content") + (p.Count > 1 ? " (pages " : " (page ") + string.Join(", ", p.ToArray()) + ")";
            if (!c.ChipOk) f = "Unexpected chip";
            if (c.Other) f = "Other M73 version, 128 KB";
        }
        vFlash.Text = f;
        vFlash.ForeColor = c.Crc != null && !c.Ok && !c.Other ? Theme.Red : Theme.Text;

        for (int i = 0; i < boxes.Length; i++)
        {
            string t = Dash; Color k = Theme.Off; bool on = c.Options > 0 && (c.Options >> i & 1) != 0;
            if (c.Other) t = "Not available";
            else if (c.Crc != null)
            {
                bool half = c.Table != null && c.Table.Next >= 0 && ((c.Table.Next ^ c.Table.Cur) >> i & 1) != 0;
                if (c.Sweep == Firmware.Sweep.Unknown) { t = "Unknown"; k = Theme.Amber; }
                else if (half || i == 0 && c.Sweep == Firmware.Sweep.Partial) { t = "Incomplete"; k = Theme.Amber; }
                else if (i == 0 && c.Sweep == Firmware.Sweep.Slow) { t = "Old version"; k = Theme.Amber; }
                else if (c.Sweep == Firmware.Sweep.Off) t = "Disabled";
                else if (on) { t = "Installed"; k = Theme.Green; }
                else t = "Not installed";
            }
            states[i].Text = t; states[i].ForeColor = c.Crc != null && !c.Other ? Theme.Text : Theme.Soft;
            dots[i].ForeColor = k; dots[i].Visible = c.Crc != null && !c.Other; dots[i].Invalidate();
            boxes[i].Checked = !c.Other && c.Crc != null && (c.Live ? c.Wanted : Math.Max(0, c.Options)) > 0 && ((c.Live ? c.Wanted : Math.Max(0, c.Options)) >> i & 1) != 0;
        }
        ShowApply();
    }

    bool CanApply { get { return info != null && info.Live && info.Ok && !info.Other && info.Crc != null && info.State != Firmware.Off; } }
    int Ticked { get { return (boxes[0].Checked ? Firmware.SweepOpt : 0) | (boxes[1].Checked ? Firmware.LightOpt : 0) | (boxes[2].Checked ? Firmware.TripOpt : 0); } }
    void ShowApply()
    {
        foreach (OptionBox b in boxes) b.Enabled = CanApply && !Working;
        btApply.Visible = CanApply && Ticked != info.Options;
        btRewrite.Visible = CanApply && Engine.CanRewrite(info);
        btFinish.Visible = !btApply.Visible && !btRewrite.Visible && File.Exists(Engine.Pending(folder));
    }

    void Status(string t, Color c) { status.Text = t; status.ForeColor = c; }
    void ToggleLog()
    {
        log.Visible = !log.Visible;
        if (log.Visible) Theme.DarkScroll(log);
        ClientSize = new Size(S(W), S(log.Visible ? H + LogH : H));
    }
    void OpenFolder() { try { Process.Start(folder); } catch (Exception e) { Box.Info(this, "Cannot open the folder", folder + "\n" + e.Message); } }
    static string[] Ports()
    {
        try { string[] p = SerialPort.GetPortNames(); Array.Sort(p); return p; } catch (Exception) { return new string[0]; }
    }

    // ------------------------------------------------------------------ files
    void Browse(bool eeprom)
    {
        using (OpenFileDialog d = new OpenFileDialog())
        {
            d.Title = eeprom ? "Open the cluster's EEPROM" : "Open a cluster dump";
            d.Filter = "Dumps (*.bin)|*.bin|All files|*.*";
            if (info == null) d.InitialDirectory = folder;
            if (d.ShowDialog(this) != DialogResult.OK) return;
            if (eeprom && info != null && !info.Live) LoadFile(info, d.FileName); else OpenFiles(new string[] { d.FileName });
        }
    }
    void OpenFiles(string[] files)
    {
        ClusterInfo c = new ClusterInfo();
        foreach (string f in files) if (!LoadFile(c, f)) return;
    }
    bool LoadFile(ClusterInfo c, string file)
    {
        try
        {
            c.AddFile(file);
            string name = Path.GetFileName(file);
            c.Source = c.Source == null ? name : c.Source + " + " + name;
            // backups made by this tool: flash and EEPROM share the same time stamp
            string twin = Path.Combine(Path.GetDirectoryName(file), name.Replace("flash_", "eeprom_"));
            if (name.StartsWith("flash_") && !c.Other && c.Km < 0 && File.Exists(twin)) { c.AddFile(twin); c.Source = name + " + EEPROM"; }
            info = c;
            ShowInfo();
            Status(c.Crc != null ? "File opened." : "EEPROM opened. Options are stored in the flash (128 KB).", Theme.Soft); bar.Set(0);
            return true;
        }
        catch (Stop e) { Box.Info(this, Path.GetFileName(file), e.Message); }
        catch (Exception e) { Box.Info(this, "Cannot read " + Path.GetFileName(file), e.Message); }
        return false;
    }

    // ------------------------------------------------------------------ work on the cluster
    bool Working { get { return worker != null && worker.IsAlive; } }

    void Apply()
    {
        int options = Ticked;
        Run("apply", delegate(Engine e) { return e.Apply(options); });
    }

    void Ui(MethodInvoker a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (InvalidOperationException) { } }
    void Log(string s) { lock (report) report.AppendLine(s); Ui(delegate { log.AppendText(s + "\r\n"); }); }
    void Busy(bool b) { foreach (Control c in new Control[] { port, btIdent, btRead, btSave, btOpen, btApply, btRewrite, btFinish, lkEeprom, boxes[0], boxes[1], boxes[2] }) c.Enabled = !b; }

    void Run(string name, Func<Engine, ClusterInfo> job)
    {
        if (Working) return;
        string com = port.Port;
        if (com == "") { Box.Info(this, "No COM port", "Plug in the diagnostic cable, then pick its port at the top right."); return; }
        Busy(true);
        log.Clear();
        lock (report) report.Length = 0;
        Engine e = new Engine();
        e.Folder = folder;
        e.Log = Log;
        e.Progress = delegate(string t, int p) { Ui(delegate { Status(p >= 0 ? t + "  " + p + " %" : t + "...", Theme.Text); if (p < 0) bar.Busy(); else bar.Set(p); }); };
        e.Confirm = delegate(string t)
        {
            bool ok = false; int cut = t.IndexOf("\n\n");
            Invoke((MethodInvoker)delegate { ok = Box.Ask(this, t.Substring(0, cut), t.Substring(cut + 2), name == "backup" ? "Back up" : "Start"); });
            return ok;
        };
        e.Warn = delegate(string t, string button)
        {
            bool ok = false; int cut = t.IndexOf("\n\n");
            Invoke((MethodInvoker)delegate { ok = Box.Warn(this, t.Substring(0, cut), t.Substring(cut + 2), button); });
            return ok;
        };
        engine = e;
        worker = new Thread(delegate() { Work(e, name, com, job); });
        worker.IsBackground = true;
        worker.Priority = ThreadPriority.AboveNormal;
        worker.Start();
    }

    void Work(Engine e, string name, string com, Func<Engine, ClusterInfo> job)
    {
        string end = null; bool cancelled = false; ClusterInfo ci = null;
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        try { SetThreadExecutionState(0x80000003); } catch (Exception) { }      // no sleep while working
        try
        {
            Log(Name_ + " " + Version_ + ", " + name + ", " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ", " + com);
            e.Open(com);
            ci = job(e);
        }
        catch (Cancelled x) { end = x.Message; cancelled = true; }
        catch (Stop x) { end = x.Message; }
        catch (TimeoutException) { end = "The cluster stopped answering. Wait 10 seconds and use Read options to see where things stand."; }
        catch (UnauthorizedAccessException) { end = "Port " + com + " is already in use. Close VCDS or the other program."; }
        catch (Exception x) { end = x.GetType().Name + ": " + x.Message; }
        finally { e.Close(); }
        try { SetThreadExecutionState(0x80000000); } catch (Exception) { }
        Log(end == null ? "DONE" : "STOPPED: " + end);
        try { lock (report) File.WriteAllText(Path.Combine(folder, "log_" + stamp + "_" + name + ".txt"), report.ToString(), Encoding.UTF8); } catch (Exception) { }
        Ui(delegate { Finished(name, end, cancelled, ci); });
    }

    void Finished(string name, string end, bool cancelled, ClusterInfo ci)
    {
        worker = null;
        Busy(false);
        ShowApply();
        if (ci != null) { info = ci; ShowInfo(); }
        bar.Set(end == null ? 100 : 0);
        if (cancelled) Status(end, Theme.Soft);
        else if (end != null)
        {
            Status("Stopped. Details are in the log.", Theme.Red);
            Box.Info(this, "Stopped", end);
        }
        else if (name == "identify")
        {
            bool full = ci.Support == Support.Full;
            Status(full ? "Supported cluster. Use Read options." : CanBackUp(ci) ? "M73 cluster. Full backup works, options do not yet."
                : ci.Support == Support.None ? "Not an M73 cluster." : "M73 cluster, but this version can only be identified.", full ? Theme.Green : Theme.Amber);
        }
        else Status(name == "backup" ? "Backup saved and verified." : name == "apply" ? "Options written and verified." : name == "rewrite" || name == "resume" ? "Flash rewritten and verified." : "Done.", Theme.Green);
    }

    void Closing_(object o, FormClosingEventArgs a)
    {
        if (engine == null || !engine.Writing || !Working || a.CloseReason == CloseReason.WindowsShutDown) return;
        a.Cancel = true;
        Box.Info(this, "Write in progress", "Wait until it is done before closing.");
    }

    // usage: VAG-M73-Cluster-Tool.exe [-port COM1] [dump.bin ...]
    [STAThread]
    static void Main(string[] args)
    {
        try { SetProcessDPIAware(); } catch (Exception) { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Theme.Scale = g.DpiX / 96f;
#if TESTSCALE
        Theme.Scale = 1.5f;
#endif
        try { Firmware.Init(); }
        catch (Exception e) { MessageBox.Show("This program is damaged, download it again.\n" + e.Message, Name_, MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
        List<string> files = new List<string>(args); string com = null;
        int i = files.IndexOf("-port");
        if (i >= 0 && i + 1 < files.Count) { com = files[i + 1]; files.RemoveRange(i, 2); }
        MainForm f = new MainForm(com);
        if (files.Count > 0) f.Shown += delegate { f.OpenFiles(files.ToArray()); };
        Application.Run(f);
    }
}
