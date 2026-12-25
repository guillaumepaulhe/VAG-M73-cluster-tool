// Erases and rewrites flash pages 0 and 1, where the options live. Everything else in this tool only turns 1 bits into 0.
//
// The flash is erased in blocks of 32 KB, so for a few seconds the cluster has no usable firmware. What makes it safe:
//  - The start-up guard, 98 bytes in a blank area of page 7. After any reset it checks the first 4 bytes of pages 0, 2 and 4.
//    If they are damaged it starts the factory loader, which listens to the diagnostic line, instead of the firmware.
//    Page 7 itself is never erased.
//  - The first 4 bytes of page 0 are cleared before the erase and written back last. In between, a stop loop at 801E makes a
//    half-written cluster restart through the watchdog, so that the loader gets another chance about once a second.
//  - A rehearsal on the actual cluster, cable and computer comes first, including a simulated failure.
//  - The new content is built from the backup of this very cluster and has to match known CRCs. It stays on disk until
//    the job is done, so an interrupted rewrite can be finished later.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

static class Rescue
{
    const string Guard1 =
        "1450C77B20C8C6347B20C9C6087B20CB87C77C08007C0804790802CE040016059BE63087F308007C08008E06AE26EFBC06AE27041C08020187C77C0800FC20EE8C008C27041C" +
        "080202180B0720FFF620F4FA20F726051E20F010041C080204CD0642CCA6007C080ECEA5E21605A6CCA6407C080ECEA6001605A6CCA6467C080ECEA6401605A6CCADE67C080E" +
        "CEADE21605A6CCB5E67C080ECEB5E21605A6CE0400CD0900CC04407C080EFC20847C0806160602FC2084B308067C08048C200825058C258023041C080210F60802264D1C0802" +
        "40180B0020F5CE0642CC06607C080ECDA5E21605BDCC06A07C080ECDA6001605BDCC06A67C080ECDA6401605BDCC06AA7C080ECDADE21605BDCC06AE7C080ECDB5E21605BD18" +
        "0B0120F5CE063DCD064116061BCE0802CD080316061BCE0804CD080616061B79080AF6080A7B20FFCCFFFFCE800016059BA830CD00085924048810C8210436F68EC00026E97C" +
        "0808CE0808CD080A16061B72080AF6080AC10825C7180B0720FFCEBFFACDC00016061BFC08007C0808CE0808CD080A16061BCC11117B20177A201720FE180B552017180BAA20" +
        "173D16059BEC31A440E441AC7127041C080208BE080E26EA3D180B552017180BAA2017180B0120F7CCFFFF6C4086280430FD180B0920F786180430FD160602180B0820F78618" +
        "0430FD180B0020F786100430FD180B552017180BAA20173DEC316C71180B552017180BAA201786550430FDBE080E26E83D7D080CBE080C2719E630F720CC7B20CF87F308007C" +
        "080016059B1F20CC40F820E23D41344731A7FF1450C6005BFFFC80008C3BCE264BFC80028C01E22643C6025BFFFC80008C37F62637FC80028C01F0262FC6045BFFFC80008C79" +
        "052623FC80028CF679261B7900FFFC3EF08C5AC3260DFC3EF28C3CA52605793EF0200306FDE37900FFCF1FFF06FDFDFFFF06E5E3FF06E5E3F26E";
    const string Guard2 =
        "1450C77B20C8C6347B20C9C6087B20CB87C77C08007C0804790802CE040016053BE63087F308007C08008E05E426EFBC05E427041C08020187C77C0800FC20EE8C008C27041C" +
        "080202180B0720FFF620F4FA20F726051E20F010041C080204CD05E2CCBFFC7C080ECEBFFA160546CE0400CD0900CC04407C080EFC20847C08061605A2FC2084B308067C0804" +
        "8C200825058C258023041C080210F60802261D1C080240180B0020F5CE05E2CC05E47C080ECDBFFA16055D180B0120F5CE05DDCD05E11605BBCE0802CD08031605BBCE0804CD" +
        "08061605BB79080AF6080A7B20FFCCFFFFCE800016053BA830CD00085924048810C8210436F68EC00026E97C0808CE0808CD080A1605BB72080AF6080AC10825C7180B0720FF" +
        "CEBFFACDC0001605BBFC08007C0808CE0808CD080A1605BBCC11117B20177A201720FE180B552017180BAA20173D16053BEC31A440E441AC7127041C080208BE080E26EA3D18" +
        "0B552017180BAA2017180B0120F7CCFFFF6C4086280430FD180B0920F786180430FD1605A2180B0820F786180430FD180B0020F786100430FD180B552017180BAA20173DEC31" +
        "6C71180B552017180BAA201786550430FDBE080E26E83D7D080CBE080C2719E630F720CC7B20CF87F308007C080016053B1F20CC40F820E23D41344731A7E5E39DCA";
    const string Guard3 =
        "1450C77B20C8C6347B20C9C6087B20CB87C77C08007C0804790802CE040016053BE63087F308007C08008E05E626EFBC05E627041C08020187C77C0800FC20EE8C008C27041C" +
        "080202180B0720FFF620F4FA20F726051E20F010041C080204CD05E2CCC0007C080ECEBFFC160546CE0400CD0900CC04407C080EFC20847C08061605A2FC2084B308067C0804" +
        "8C200825058C258023041C080210F60802261D1C080240180B0020F5CE05E2CC05E67C080ECDBFFC16055D180B0120F5CE05DDCD05E11605BBCE0802CD08031605BBCE0804CD" +
        "08061605BB79080AF6080A7B20FFCCFFFFCE800016053BA830CD00085924048810C8210436F68EC00026E97C0808CE0808CD080A1605BB72080AF6080AC10825C7180B0720FF" +
        "CEBFFACDC0001605BBFC08007C0808CE0808CD080A1605BBCC11117B20177A201720FE180B552017180BAA20173D16053BEC31A440E441AC7127041C080208BE080E26EA3D18" +
        "0B552017180BAA2017180B0120F7CCFFFF6C4086280430FD180B0920F786180430FD1605A2180B0820F786180430FD180B0020F786100430FD180B552017180BAA20173DEC31" +
        "6C71180B552017180BAA201786550430FDBE080E26E83D7D080CBE080C2719E630F720CC7B20CF87F308007C080016053B1F20CC40F820E23D41344731A7E5E3E5E39EA1";
    const string KernelHex =
        "1450180B0020C8180B3420C9180B0420CB180BC02086180B10208D790B00180B280800CD0900160649252AC1A526F76B7016064925ED6B708D094826F4CE0900160662160668" +
        "8E094626F8BC09462715C61506067273080026C9CC11117B20177A201720FEF60901C1572603060562C1582603060552C1432727C15026DCFD09048D0B0025168D0BC02211CE" +
        "0906EC316C718E094626F7C606060672C631060672790808F608087B20FFCCFFFFCE800016063EA830CD00085924048810C8210436F68EC00026E97C0806F608088759C30820" +
        "B745FC08066C00720808F60808C10825C1FC20847C0806CE0906CD0A00CC09467C0804160626FC2084B308067C0830FC20847C0806160638FC2084B308067C0832180B0020FF" +
        "180C20F00834180420F40835180C20F7083716068B160662CE0820160668E61F16069D8E083826F3F6080216069DF6080316069D1606A906041EFC0B008CA55A2603060B02C6" +
        "22060672F60902C101221B7B20FFFC0904C53F26118180250D81A0250E81C02405F709022705C6310606721605DF2730CE0906FD0904EC31A440E441AC1E262519428E094626" +
        "EF1605D22623CE0906CC09467C0804FD09041605F11605DF260AC606060672C632060672C633060672C621060672F620F051C410FA20F4FA20F73DCE0906FD0904EC31AC7126" +
        "058E094626F53D16063E180B0120F7CCFFFF6C4086280430FD180B0920F786180430FD160626180B0820F786180430FD180B0020F786100430FD2018EC316C7116063E865204" +
        "30FDBE080426EF3DCD04E20436FD180B552017180BAA20173DCE000016063EF620CCC52026060435F314013DF620CF10FE3D87C77C08023DE63087F308027C08023D7B080116" +
        "068BF6080116069DF608015116069D1606A906041E160638160638160638160638180B0820CB3D16063E1F20CC80F87B20CF3D16063E1F20CC40F8180B0420CBF620CCF620CF" +
        "3DA7";
    const string EraserHex =
        "A55ACE0906E630C1E52705C6220606728E094626F0180B0020FF1605D22705C62106067287C77C080A7C080CCE080ACC080E7C0804CD80001605F1FC80002605FC80022705C6" +
        "2306067216063E180B0220F7CCFFFF7C8000863C0430FD180B0A20F7C6161606380431FA180B0820F7160638180B0020F786280430FD16063ECE800016063EEC318CFFFF2621" +
        "8EC00026F1180B0120FFCE800016063EEC318CFFFF260A8EA00026F1C606060672C624060672A7A7A7A7A7A7A7A7A7A7A7A7A7A7";
    const string CrashHex =
        "145018035AC31EF018033CA51EF2C60CCE0000180B552017180BAA20170435F30431EDCC11117B20177A201720FE";

    // Guard1 writes the guard, still unused. Guard2 points the forced restart vector (FFFA) to it, Guard3 the last two (FFFC, FFFE).
    // Kernel stays in RAM and takes orders from the computer: C = CRCs, W = write 64 bytes, P = load into RAM, X = erase, Q = restart.
    // It cannot erase by itself: Eraser is sent just before X, and never during the rehearsal.
    // Crash asks for the factory loader, then lets the watchdog restart the cluster after 2 seconds.
    public static byte[][] Guard; public static byte[] Kernel, Eraser, Crash;
    public static void Init()
    {
        Guard = new byte[][] { Hex(Guard1), Hex(Guard2), Hex(Guard3) }; Kernel = Hex(KernelHex); Eraser = Hex(EraserHex); Crash = Hex(CrashHex);
        int[] crc = { 0xEB16, 0x423F, 0x5853, 0x63A9, 0xB1FC, 0x3FBB };
        byte[][] all = { Guard[0], Guard[1], Guard[2], Kernel, Eraser, Crash };
        for (int i = 0; i < all.Length; i++) if (Firmware.Crc(all[i], 0, all[i].Length) != crc[i]) throw new InvalidOperationException("internal program damaged");
    }
    static byte[] Hex(string s) { byte[] b = new byte[s.Length / 2]; for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(2 * i, 2), 16); return b; }
}

partial class Engine
{
    class Refused : Exception { public int Code; public Refused(int c) : base("code " + c.ToString("X2")) { Code = c; } }

    const string PendingName = "rewrite_pending.bin";
    public static string Pending(string folder) { return Path.Combine(folder, PendingName); }

    static readonly Random random = new Random();
    byte[] image;           // new content of pages 0 and 1
    bool healthy;           // timings in range, and pages 2 to 7 exactly as they should be

    // ---------------------------------------------------------------- talking to the resident program
    byte[] Take(int n, int ms)
    {
        port.ReadTimeout = ms;
        byte[] r = new byte[n];
        for (int i = 0; i < n; i++) r[i] = Rx();
        return r;
    }
    // Sends a 72-byte frame, checks the echo and waits for n bytes. After a timeout it is never sent again blindly:
    // the cluster may have restarted, and the factory loader could take it for a program.
    byte[] Order(char cmd, int page, int addr, byte[] d, int n, int ms)
    {
        byte[] f = new byte[72];
        f[0] = 0xA5; f[1] = (byte)cmd; f[2] = (byte)page; f[4] = (byte)(addr >> 8); f[5] = (byte)addr;
        if (d != null) Array.Copy(d, 0, f, 6, 64);
        int sum = 0; for (int i = 0; i < 70; i++) sum += f[i];
        f[70] = (byte)(sum >> 8); f[71] = (byte)sum;
        for (int t = 1; ; t++)
        {
            port.DiscardInBuffer();
            port.Write(f, 0, 72);
            byte[] echo = Take(72, 700);
            if (cmd == 'Q') return null;
            byte[] r = new byte[n];
            bool cut = false;
            Array.Copy(Take(2, ms), r, 2);
            if (n > 2)
            {
                try { Array.Copy(Take(n - 2, 500), 0, r, 2, n - 2); }
                catch (TimeoutException) { if (r[0] != 0x15 || r[1] != 0xEA) throw; cut = true; }      // 15 EA alone: damaged frame
            }
            bool same = !cut; for (int i = 0; i < 72; i++) if (echo[i] != f[i]) same = false;
            if (same)
            {
                if (n == 2 && (r[0] ^ r[1]) == 0xFF && r[0] != 0x15) return r;
                if (n > 2)
                {
                    int s = 0; for (int i = 0; i < n - 2; i++) s += r[i];
                    if ((s & 0xFFFF) == U16(r, n - 2)) return r;
                }
            }
            L("  damaged frame, trying again");
            if (t >= 6) throw new TimeoutException();
            Thread.Sleep(400);
        }
    }
    void Do(char cmd, int page, int addr, byte[] d, int ms)
    {
        int st = Order(cmd, page, addr, d, 2, ms)[0];
        if (st != 6) throw new Refused(st);
    }
    int[] KernelState()
    {
        byte[] r = Order('C', 0, 0, null, 26, 8000);
        int[] c = new int[8];
        for (int i = 0; i < 8; i++) c[i] = U16(r, 2 * i);
        double word = U16(r, 16) / 32.0 / 8, erase = U16(r, 18) * 22 / 8000.0;
        LogCrc(c);
        L(string.Format("  word {0:F1} us (30 to 40), erase {1:F1} ms (8 at least), registers {2:X2} {3:X2} {4:X2} {5:X2}", word, erase, r[20], r[21], r[22], r[23]));
        healthy = word >= 30.5 && word <= 39 && erase >= 9 && erase <= 14 && (r[20] & 0x10) != 0 && r[21] == 0 && (r[22] & 1) == 1 && r[23] == 0
            && c[4] == Firmware.States[Firmware.Active].Crc4 && Firmware.GuardLevel(c[7]) == Firmware.GuardOn;
        foreach (int i in new int[] { 2, 3, 5, 6 }) if (c[i] != Firmware.OrigCrc[i]) healthy = false;
        return c;
    }

    // First 64 bytes of page 0. Stage 0: stop loop only. 1: all but the witness, with the stop loop. 2: all but the witness. 3: complete.
    byte[] Head(int stage)
    {
        byte[] d = Sub(image, 0, 64);
        for (int i = 0; i < 64; i++) if (stage == 0 || i < 4 && stage < 3) d[i] = 0xFF;
        if (stage < 2) { d[30] = 0x20; d[31] = 0xFE; }
        return d;
    }
    int CrcWith(int page, byte[] head, bool erased)
    {
        byte[] p = Sub(image, page * 0x4000, 0x4000);
        if (erased) for (int i = 0; i < (page == 0 ? 0x4000 : 0x2000); i++) p[i] = 0xFF;       // the top 8 KB of page 1 are protected
        if (head != null) head.CopyTo(p, 0);
        return Firmware.Crc(p, 0, p.Length);
    }
    void Rows(int from, int to, string what, int done, int total)
    {
        for (int o = from; o < to; o += 64)
        {
            byte[] d = o == 0 ? Head(1) : Sub(image, o, 64);
            bool blank = true; foreach (byte b in d) if (b != 0xFF) blank = false;
            if (!blank) Do('W', o >> 14, 0x8000 + (o & 0x3FFF), d, 1000);
            if ((o & 511) == 0) Progress(what, (int)(100L * (done + o - from) / total));
        }
    }

    // ---------------------------------------------------------------- finding a cluster that has no firmware
    // It listens for 0.3 s, crashes, restarts, and so on. One header per window, never two: the second would be taken for a program.
    bool Hunt(int seconds)
    {
        byte[] h = { 0, 0x10, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0x50, 0x50, 0x34, 4, 0, 0, 0 };
        int sum = 0; for (int i = 0; i < 16; i++) sum += h[i];
        h[16] = (byte)(sum >> 8); h[17] = (byte)sum;
        Stopwatch w = Stopwatch.StartNew();
        for (int n = 1; w.ElapsedMilliseconds < seconds * 1000; n++)
        {
            try
            {
                port.DiscardInBuffer();
                port.Write(h, 0, 18);
                Take(18, 150);
                byte[] r = Take(4, 250);
                if (r[0] == 3 && r[1] == 9 && r[2] == 0 && r[3] == 0x0C)
                {
                    port.ReadTimeout = 1500;
                    byte[] p = new byte[Rescue.Kernel.Length + 2];
                    p[0] = 0x04; p[1] = 0x00; Rescue.Kernel.CopyTo(p, 2);
                    LoaderBlock(p, "resident program");
                    Thread.Sleep(50);
                    L(string.Format("The factory loader answered (attempt {0}, {1:F1} s).", n, w.ElapsedMilliseconds / 1000.0));
                    return true;
                }
            }
            catch (TimeoutException) { }
            catch (Stop) { }
            Thread.Sleep(230 + random.Next(170));       // longer than the listening window
        }
        return false;
    }
    bool Recover()
    {
        for (int k = 1; k <= 8; k++)
        {
            L("Looking for the cluster, " + k + "/8...");
            Progress(k < 3 ? "Connection lost, looking for the cluster. Leave everything on" : "Still looking. Disconnect the car battery for 10 s, then reconnect it", -1);
            if (Hunt(30)) return true;
            try { Launch(Rescue.Kernel, "Resident program in place."); Thread.Sleep(100); return true; }
            catch (Stop e) { L("  " + e.Message.Replace("\n", " ")); }
            catch (TimeoutException) { }
            catch (IOException) { }
        }
        return false;
    }

    // ---------------------------------------------------------------- the steps
    void InstallGuard(ClusterInfo ci)
    {
        int[] c = ci.Crc;
        int level = Firmware.GuardLevel(c[7]);
        while (level != Firmware.GuardOn)
        {
            int k = level < 5 ? 0 : level == 5 ? 1 : 2, want = k == 0 ? 5 : k == 1 ? 6 : Firmware.GuardOn;
            WaitReboot();
            string what = "Writing the start-up guard " + (k + 1) + "/3, do not switch anything off";
            Progress(what, -1);
            Launch(Rescue.Guard[k], what + "...");
            byte[] r = Report(4 + 1 + 2 + 16 + 6 + 2, "A4G1", null);
            int[] now = new int[8];
            for (int i = 0; i < 8; i++) now[i] = U16(r, 7 + 2 * i);
            L(string.Format("Status {0:X2}, {1:F2} us per word (30 to 40 allowed)", r[4], U16(r, 5) / 32.0 / 8.0));
            Refus(r[4]);
            LogCrc(now);
            bool ok = r[4] == 0x40 && Firmware.GuardLevel(now[7]) == want;
            for (int i = 0; i < 7; i++) if (now[i] != c[i]) ok = false;
            if (!ok) throw new Stop("The start-up guard was not written as expected. Nothing was erased. Do not write anything else, and keep the log file.");
            L("Write verified.");
            c = now; level = want;
        }
    }

    // Everything but the erase: the code that erases is not even sent.
    void Rehearse(int[] before)
    {
        WaitReboot();
        L("Rehearsal 1/2: resident program and timings");
        Progress("Rehearsal, nothing is erased", -1);
        Launch(Rescue.Kernel, "Resident program in place."); Thread.Sleep(100);
        Unchanged(before);
        Rows(0x4000, 0x6000, "Rehearsal, nothing is erased", 0, 0x2000);        // page 1 is already identical: nothing gets written
        Unchanged(before);
        Order('Q', 0, 0, null, 0, 0);

        L("Rehearsal 2/2: simulated failure");
        for (int k = 1; k <= 8; k++)
        {
            WaitReboot();
            Progress("Rehearsal, simulated failure", -1);
            Launch(Rescue.Crash, "Simulated failure " + k + "/8, looking for the cluster...");
            if (!Hunt(6)) { L("  missed, there is only one chance per try"); continue; }
            Unchanged(before);
            Rows(0x4000, 0x4800, "Rehearsal through the factory loader", 0, 0x800);
            Unchanged(before);
            Order('Q', 0, 0, null, 0, 0);
            L("Rehearsal passed.");
            return;
        }
        throw new Stop("The rehearsal failed: the cluster could not be reached after a simulated failure. Nothing was erased, and the cluster works as before.\n\nAnother cable or COM port may help.");
    }
    void Unchanged(int[] before)
    {
        int[] c = KernelState();
        bool ok = healthy; for (int i = 0; i < 8; i++) if (c[i] != before[i]) ok = false;
        if (!ok) throw new Stop("The rehearsal gave unexpected values. Nothing was erased. Keep the log file.");
    }

    bool EraseAndWrite()
    {
        int new0 = CrcWith(0, null, false), new1 = CrcWith(1, null, false), last = CrcWith(0, Head(2), false), nearly = CrcWith(0, Head(1), false);
        int blank0 = CrcWith(0, Head(0), true), blank1 = CrcWith(1, null, true);
        bool erase = true; int lost = 0, failed = 0;
        const string what = "Rewriting, do not switch anything off";
        while (true)
        {
            try
            {
                int[] c = KernelState();
                if (!healthy) { L("[FAILED] unexpected timings, or pages 2 to 7 not as expected"); return false; }
                if (c[0] == new0 && c[1] == new1) return true;
                if (erase)
                {
                    L("Erasing pages 0 and 1...");
                    Progress("Erasing, do not switch anything off", -1);
                    for (int i = 0; i < Rescue.Eraser.Length; i += 64) Do('P', 0, 0x0B00 + i, Sub(Rescue.Eraser, i, 64), 1000);
                    byte[] key = new byte[64]; for (int i = 0; i < 64; i++) key[i] = 0xE5;
                    Do('X', 0, 0, key, 4000);
                    Do('W', 0, 0x8000, Head(0), 1000);         // the stop loop before anything else
                    c = KernelState();
                    if (!healthy || c[0] != blank0 || c[1] != blank1) throw new Refused(0x24);
                    L("Erased, everything else is intact.");
                    erase = false;
                }
                L("Writing...");
                Do('W', 0, 0x8000, Head(0), 1000);
                Rows(0x4000, 0x6000, what, 0, 0x6000);
                Rows(0, 0x4000, what, 0x2000, 0x6000);
                Progress(what, -1);
                c = KernelState();
                if (!healthy || c[0] != nearly && c[0] != last && c[0] != new0 || c[1] != new1) throw new Refused(0x33);
                Do('W', 0, 0x8000, Head(2), 1000);
                Do('W', 0, 0x8000, Head(3), 1000);             // the witness comes last: the cluster can start again
                c = KernelState();
                if (healthy && c[0] == new0 && c[1] == new1) return true;
                throw new Refused(0x33);
            }
            catch (Refused e)
            {
                L("  the cluster reported " + e.Message);
                if (e.Code == 0x21 || e.Code == 0x22 || e.Code == 0x31 || ++failed > 4) return false;
                L("  erasing again."); erase = true;
            }
            catch (TimeoutException)
            {
                L("CONNECTION LOST. Do not switch anything off.");
                if (++lost > 12 || !Recover()) return false;
            }
        }
    }

    ClusterInfo Finish()
    {
        if (!EraseAndWrite())
            throw new Stop("The rewrite is not complete. Leave the ignition on and the battery connected, check the cable, then click \"Finish the rewrite\".\n\nKeep the file " + PendingName + " in the Backups folder.");
        L("Pages 0 and 1 written and verified.");
        try { Order('Q', 0, 0, null, 0, 0); } catch (TimeoutException) { }
        WaitReboot();
        L("Final check...");
        ClusterInfo fin = Check(Stamp());
        if (!fin.Ok || fin.Table == null || fin.Crc[0] != CrcWith(0, null, false) || fin.Crc[1] != CrcWith(1, null, false))
            throw new Stop("The final check does not match. Do not write anything else, and keep the log file.");
        File.Delete(Pending(Folder));
        L("Final check: all good.");
        return fin;
    }

    // ---------------------------------------------------------------- entry points
    public static bool CanRewrite(ClusterInfo c) { return c != null && c.Live && c.Ok && !c.Other && c.Table != null && c.Crc[1] == Firmware.OrigCrc[1]; }

    public ClusterInfo Rewrite(int options)
    {
        string stamp = Stamp();
        ClusterInfo ci = Check(stamp);
        if (!CanRewrite(ci)) throw new Stop("Rewriting only works on a cluster whose options were installed by this tool. On any other one, use \"Write options\". Nothing was written.");
        bool guard = Firmware.GuardLevel(ci.Crc[7]) != Firmware.GuardOn;
        if (!Confirm("Prepare a rewrite of the options area?" +
            "\n\nEXPERIMENTAL: so far this has only been done on one real cluster. You do not need it to install the options, \"Write options\" does that without erasing anything." +
            "\n\nOn after this: " + Names(options) + ". Leftovers of earlier changes are removed and all the option slots become free again." +
            "\n\nThis starts with a full backup, about 3 minutes, which only reads. You will be asked again before anything is written, and before anything is erased." +
            "\n\nAbout " + (guard ? 9 : 7) + " minutes in total. Engine off, ignition on, battery charger connected, laptop on mains power.")) throw new Cancelled();

        WaitReboot();
        byte[] flash = ReadFlash(ci, null, stamp);
        image = Firmware.CleanImage(flash, options);
        if (image == null) throw new Stop("The stock content could not be rebuilt from the backup. Nothing was written.");
        if (Firmware.Crc(image, 0, 0x4000) == ci.Crc[0]) { L("Already clean, nothing to rewrite."); return ci; }

        Writing = true;
        try
        {
            if (guard)
            {
                if (!Warn("Install the start-up guard?" +
                    "\n\nEXPERIMENTAL: this tool has only installed it on a simulated cluster so far." +
                    "\n\nIt is a small routine that keeps the cluster reachable over OBD if the rewrite is interrupted. Erasing without it is not allowed." +
                    "\n\nIt changes the start address of the cluster, for good. If this write fails, the cluster will not start any more and only BDM can bring it back." +
                    "\n\nThe backup is saved. Do not touch the ignition, the cable or the battery.", "Install guard")) throw new Cancelled();
                InstallGuard(ci);
                WaitReboot();
                L("Starting through the guard...");
                ci = Check(Stamp());
                if (!CanRewrite(ci) || Firmware.GuardLevel(ci.Crc[7]) != Firmware.GuardOn) throw new Stop("The cluster does not read as expected with its guard. Nothing was erased. Keep the log file.");
            }
            Rehearse(ci.Crc);
            WaitReboot();
            if (!Warn("Erase and rewrite now?" +
                "\n\nEXPERIMENTAL: so far this has only been done on one real cluster." +
                "\n\nThe backup is saved and the rehearsal passed." +
                "\n\nThe cluster stays dark for about 2 minutes, this is normal. Do not touch the ignition, the cable or the battery." +
                "\n\nIf the connection drops, the tool looks for the cluster and carries on by itself. If that fails, the cluster stays dead until the rewrite is finished, or until it is reprogrammed over BDM.", "Erase and rewrite")) throw new Cancelled("Cancelled, nothing was erased.");
            Launch(Rescue.Kernel, "Resident program in place."); Thread.Sleep(100);
            Unchanged(ci.Crc);
            Save(PendingName, image);
            return Finish();
        }
        finally { Writing = false; }
    }

    // Finishes an interrupted rewrite with the content saved before the erase.
    public ClusterInfo Resume()
    {
        image = File.ReadAllBytes(Pending(Folder));
        if (!Firmware.IsImage(image)) throw new Stop("The file " + PendingName + " is damaged. Nothing was written.");
        if (!Warn("Finish the interrupted rewrite?" +
            "\n\nThe tool looks for the cluster, then erases and writes pages 0 and 1 again. Only do this on the cluster that was being rewritten." +
            "\n\nIgnition on, engine off, battery charger connected, laptop on mains power.", "Finish rewrite")) throw new Cancelled();
        Writing = true;
        try
        {
            if (!Recover()) throw new Stop("The cluster was not found. Leave the ignition on, check the cable, and try again.");
            return Finish();
        }
        finally { Writing = false; }
    }
}
