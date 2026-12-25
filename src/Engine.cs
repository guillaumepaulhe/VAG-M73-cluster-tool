// Talking to the cluster: KW1281, loading into RAM, verified reads and writes.
// Magneti Marelli M73 clusters over the K line. Only the 8D0920900M D56 is ever written to.
//
// The KW1281 protocol and the RAM loading sequence come from kw1281test:
// Copyright (c) 2021 Greg Menounos, MIT licence - https://github.com/gmenounos/kw1281test
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

class Stop : Exception { public Stop(string m) : base(m) { } }
class Cancelled : Exception { public Cancelled() : this("Cancelled, nothing was written.") { } public Cancelled(string m) : base(m) { } }

// What this tool may do with a cluster, decided from its identification alone.
enum Support
{
    Full,           // 8D0920900M D56: read, back up, install
    Backup,         // other M73 with 128 KB: back up only
    Untested,       // looks like a 128 KB M73, but nobody reported it yet: back up only
    Small,          // 64 KB M73, different memory layout: identify only
    Locked,         // needs an unlock that writes one EEPROM byte: identify only
    None            // not an M73
}

static class Models
{
    // Lists taken from kw1281test (MarelliCluster.cs).
    static readonly string[] small = {
        "1C0919861A", "1C0919861C", "1C0920800", "1C0920806", "1C0920901", "1C0920905", "1C0920906",
        "8N1919860C D22", "8N1919860C D23", "8N1920880A D24", "8N1919880E D23", "8N1920930B D23" };
    static readonly string[] locked = { "8N1920980 D02", "8N1920980A D04", "8N2920930E D02", "8N2920930G D07", "8N2920930G D08" };
    static readonly string[] large = {
        "1C0920820F", "1C0920821", "1C0920851M", "1C0920921", "1C0920940C", "1C0920941", "1C0920951",
        "8D0920900M", "8D0920900R", "8L0920900B", "8L0920900E",
        "8N1919860C D29", "8N1919880E D26", "8N1919880E D29", "8N1919880E D30", "8N1920860J D56", "8N1920880D D10", "8N1920880H D56",
        "8N1920930E D10", "8N1920930J D56", "8N1920930Q D14", "8N1920980E D14", "8N2919910A D29", "8N2920930C D55", "8N2920980A D14" };

    static readonly Regex ident = new Regex(@"^(\S+)\s+KOMBI\+WEGFAHRS\.\s+M73\s+([A-Z]\d\d)");
    // clusters with the large EEPROM send a VIN (or 17 X) and the immobiliser number right after the index
    static readonly Regex vin = new Regex(@"M73\s+[A-Z]\d\d\s*[A-Z0-9]{17}\s+(VWZ|AUZ)");

    // "8D0920900M D56", or null if this is not an M73
    public static string Name(string id) { Match m = ident.Match(id); return m.Success ? m.Groups[1].Value + " " + m.Groups[2].Value : null; }

    public static Support Of(string id)
    {
        string n = Name(id);
        if (n == null) return Support.None;
        if (n == "8D0920900M D56") return Support.Full;
        if (In(locked, n)) return Support.Locked;
        if (In(small, n)) return Support.Small;
        if (In(large, n)) return Support.Backup;
        return vin.IsMatch(id) ? Support.Untested : Support.Small;
    }
    // an entry with an index must match exactly; without one, any index and any suffix letter will do
    static bool In(string[] list, string n)
    {
        foreach (string s in list) if (s.IndexOf(' ') > 0 ? n == s : n.StartsWith(s)) return true;
        return false;
    }
}

// What is known about a cluster, read from the car or from files.
class ClusterInfo
{
    public string Source, Part, Software;
    public bool Live, ChipOk = true;
    public Support Support = Support.Full;
    public bool Other;                      // another M73 than the 8D0920900M D56: only the basics are shown
    public int State = -1;                  // index in Firmware.States, -1 = unknown flash
    public Firmware.Sweep Sweep = Firmware.Sweep.Unknown;
    public Firmware.Table Table;            // which options are on; null if the sweep was never installed or is unknown
    public int Options { get { return Table != null ? Table.Cur : Sweep == Firmware.Sweep.Active ? Firmware.SweepOpt : Sweep == Firmware.Sweep.Slow ? -1 : 0; } }   // -1 = old version
    public int Wanted { get { return Table != null && Table.Next >= 0 ? Table.Next : Sweep == Firmware.Sweep.Partial || Sweep == Firmware.Sweep.Slow ? Firmware.SweepOpt : Options; } }
    public int[] Crc;                       // null = no flash data
    public int Km = -1, Coding = -1, Wsc = -1;
    public bool Ok { get { return ChipOk && State >= 0; } }

    public const int FlashSize = 131072, EepromSize = 2048;

    // z = flash of page 0, starting at address "at"
    void SetCrc(int[] c, byte[] z, int at)
    {
        Crc = c; State = Firmware.Find(c); Sweep = Firmware.Sweep.Unknown;
        Table = Firmware.ReadTable(z, at, c);
        if (Table != null) { State = Firmware.Active; Sweep = (Table.Cur & Firmware.SweepOpt) != 0 ? Firmware.Sweep.Active : Firmware.Sweep.None; }
        else if (State >= 0) Sweep = Firmware.States[State].Sweep;
    }

    public void SetEeprom(byte[] e)
    {
        // mileage: ring of 36 inverted 4-byte values at 3899; the highest one is current
        long max = -1;
        for (int i = 0; i < 36; i++)
        {
            long v = 0;
            for (int k = 0; k < 4; k++) v = v << 8 | (byte)~e[0x99 + 4 * i + k];
            if (v < 2000000 && v > max) max = v;
        }
        Km = (int)max;
        Coding = (e[0x2A] << 8 | e[0x2B]) / 2;
        Wsc = e[0x2C] << 8 | e[0x2D];
        string p = Text(e, 0x229, 16);
        if (p.StartsWith("8D0")) Part = Clean(p);
    }
    public static ClusterInfo FromIdent(string id, int coding, int wsc)
    {
        ClusterInfo c = new ClusterInfo();
        c.Live = true; c.Coding = coding; c.Wsc = wsc;
        c.Support = Models.Of(id);
        c.Other = c.Support != Support.Full;
        c.Part = Models.Name(id) ?? Clean(id.Length > 40 ? id.Substring(0, 40) : id);
        return c;
    }
    public static ClusterInfo FromCluster(string id, int[] crc, byte[] zone, byte[] eeprom, bool chip)
    {
        ClusterInfo c = new ClusterInfo();
        c.Live = true; c.ChipOk = chip;
        c.SetCrc(crc, zone, 0xAC40); c.SetEeprom(eeprom);
        c.Part = Models.Name(id);
        if (Firmware.Known(7, crc[7])) c.Software = "V7.95 (M73)";
        return c;
    }
    // a 128 KB (flash), 2 KB (EEPROM) or 64 KB file (memory as seen by the CPU, only the EEPROM is used)
    public void AddFile(string path)
    {
        byte[] f = File.ReadAllBytes(path);
        if (f.Length == FlashSize)
        {
            if (Find(f, "KOMBI+WEGFAHRS. M73") < 0) throw new Stop("This file is 128 KB, but it is not the flash of a Magneti Marelli M73 cluster.");
            int[] c = new int[8];
            for (int i = 0; i < 8; i++) c[i] = Firmware.Crc(f, i * 0x4000, 0x4000);
            SetCrc(c, f, 0x8000);
            if (State < 0) Sweep = Firmware.Guess(f);
            SetSoftware(f);
            Other = State < 0 && Software != "V7.95 (M73)";
        }
        else if (f.Length == EepromSize || f.Length == 65536)
        {
            byte[] e = new byte[EepromSize];
            Array.Copy(f, f.Length == EepromSize ? 0 : 0x3800, e, 0, EepromSize);
            if (!Text(e, 0x229, 16).StartsWith("8D0")) throw new Stop("This file does not contain the EEPROM of this cluster.");
            SetEeprom(e);
        }
        else throw new Stop("Unexpected size: " + f.Length + " bytes.\n\nAccepted files: 128 KB flash, 2 KB EEPROM or 64 KB memory dump.");
    }
    // the version string looks like "V7.95ML   EP_2002"
    public void SetSoftware(byte[] flash)
    {
        Match m = Regex.Match(Encoding.ASCII.GetString(flash), @"(V\d\.\d\d)[A-Z]{2} +EP_");
        Software = m.Success ? m.Groups[1].Value + " (M73)" : "M73, unknown version";
    }
    static int Find(byte[] b, string t) { return Encoding.ASCII.GetString(b).IndexOf(t, StringComparison.Ordinal); }
    static string Text(byte[] b, int o, int n)
    {
        StringBuilder s = new StringBuilder();
        for (int i = 0; i < n; i++) s.Append(b[o + i] >= 32 && b[o + i] < 127 ? (char)b[o + i] : ' ');
        return s.ToString();
    }
    static string Clean(string s) { return string.Join(" ", s.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)); }
}

partial class Engine
{
    public Action<string> Log = delegate { };
    public Action<string, int> Progress = delegate { };   // text, percentage (-1 = unknown)
    public Func<string, bool> Confirm = delegate { return false; };
    public Func<string, string, bool> Warn = delegate { return false; };   // before anything risky: text, button. Text = title, blank line, body
    public string Folder = ".";
    public volatile bool Writing;

    SerialPort port;
    int counter = -1;
    int idCoding = -1, idWsc = -1;          // sent by the cluster along with its identification
    readonly byte[] one = new byte[1];

    void L(string s) { Log(s); }

    // ---------------------------------------------------------------- port and KW1281
    public void Open(string name)
    {
        port = new SerialPort(name, 9600, Parity.None, 8, StopBits.One);
        port.RtsEnable = false; port.DtrEnable = true;
        port.ReadTimeout = 2000; port.WriteTimeout = 8000;
        port.ReadBufferSize = 65536;
        port.Open();
    }
    public void Close()
    {
        if (port == null) return;
        try { if (port.IsOpen) { port.DtrEnable = false; port.Close(); } } catch (Exception) { }
        port = null;
    }

    byte Rx()
    {
        int b = port.ReadByte();
        if (b < 0) throw new TimeoutException();
        return (byte)b;
    }
    void Tx(byte b) { one[0] = b; port.Write(one, 0, 1); Rx(); } // + K line echo
    static void Spin(Stopwatch sw, long ms) { while (sw.ElapsedMilliseconds < ms) { } }

    void WakeUp()
    {
        Thread.Sleep(300);
        // address 0x17 at 5 baud, 7 bits + odd parity
        int b = 0x17 | 0x80;
        port.BreakState = false;
        Stopwatch sw = Stopwatch.StartNew();
        long t = 200;
        Spin(sw, t); port.BreakState = true;
        for (int i = 0; i < 8; i++) { t += 200; Spin(sw, t); port.BreakState = ((b >> i) & 1) == 0; }
        t += 200; Spin(sw, t); port.BreakState = false;
        t += 200; Spin(sw, t);
        port.DiscardInBuffer();
        byte s = Rx();
        if (s != 0x55) throw new IOException(string.Format("unexpected sync byte: {0:X2}", s));
        Rx();
        byte k = Rx();
        Spin(Stopwatch.StartNew(), 25);
        Tx((byte)~k);
    }

    byte RxAck() { byte b = Rx(); Thread.Sleep(2); Tx((byte)~b); return b; }

    List<byte> RxBlock()
    {
        List<byte> r = new List<byte>();
        int len = RxAck();
        if (len < 3) throw new IOException("invalid block length");
        int c = RxAck();
        if (counter >= 0 && c != counter) throw new IOException("block counter mismatch");
        counter = (c + 1) & 255;
        for (int i = 0; i < len - 2; i++) r.Add(RxAck());
        if (Rx() != 3) throw new IOException("invalid block end");
        return r;
    }

    void TxBlock(byte title)
    {
        Thread.Sleep(27);
        byte[] b = { 3, (byte)counter, title };
        counter = (counter + 1) & 255;
        foreach (byte x in b)
        {
            Tx(x);
            byte c = Rx();
            if (c != (byte)~x) throw new IOException("invalid complement");
            Thread.Sleep(2);
        }
        Tx(3);
    }

    string Ident()
    {
        StringBuilder sb = new StringBuilder();
        bool more = false;
        for (int n = 0; n < 40; n++)
        {
            List<byte> b = RxBlock();
            if (b[0] == 0x09)
            {
                if (!more) return sb.ToString();
                more = false;
                TxBlock(0x00);
                continue;
            }
            if (b[0] == 0xF6 && b.Count >= 6 && b[1] == 0) { idCoding = (b[2] << 8 | b[3]) / 2; idWsc = b[4] << 8 | b[5]; }
            if (b[0] == 0xF6 && b.Count > 1 && b[1] != 0)
            {
                if (b[1] > 0x7F) more = true;
                for (int i = 1; i < b.Count; i++) sb.Append((char)(b[i] & 0x7F));
            }
            TxBlock(0x09);
        }
        throw new IOException("endless identification");
    }

    void LoaderBlock(byte[] d, string what)
    {
        int n = d.Length + 2, sum = (n >> 8) + (n & 255);
        Tx((byte)(n >> 8)); Tx((byte)n);
        foreach (byte x in d) { Tx(x); sum += x; }
        Tx((byte)(sum >> 8)); Tx((byte)sum);
        byte[] ok = { 3, 9, 0, 0x0C };
        for (int i = 0; i < 4; i++)
            if (Rx() != ok[i]) throw new Stop("The cluster refused this block: " + what);
    }

    string Connect()
    {
        counter = -1;
        port.ReadTimeout = 2000;
        for (int i = 1; ; i++)
        {
            try { L("Waking up the cluster (address 17)..."); WakeUp(); break; }
            catch (Exception e)
            {
                if (!(e is TimeoutException) && !(e is IOException)) throw;
                L("  no answer: " + e.Message);
                if (i == 3) throw new Stop("The cluster does not answer. Ignition on? Right COM port? VCDS closed?");
                Thread.Sleep(1000);
            }
        }
        port.ReadTimeout = 8000;
        string id = Ident().Trim();
        L("Cluster: " + id);
        return id;
    }

    // Loads a program into RAM and starts it. The caller says which clusters it is meant for.
    string Launch(byte[] prog, string msg) { return Launch(prog, msg, null); }
    string Launch(byte[] prog, string msg, string only)
    {
        string id = Connect();
        // everything but Back up runs on the 8D0920900M D56 alone
        if (only == null ? Models.Of(id) != Support.Full : Models.Name(id) != only)
            throw new Stop((Models.Name(id) ?? "This cluster") + " is not supported here, only the 8D0920900M D56 is." + (Models.Of(id) == Support.Backup || Models.Of(id) == Support.Untested ? " You can still use Full backup." : "") + "\n\nNothing was loaded.");
        TxBlock(0x6C);
        Thread.Sleep(200);
        port.DiscardInBuffer();
        port.ReadTimeout = 1500;
        try { LoaderBlock(new byte[] { 0, 1, 0, 0, 0, 0, 0, 0, 0, 0x50, 0x50, 0x34, 0x04, 0x00 }, "header"); }
        catch (TimeoutException) { throw new Stop("This cluster does not accept programs. It is probably locked, and unlocking it would mean writing to it. Nothing was changed.\n\nIf it stays frozen, disconnect the battery for a minute."); }
        byte[] p = new byte[prog.Length + 2];
        p[0] = 0x04; p[1] = 0x00;
        Array.Copy(prog, 0, p, 2, prog.Length);
        LoaderBlock(p, "program");
        L(msg);
        return id;
    }

    byte[] Report(int n, string magic, string what)
    {
        port.ReadTimeout = 5000;
        byte[] r = new byte[n];
        for (int i = 0; i < n; i++)
        {
            r[i] = Rx();
            if (what != null && (i & 511) == 0) Progress(what, (int)(100L * i / n));
        }
        int sum = 0;
        for (int i = 0; i < n - 2; i++) sum = (sum + r[i]) & 0xFFFF;
        if (sum != (r[n - 2] << 8 | r[n - 1]) || Encoding.ASCII.GetString(r, 0, 4) != magic)
            throw new Stop("The answer was damaged in transit. Wait 10 seconds and use Read options again to see where things stand.");
        return r;
    }

    void WaitReboot() { Progress("Cluster restarting", -1); Thread.Sleep(6000); }

    static int U16(byte[] r, int o) { return r[o] << 8 | r[o + 1]; }
    static byte[] Sub(byte[] r, int o, int n) { byte[] b = new byte[n]; Array.Copy(r, o, b, 0, n); return b; }
    static string Stamp() { return DateTime.Now.ToString("yyyyMMdd_HHmmss"); }
    string Save(string name, byte[] d)
    {
        Directory.CreateDirectory(Folder);
        string fn = Path.Combine(Folder, name);
        File.WriteAllBytes(fn, d);
        if (new FileInfo(fn).Length != d.Length) throw new Stop("The backup could not be written to disk.");
        L("Saved: " + name);
        return fn;
    }

    void LogCrc(int[] c)
    {
        StringBuilder sb = new StringBuilder("Flash CRC:");
        foreach (int x in c) sb.Append(" " + x.ToString("X4"));
        L(sb.ToString());
    }

    // ---------------------------------------------------------------- read only
    ClusterInfo Check(string stamp)
    {
        Progress("Reading the cluster", -1);
        string id = Launch(Firmware.Check, "Read-only check...");
        byte[] r = Report(4 + 7 + 6 + 8 + 16 + 128 + 128 + 2048 + 2, "A4P1", "Reading the cluster");
        int[] c = new int[8];
        for (int i = 0; i < 8; i++) c[i] = U16(r, 25 + 2 * i);
        byte[] ee = Sub(r, 297, 2048);
        ClusterInfo ci = ClusterInfo.FromCluster(id, c, Sub(r, 41, 128), ee, U16(r, 11) == 0x8C);
        ci.Source = "Read on " + port.PortName + " at " + DateTime.Now.ToString("HH:mm");
        LogCrc(c);
        if (!ci.ChipOk) L("[FAILED] unexpected chip");
        L(ci.State >= 0 ? "Known flash, state " + ci.State + (ci.Table != null ? ", options " + ci.Table.Cur + ", slot " + ci.Table.Slot : "") + " (" + ci.Sweep + ")" : "[FAILED] unknown flash: writing is not possible");
        Save(FileName("eeprom", ci.Part, stamp), ee);
        return ci;
    }

    // Asks the cluster who it is, like any diagnostic tool. Nothing is loaded and it does not restart.
    public ClusterInfo Identify()
    {
        Progress("Identifying", -1);
        idCoding = idWsc = -1;
        string id = Connect();
        try { TxBlock(0x06); } catch (Exception) { }        // end of session
        ClusterInfo ci = ClusterInfo.FromIdent(id, idCoding, idWsc);
        ci.Source = "Identified on " + port.PortName + " at " + DateTime.Now.ToString("HH:mm");
        L("Support: " + ci.Support);
        return ci;
    }

    public ClusterInfo Read()
    {
        return Check(Stamp());
    }

    static string FileName(string kind, string part, string stamp) { return kind + "_" + (part == null ? "" : part.Replace(' ', '_') + "_") + stamp + ".bin"; }

    // Full dump. The only operation, with Identify, that also accepts other M73 clusters.
    public ClusterInfo Backup()
    {
        string stamp = Stamp(), only = null;
        ClusterInfo ci = Identify();
        if (ci.Support == Support.None) throw new Stop("This is not a Magneti Marelli M73 cluster. Nothing was loaded.");
        if (ci.Support == Support.Small) throw new Stop("This M73 appears to have 64 KB of memory and a different layout. This tool can only identify it. Nothing was loaded.");
        if (ci.Support == Support.Locked) throw new Stop("This M73 is locked. Unlocking it would mean writing to it, so this tool can only identify it. Nothing was loaded.");
        if (ci.Support != Support.Full)
        {
            if (!Confirm("Back up this " + ci.Part + "?\n\n" + (ci.Support == Support.Backup
                ? "This version is known to have the same memory layout, but this tool has never been tried on it."
                : "This version looks compatible, but nobody has reported it yet.") +
                "\n\nNothing is written to the cluster. If it freezes, disconnect the battery for a minute.")) throw new Cancelled();
            only = ci.Part;
        }
        WaitReboot();
        if (only == null) ci = Check(stamp); else ReadOther(ci, only, stamp);
        WaitReboot();
        ReadFlash(ci, only, stamp);
        return ci;
    }

    // The whole flash, checked against the CRCs in ci and saved.
    byte[] ReadFlash(ClusterInfo ci, string only, string stamp)
    {
        Launch(Firmware.Dump, "Reading the whole flash (about 2 min 20)...", only);
        byte[] f = Sub(Report(4 + ClusterInfo.FlashSize + 2, "A4D1", "Backing up the flash"), 4, ClusterInfo.FlashSize);
        for (int i = 0; i < 8; i++)
            if (Firmware.Crc(f, i * 0x4000, 0x4000) != ci.Crc[i]) throw new Stop("Page " + i + " was not read correctly. The flash was not saved, try again.");
        Save(FileName("flash", ci.Part, stamp), f);
        ci.SetSoftware(f);
        L("Software: " + ci.Software);
        return f;
    }

    // Same read-only program as Check, but the EEPROM layout is not known: it is saved, not interpreted.
    void ReadOther(ClusterInfo ci, string only, string stamp)
    {
        Progress("Reading the cluster", -1);
        Launch(Firmware.Check, "Read-only check...", only);
        byte[] r = Report(4 + 7 + 6 + 8 + 16 + 128 + 128 + 2048 + 2, "A4P1", "Reading the cluster");
        if (U16(r, 11) != 0x8C) throw new Stop("Unexpected chip. The backup was stopped, nothing was changed.");
        ci.Crc = new int[8];
        for (int i = 0; i < 8; i++) ci.Crc[i] = U16(r, 25 + 2 * i);
        LogCrc(ci.Crc);
        Save(FileName("eeprom", ci.Part, stamp), Sub(r, 297, 2048));
        ci.Source = "Read on " + port.PortName + " at " + DateTime.Now.ToString("HH:mm");
    }

    // ---------------------------------------------------------------- writes
    static bool Has(int st, int bit) { return (st & bit) != 0; }
    void Refus(int st)
    {
        if (Has(st, 0x01)) L("[REFUSED] program damaged in RAM");
        if (Has(st, 0x02)) L("[REFUSED] wrong chip");
        if (Has(st, 0x04)) L("[REFUSED] flash locked or busy");
        if (Has(st, 0x08)) L("[REFUSED] current content is not what was expected");
        if (!Has(st, 0x40)) L("Nothing was written.");
    }

    // one flash write, read back and compared with the expected CRCs
    void FlashStep(Firmware.Step q, int num, int total)
    {
        byte[] prog = q.Prog;
        bool zone = q.Zone;
        int n = zone ? 448 : 64;
        string what = "Writing " + num + "/" + total + ", do not switch anything off";
        Progress(what, -1);
        Launch(prog, "Write " + num + "/" + total + " and read back, do not switch anything off...");
        byte[] r = Report(4 + 1 + 2 + 16 + n + 2, zone ? "A4Z1" : "A4X1", what);
        int st = r[4];
        L(string.Format("Status {0:X2}, {1:F2} us per word (30 to 40 allowed)", st, U16(r, 5) / 32.0 / 8.0));
        Refus(st);
        if (Has(st, 0x10)) L("[REFUSED] write timing out of range");
        int[] c = new int[8];
        for (int i = 0; i < 8; i++) c[i] = U16(r, 7 + 2 * i);
        LogCrc(c);
        bool ok = st == 0x40 && c[0] == q.Crc0 && c[4] == q.Crc4;
        for (int i = 1; i < 8; i++) if (i != 4 && !Firmware.Known(i, c[i])) ok = false;
        if (!ok)
            throw new Stop("Write " + num + " did not give the expected result. Do not write anything else, and keep the log file.");
        L("Write verified.");
    }

    static string Names(int o)
    {
        List<string> n = new List<string>();
        if ((o & Firmware.SweepOpt) != 0) n.Add("needle sweep");
        if ((o & Firmware.LightOpt) != 0) n.Add("needle lighting");
        if ((o & Firmware.TripOpt) != 0) n.Add("trip computer");
        return n.Count == 0 ? "none" : string.Join(", ", n.ToArray());
    }

    // turns the options on or off
    public ClusterInfo Apply(int options)
    {
        ClusterInfo ci = Check(Stamp());
        if (!ci.Ok) throw new Stop("Unknown flash or chip. Nothing was written.");
        if (ci.Options == options) { L("Already in place, nothing to write."); return ci; }
        if (ci.State == Firmware.Off) throw new Stop("An earlier version of this tool disabled the options for good on this cluster. Nothing was written.");
        int left = ci.Table != null ? ci.Table.Left : -1;
        List<Firmware.Step> plan = Firmware.Plan(ci.State, ci.Table, options);
        if (plan == null) throw new Stop("The options of this cluster were changed too many times: there is no room left. Nothing was written.");
        if (plan.Count == 0) { L("Already in place, nothing to write."); return ci; }

        int total = plan.Count;
        bool saved = Directory.Exists(Folder) && Directory.GetFiles(Folder, "flash_*.bin").Length > 0;
        if (!Warn("Write these options to the cluster?" +
            "\n\nOn after this: " + Names(options) + "." + (left >= 0 && left < 6 ? "\nOnly " + left + (left == 1 ? " change" : " changes") + " left on this cluster." : "") +
            "\n\n" + total + (total > 1 ? " writes" : " write") + ", about " + (total * 14 + 15) + " seconds. The cluster restarts after each one, this is normal." +
            "\n\nThis modifies the firmware. If a write fails, the cluster may need to be reprogrammed over BDM. Nothing is erased." +
            (saved ? "" : "\n\nNo full backup was found in the Backups folder. Cancel and use Full backup first.") +
            "\n\nEngine off, ignition on, laptop on mains power. Do not switch anything off until it is done.", "Write options"))
            throw new Cancelled();

        L("Options wanted: " + Names(options));
        Writing = true;
        try { for (int i = 0; i < total; i++) { WaitReboot(); FlashStep(plan[i], i + 1, total); } }
        finally { Writing = false; }

        WaitReboot();
        L("Final check...");
        ClusterInfo fin = Check(Stamp());
        if (!fin.Ok || fin.Options != options || fin.Crc[0] != plan[total - 1].Crc0 || fin.Crc[4] != plan[total - 1].Crc4)
            throw new Stop("The final check does not match. Do not write anything else, and keep the log file.");
        L("Final check: all good.");
        return fin;
    }
}
