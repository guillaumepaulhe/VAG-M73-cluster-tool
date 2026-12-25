// The needle sweep, the needle lighting, the programs loaded into RAM, and the known flash states.
// Cluster 8D0920900M M73 D56, MC68HC912DG128A microcontroller (8 pages of 16 KB, page 0 seen at 8000-BFFF).
using System;
using System.Collections.Generic;

static class Firmware
{
    // ------------------------------------------------------------------ free area in page 0: AC40-ADFF
    const int SlowAddr = 0xACC0, ZoneAddr = 0xAC40, ZoneLen = 0x1C0;
    const int Orig = 0xAC54;            // stock firmware function, copied into the area
    const int Count = 0x0C98;           // RAM byte the firmware never uses: position in the sweep
    const int MaxProg = 702;            // largest program ever loaded into a real cluster

    // Rev counter target, one value per frame (32 ms, 1 unit = 1.882 rpm). The curve was fitted from video
    // so that the rev counter follows the speedometer needle, which is more heavily damped.
    static readonly int[] Rpm = {
        164, 278, 403, 535, 642, 750, 861, 972, 1083, 1196, 1308, 1420, 1533, 1646, 1759, 1873, 1989, 2103, 2213, 2326, 2451, 2567, 2665,
        2744, 2806, 2849, 2885, 2915, 2938, 2950, 2955, 2965, 2990, 2990, 2945, 2870, 2776, 2676, 2572, 2464, 2353, 2242, 2129, 2016, 1903,
        1790, 1677, 1563, 1451, 1338, 1226, 1111, 997, 890, 778, 655, 541, 422, 324, 247, 188, 142, 108, 81, 61, 46, 34 };
    const int Speed = 2900, SpeedFrames = 35;   // speed: step to about 260 km/h for 35 frames

    // Called once per frame, just before the needle positions are sent to the second microcontroller.
    static byte[] FastSweep()
    {
        Asm a = new Asm(0xAD00);
        a.W(0xF6, 0x0B72).Bne("out");                       // output test running: leave it alone
        a.W(0xF7, 0x0273).Beq("arm");                       // ignition off: arm
        a.W(0xF6, Count).Beq("out").B(0xC1, Rpm.Length).Bhi("kill");
        a.W(0xFC, 0x01FB).Bne("kill");                      // engine running: stop at once
        a.W(0xFC, 0x0708).Bne("kill");                      // car moving: stop at once
        a.W(0xF6, Count).B(0xC1, SpeedFrames).Bhi("rpm");
        a.Movw(Speed, 0x068F);
        a.Def("rpm").Abs("table", 0xCE).B(0x87, 0x59, 0x1A, 0xE6, 0xEC, 0x00).W(0x7C, 0x0691);   // rpm = table[position]
        a.W(0x72, Count);
        a.Def("out").W(0x06, Orig);
        a.Def("arm").B(0xC6, 1).W(0x7B, Count).W(0x06, Orig);
        a.Def("kill").W(0x79, Count).W(0x06, Orig);
        if ((a.Count & 1) != 0) a.B(0xFF);
        a.Def("table", a.Here - 2);
        foreach (int v in Rpm) a.B(v >> 8, v);
        return a.Done();
    }

    // Needle lighting with the headlights off, from the very first frame after ignition on (the firmware waits 2.7 s).
    // Also called once per frame; then jumps to "next": the sweep, or the stock function.
    static byte[] Lighting(int addr, int next)
    {
        Asm a = new Asm(addr);
        a.Bset(0x019E, 0x04).B(0x1D, 0x01, 0x9E, 0x02);     // lighting option FD: needles stay lit
        a.W(0xF7, 0x0B72).Bne("out");                       // output test running: leave it alone
        a.W(0xF6, 0x0682).B(0xC5, 0x02).Bne("out");         // headlights on: leave it alone
        a.B(0xC5, 0x01).Bne("dial");                        // needles already lit by the firmware
        a.W(0xF7, 0x0273).Beq("out");                       // ignition off
        a.B(0xCA, 0x41).W(0x7B, 0x0682);                    // lamp group 0 on
        a.W(0xFC, 0x01AA).Bne("set").W(0xCC, 824);          // brightness wanted by the firmware, or full
        a.Def("set").W(0x7C, 0x0680);
        a.Def("dial").Movw(0, 0x067E);                      // same group, dials: off
        a.Def("out").W(0x06, next);
        if ((a.Count & 1) != 0) a.B(0xFF);
        return a.Done();
    }

    // First version of the sweep, slow. Never called; kept so that every installation ends up with
    // exactly the same flash content, hence the same checksum.
    static byte[] SlowSweep()
    {
        const int n = 97, last = 0x0C99;
        Asm a = new Asm(0xACC0);
        a.W(0xF6, 0x0B72).Bne("out");
        a.W(0xF7, 0x0273).Beq("arm");
        a.W(0xB6, Count).Beq("out").B(0x81, n).Bhi("kill");
        a.W(0xB6, 0x0B8B).W(0xB1, last).Beq("keep").W(0x7A, last).W(0x73, Count);
        a.Def("keep").B(0xC6, 1).W(0x7B, 0x0694).Def("out").W(0x06, Orig);
        a.Def("arm").B(0x86, n).W(0x7A, Count).W(0x06, Orig);
        a.Def("kill").W(0x79, Count).W(0x06, Orig);
        return a.Done();
    }

    // The whole area as it looks once installed. FF = byte left blank.
    // The firmware call (page 4, 9D80) points to AC46 (stock), then AC44 (sweep), then AC40 (disabled):
    // each step clears a single bit, and both the old and the new address are valid entry points.
    // AC40 is no longer used: options are now turned off through the table at AC90, see Table below.
    static byte[] Zone()
    {
        byte[] z = new byte[ZoneLen];
        for (int i = 0; i < z.Length; i++) z[i] = 0xFF;
        Put(z, 0xAC40, 0x20, 0x12);                                         // bra AC54 (stock)
        Put(z, 0xAC44, 0x20, 0x3E);                                         // bra AC84
        Asm d = new Asm(0xAC46);                                            // dispatcher: jump to the first non-zero address
        d.W(0xCE, 0xAC80).Def("l").B(0xED, 0x31).Beq("l").B(0x8D, 0xFF, 0xFF).Beq("orig").B(0x05, 0x40);
        d.Def("orig").B(0xED, 0x83, 0x18, 0x09, 0x40, 0x04, 0x93, 0x0A);    // ldy 3,s ; movb $0493,0,y ; rtc
        Put(z, 0xAC46, d.Done());
        Put(z, 0xAC80, 0x00, 0x00);                                         // first version: removed
        Put(z, 0xAC84, 0xCE, 0xAC, 0x90, 0x06, 0xAC, 0x49);                 // same dispatcher, table at AC90
        Put(z, 0xAC90, 0xAD, 0x00);
        Put(z, SlowAddr, SlowSweep());
        z[0xACF7 - ZoneAddr] = 0xFD;                                        // rehearsal byte
        Put(z, 0xAD00, FastSweep());
        return z;
    }
    static void Put(byte[] z, int addr, params byte[] b) { b.CopyTo(z, addr - ZoneAddr); }

    // ------------------------------------------------------------------ RAM programs
    const int Cop = 0x2017, Sr = 0x20CC, Dr = 0x20CF, Page = 0x20FF, FeeCtl = 0x20F7, Eeprom = 0x3800;

    class Run
    {
        public int Addr; public byte[] Data;
        public Run(int a, byte[] d) { Addr = a; Data = d; }
        public Run(int a, byte[] z, int n) { Addr = a; Data = new byte[n]; Array.Copy(z, a - ZoneAddr, Data, 0, n); }
    }

    static void Feed(Asm a) { a.Movb(0x55, Cop).Movb(0xAA, Cop); }
    // interrupts masked, serial port transmitting at 9600 baud
    static void Header(Asm a) { a.B(0x14, 0x50, 0xC7, 0x7B, 0x20, 0xC8, 0xC6, 0x34, 0x7B, 0x20, 0xC9, 0xC6, 8, 0x7B, 0x20, 0xCB, 0x87, 0xC7); }
    static void Send(Asm a, int from, int to) { a.W(0xCE, from).W(0xCD, to).Jsr("range"); }
    static void SendMagic(Asm a) { a.Abs("magic", 0xCE).Abs("magic_end", 0xCD).Jsr("range"); }
    static void Reboot(Asm a) { a.B(0xCC, 0x11, 0x11).W(0x7B, Cop).W(0x7A, Cop).Def("stop").Bra("stop"); }   // through the watchdog
    static void SendSum(Asm a, int sum, int tmp) { a.W(0xFC, sum).W(0x7C, tmp); Send(a, tmp, tmp + 2); }

    // sends [X, Y[ and accumulates the checksum
    static void Range(Asm a, int sum, int end)
    {
        a.Def("range").W(0x7D, end);
        a.Def("rl").W(0xBE, end).Beq("rx").B(0xE6, 0x30).W(0xF7, Sr).W(0x7B, Dr).B(0x87).W(0xF3, sum).W(0x7C, sum);
        a.Def("tx"); Feed(a); a.W(0x1F, Sr).Rel("tx", 0x40).Bra("rl");
        a.Def("rx").B(0x3D);
    }
    static void Magic(Asm a, string m) { a.Def("magic"); foreach (char c in m) a.B(c); a.Def("magic_end"); }

    // CRC-16/CCITT of each of the 8 flash pages
    static void SendCrcs(Asm a, int pg, int crc)
    {
        a.W(0x79, pg).Def("page").W(0xF6, pg).W(0x7B, Page).B(0xCC, 0xFF, 0xFF, 0xCE, 0x80, 0x00).Def("byte"); Feed(a);
        a.B(0xA8, 0x30, 0xCD, 0, 8);
        a.Def("bit").B(0x59).Bcc("nx").B(0x88, 0x10, 0xC8, 0x21).Def("nx").Rel("bit", 0x04, 0x36).B(0x8E, 0xC0, 0x00).Bne("byte");
        a.W(0x7C, crc); Send(a, crc, crc + 2);
        a.W(0x72, pg).W(0xF6, pg).B(0xC1, 8).Bcs("page");
    }

    // Read only: registers, CRC of the 8 pages, EEPROM.
    static byte[] BuildCheck()
    {
        const int sum = 0x0700;
        Asm a = new Asm(0x0400);
        Header(a); a.W(0x7C, sum); SendMagic(a);
        Send(a, 0x2010, 0x2017); Send(a, 0x20EE, 0x20F4);
        foreach (int p in new int[] { 0, 4 }) { a.B(0xC6, p).W(0x7B, Page); Send(a, 0x20F4, 0x20F8); }
        SendCrcs(a, sum + 2, sum + 4);
        a.B(0xC6, 0).W(0x7B, Page); Send(a, 0xAC40, 0xACC0);
        a.B(0xC6, 4).W(0x7B, Page); Send(a, 0x9D40, 0x9DC0);
        Send(a, Eeprom, 0x4000); SendSum(a, sum, sum + 4); Reboot(a); Range(a, sum, sum + 6); Magic(a, "A4P1");
        return a.Done();
    }

    // Read only: the 128 KB of flash.
    static byte[] BuildDump()
    {
        const int sum = 0x0700, pg = 0x0702;
        Asm a = new Asm(0x0400);
        Header(a); a.W(0x7C, sum); SendMagic(a); a.W(0x79, pg);
        a.Def("p").W(0xF6, pg).W(0x7B, Page); Send(a, 0x8000, 0xC000);
        a.W(0x72, pg).W(0xF6, pg).B(0xC1, 8).Bcs("p");
        SendSum(a, sum, 0x0708); Reboot(a); Range(a, sum, 0x0706); Magic(a, "A4D1");
        return a.Done();
    }

    const int Sum = 0x0800, St = 0x0802, Tm = 0x0804, T0 = 0x0806, Cr = 0x0808, Pg = 0x080A, PEnd = 0x080C, DEnd = 0x080E, Buf = 0x0900;

    // checks done before any write: program intact, right chip, flash idle
    static void Guards(Asm a, int page)
    {
        Header(a); a.W(0x7C, Sum).W(0x7C, Tm).W(0x79, St).B(0xCE, 4, 0);
        a.Def("ck"); Feed(a); a.B(0xE6, 0x30, 0x87).W(0xF3, Sum).W(0x7C, Sum).Abs("END", 0x8E).Bne("ck");
        a.Abs("CKS", 0xBC).Beq("a1").Bset(St, 0x01);
        a.Def("a1").B(0x87, 0xC7).W(0x7C, Sum);
        a.B(0xFC, 0x20, 0xEE, 0x8C, 0, 0x8C).Beq("a2").Bset(St, 0x02);
        a.Def("a2").Movb(page, Page).B(0xF6, 0x20, 0xF4, 0xFA, 0x20, 0xF7).Beq("a3").Bset(St, 0x04);
        a.Def("a3");
    }
    // timed rehearsal into RAM: the write only happens if each word takes 30 to 40 us
    static void Rehearsal(Asm a)
    {
        a.B(0xCE, 4, 0).W(0xCD, Buf).B(0xCC, 4, 0x40).W(0x7C, DEnd);
        a.B(0xFC, 0x20, 0x84).W(0x7C, T0).Jsr("burst").B(0xFC, 0x20, 0x84).W(0xB3, T0).W(0x7C, Tm);
        a.W(0x8C, 8200).Bcs("bad").W(0x8C, 9600).Bls("a4").Def("bad").Bset(St, 0x10);
        a.Def("a4").W(0xF6, St);
    }
    static void Burst(Asm a) { a.Def("burst").B(0xEC, 0x31, 0x6C, 0x71); Feed(a); a.Delay(85).W(0xBE, DEnd).Bne("burst").B(0x3D); }
    static void ReportHead(Asm a) { a.Def("report"); SendMagic(a); Send(a, St, St + 1); Send(a, Tm, Tm + 2); SendCrcs(a, Pg, Cr); }
    static byte[] Seal(Asm a)       // checksum of the program itself
    {
        a.Def("END").Def("CKS").B(0, 0);
        byte[] c = a.Done();
        int s = 0; for (int i = 0; i < c.Length - 2; i++) s += c[i];
        c[c.Length - 2] = (byte)(s >> 8); c[c.Length - 1] = (byte)s;
        return c;
    }

    // Writes blank ranges of page 0. Never erases anything.
    static byte[] BuildZone(List<Run> runs)
    {
        Asm a = new Asm(0x0400);
        Guards(a, 0);
        foreach (Run r in runs) a.W(0xCC, r.Addr + r.Data.Length).W(0x7C, DEnd).W(0xCE, r.Addr).Jsr("blank");
        Rehearsal(a);
        a.Beq("go").Abs("report", 0x06).Def("go").Bset(St, 0x40);
        for (int i = 0; i < runs.Count; i++)
        {
            if (i == 0) a.Abs("DATA", 0xCE);
            a.Abs("E" + i, 0xCC).W(0x7C, DEnd).W(0xCD, runs[i].Addr).Jsr("prog");
        }
        ReportHead(a);
        a.Movb(0, Page); Send(a, ZoneAddr, ZoneAddr + ZoneLen); SendSum(a, Sum, Cr); Reboot(a);
        a.Def("blank"); Feed(a); a.B(0xEC, 0x31, 0x8C, 0xFF, 0xFF).Beq("b1").Bset(St, 0x08).Def("b1").W(0xBE, DEnd).Bne("blank").B(0x3D);
        a.Def("prog"); Feed(a);
        a.Movb(1, FeeCtl).B(0xCC, 0xFF, 0xFF, 0x6C, 0x40).Delay(40).Movb(9, FeeCtl).Delay(24).Jsr("burst");
        a.Movb(8, FeeCtl).Delay(24).Movb(0, FeeCtl).Delay(16); Feed(a); a.B(0x3D);
        Burst(a); Range(a, Sum, PEnd); Magic(a, "A4Z1");
        if ((a.Count & 1) != 0) a.B(0xA7);
        a.Def("DATA");
        for (int i = 0; i < runs.Count; i++) a.Bytes(runs[i].Data).Def("E" + i);
        return Seal(a);
    }

    // Programs a single word that is already written, only turning 1 bits into 0.
    static byte[] BuildWord(int page, int addr, int old, int data)
    {
        int row = addr & ~63;
        Asm a = new Asm(0x0400);
        Guards(a, page);
        a.W(0xFC, addr).W(0x8C, old).Beq("a5").Bset(St, 0x08).Def("a5");
        Rehearsal(a);
        a.Bne("report").Bset(St, 0x40);
        a.Abs("DATA", 0xCE).Abs("END", 0xCC).W(0x7C, DEnd).W(0xCD, addr);
        a.Movb(1, FeeCtl).B(0xCC, 0xFF, 0xFF, 0x6C, 0x40).Delay(40).Movb(9, FeeCtl).Delay(24).Jsr("burst");
        a.Movb(8, FeeCtl).Delay(24).Movb(0, FeeCtl).Delay(16); Feed(a);
        ReportHead(a);
        a.Movb(page, Page); Send(a, row, row + 64); SendSum(a, Sum, Cr); Reboot(a);
        Burst(a); Range(a, Sum, PEnd); Magic(a, "A4X1");
        if ((a.Count & 1) != 0) a.B(0xA7);
        a.Def("DATA").B(data >> 8, data);
        return Seal(a);
    }

    // splits the area into ranges to write, then into programs of a reasonable size
    static List<List<Run>> Chunks(byte[] z)
    {
        List<Run> all = new List<Run>();
        for (int row = 0; row < ZoneLen; row += 64)
        {
            int start = -1, end = 0;
            for (int i = 0; i < 64; i += 2)
            {
                if (z[row + i] == 0xFF && z[row + i + 1] == 0xFF) continue;
                if (start >= 0 && i - end > 8) { all.Add(new Run(ZoneAddr + row + start, z, end - start)); start = -1; }
                if (start < 0) start = i;
                end = i + 2;
            }
            if (start >= 0) all.Add(new Run(ZoneAddr + row + start, z, end - start));
        }
        List<List<Run>> r = new List<List<Run>>();
        List<Run> cur = new List<Run>();
        foreach (Run q in all)
        {
            cur.Add(q);
            if (BuildZone(cur).Length <= MaxProg) continue;
            cur.RemoveAt(cur.Count - 1); r.Add(cur);
            cur = new List<Run>(); cur.Add(q);
        }
        r.Add(cur);
        return r;
    }

    // ------------------------------------------------------------------ known states
    public class State
    {
        public int Crc0, Crc4, Next; public byte[] Prog; public bool Zone; public Sweep Sweep;
        public State(int c0, int c4, int next, Sweep s) { Crc0 = c0; Crc4 = c4; Next = next; Sweep = s; }
    }
    public enum Sweep { None, Partial, Active, Off, Slow, Unknown }

    public static readonly int[] OrigCrc = { 0x3D9A, 0x4EDB, 0x6322, 0xBA3B, 0x5AF9, 0x45BB, 0x44A7, 0xF7B4 };
    // page 7 with the start-up guard: partly written, written, then active on forced restart, clock fault and power-up
    static readonly int[] GuardCrc = { 0x9CAC, 0x1EA8, 0x03DE, 0xC003, 0xE4DB, 0xF31D, 0x6D79, 0xE7A3 };
    public static bool Known(int page, int crc) { return crc == OrigCrc[page] || page == 7 && Array.IndexOf(GuardCrc, crc) >= 0; }
    // 0 = no guard, 5 = written, 6 = on forced restart, GuardOn = complete, -1 = unknown
    public const int GuardOn = 8;
    public static int GuardLevel(int crc) { int i = Array.IndexOf(GuardCrc, crc); return crc == OrigCrc[7] ? 0 : i < 0 ? -1 : i + 1; }
    public const int Active = 7, Off = 8;
    public static readonly State[] States = {
        new State(0x3D9A, 0x5AF9, 1, Sweep.None),       // 0 stock
        new State(0x291B, 0x5AF9, 2, Sweep.Partial),    // 1
        new State(0xA1BC, 0x5AF9, 3, Sweep.Partial),    // 2
        new State(0x79ED, 0x5AF9, 6, Sweep.Partial),    // 3 area written
        new State(0xBE7A, 0xE1B5, 5, Sweep.None),       // 4 first version removed
        new State(0x36DD, 0xE1B5, 6, Sweep.Partial),    // 5
        new State(0x79ED, 0xE1B5, 7, Sweep.Partial),    // 6 ready to switch
        new State(0x79ED, 0xBB05, -1, Sweep.Active),    // 7 sweep active; from here on, see Table
        new State(0x79ED, 0x0E65, -1, Sweep.Off),       // 8 disabled for good by an earlier version of this tool
        new State(0x63B3, 0xE1B5, 4, Sweep.Slow) };     // 9 first version active

    // expected CRCs of the programs generated above; verified at startup
    static readonly int[] ProgCrc = { 0x571A, 0xA024, 0xCD1B, 0xCA7E, 0x6329, 0xBBFC, 0xCA7E, 0x1A89, 0xF230, 0xE1A5 };
    public static byte[] Check, Dump;
    static byte[] fast, trip;

    public static void Init()
    {
        byte[] z = Zone();
        fast = FastSweep();
        Check = BuildCheck(); Dump = BuildDump();
        List<List<Run>> c = Chunks(z);
        if (c.Count != 3) throw new InvalidOperationException("unexpected layout");
        for (int i = 0; i < 3; i++) Set(i, BuildZone(c[i]), true);
        Set(3, BuildWord(4, 0x9D80, 0x4602, 0xFFFD), false);
        List<Run> r = new List<Run>(); r.Add(new Run(0xAD00, z, 64)); r.Add(new Run(0xAD40, z, 64)); Set(4, BuildZone(r), true);
        r = new List<Run>(); r.Add(new Run(0xAD80, z, 64)); r.Add(new Run(0xADC0, z, 16)); r.Add(new Run(0xAC90, z, 2));
        r.Add(new Run(0xAC84, z, 6)); r.Add(new Run(0xAC44, z, 2)); r.Add(new Run(0xAC40, z, 2)); Set(5, BuildZone(r), true);
        Set(6, BuildWord(4, 0x9D80, 0x4600, 0xFDFF), false);            // AC46 -> AC44: sweep active
        Set(9, BuildWord(0, 0xAC80, 0xACC0, 0x0000), false);            // removes the first version
        byte[][] all = All();
        for (int i = 0; i < all.Length; i++)
            if (ProgCrc.Length != all.Length || Crc(all[i], 0, all[i].Length) != ProgCrc[i]) throw new InvalidOperationException("internal program damaged");
        // same check for the lighting: page CRCs read back from a real cluster
        Table t = new Table(); t.Codes = OldCode | 1 << SweepOpt + LightOpt; t.Slot = 3; t.Cur = SweepOpt | LightOpt;
        trip = Trip.Code(); Rescue.Init();
        if (t.Crc0() != 0x93B9 || Crc(trip, 0, trip.Length) != Trip.Crc) throw new InvalidOperationException("internal program damaged");
    }

    // ------------------------------------------------------------------ options
    // The dispatcher at AC84 jumps to the first non-zero address of the table at AC90. To change the options, the new
    // address is written in the next slot (no effect yet), then the current slot is cleared: one word, and the switch is done.
    // Nothing is ever erased, so each change uses up one slot out of 24. The last one has to stay blank.
    public const int SweepOpt = 1, LightOpt = 2, TripOpt = 4;
    const int TableAddr = 0xAC90, Slots = 24, OldCode = 1;
    static readonly int[] Entry = { Orig, 0xAD00, 0xAE80, 0xAE40, Trip.Addr, Trip.Addr + 6, Trip.Addr + 12, Trip.Addr + 18 };     // indexed by options
    const int TripChunk = 128;          // the trip computer is written in pieces of this size
    static int TripChunks { get { return (trip.Length + TripChunk - 1) / TripChunk; } }

    public class Step { public byte[] Prog; public bool Zone; public int Crc0, Crc4; }

    public class Table
    {
        public int Slot, Cur = SweepOpt, Next = -1;     // slot in use, its options, options already written in the next slot
        public bool Clean;                              // rewritten by this tool: the first, slow sweep is gone
        public int Codes;                               // code present: bit 0 = first lighting version (AE00, unused), bit n = Entry[n]
        public int TripDone;                            // pieces of the trip computer present
        public int TripFix = Trip.Fixes.Length;         // words already corrected; less than all of them: first version
        bool TripReady { get { return TripDone == TripChunks && TripFix == Trip.Fixes.Length; } }
        public int Left { get { return Slots - 2 - Slot; } }    // changes still possible

        // Page 0 CRC for this content. CRCs are linear: start from the known one and add the differences.
        public int Crc0()
        {
            byte[] d = new byte[0x4000];
            for (int i = 0; i < Slot; i++) Diff(d, TableAddr + 2 * i, 0, i == 0 ? Entry[SweepOpt] : 0xFFFF);
            Diff(d, TableAddr + 2 * Slot, Entry[Cur], Slot == 0 ? Entry[SweepOpt] : 0xFFFF);
            if (Clean) { byte[] z = Zone(); for (int a = SlowAddr; a < 0xAD00; a++) d[a - 0x8000] = (byte)(z[a - ZoneAddr] ^ 0xFF); }
            if (Next >= 0) Diff(d, TableAddr + 2 * Slot + 2, Entry[Next], 0xFFFF);
            for (int k = 0; k < 4; k++)
                if ((Codes >> k & 1) != 0) { byte[] c = Code(k); for (int i = 0; i < c.Length; i++) d[(k == 0 ? 0xAE00 : Entry[k]) - 0x8000 + i] = (byte)(c[i] ^ 0xFF); }
            for (int i = 0; i < Math.Min(TripDone * TripChunk, trip.Length); i++) d[Trip.Addr - 0x8000 + i] = (byte)(trip[i] ^ 0xFF);
            for (int i = TripFix; i < Trip.Fixes.Length; i++) Diff(d, Trip.Fixes[i][0], Trip.Fixes[i][1], 0xFFFF);
            return States[Active].Crc0 ^ Crc(d, 0, d.Length) ^ Crc(new byte[d.Length], 0, d.Length);
        }
        static void Diff(byte[] d, int addr, int now, int before) { int x = now ^ before; d[addr - 0x8000] = (byte)(x >> 8); d[addr - 0x7FFF] = (byte)x; }

        // writes the new options in the next slot, along with their code if it is not there yet
        public Step Prepare(int options)
        {
            List<Run> r = new List<Run>();
            int o = options & (SweepOpt | LightOpt);
            if (o >= LightOpt && (Codes >> o & 1) == 0) { r.Add(new Run(Entry[o], Code(o))); Codes |= 1 << o; }
            r.Add(new Run(TableAddr + 2 * Slot + 2, new byte[] { (byte)(Entry[options] >> 8), (byte)Entry[options] }));
            Next = options;
            return Done(BuildZone(r), true);
        }
        // writes the trip computer itself, still unused at this point, or corrects its first version
        public void PrepareTrip(List<Step> l)
        {
            while (TripDone < TripChunks)
            {
                List<Run> r = new List<Run>();
                for (int i = TripDone * TripChunk; i < Math.Min((TripDone + 1) * TripChunk, trip.Length); i += 64)
                {
                    byte[] row = new byte[Math.Min(64, trip.Length - i)];
                    Array.Copy(trip, i, row, 0, row.Length); r.Add(new Run(Trip.Addr + i, row));
                }
                TripDone++;
                l.Add(Done(BuildZone(r), true));
            }
            while (TripFix < Trip.Fixes.Length)
            {
                int[] f = Trip.Fixes[TripFix++];
                l.Add(Done(BuildWord(0, f[0], f[1], f[2]), false));
            }
        }
        // the code behind an entry has to be there
        public bool Has(int options)
        {
            int o = options & (SweepOpt | LightOpt);
            return options < 0 || (o < LightOpt || (Codes >> o & 1) != 0) && (options < TripOpt || TripReady);
        }
        // clears the current slot: the next one takes over
        public Step Switch()
        {
            byte[] p = BuildWord(0, TableAddr + 2 * Slot, Entry[Cur], 0);
            Slot++; Cur = Next; Next = -1;
            return Done(p, false);
        }
        Step Done(byte[] p, bool zone)
        {
            if (p.Length > MaxProg) throw new InvalidOperationException("program too large");
            Step s = new Step(); s.Prog = p; s.Zone = zone; s.Crc0 = Crc0(); s.Crc4 = States[Active].Crc4; return s;
        }
    }
    static byte[] Code(int k)
    {
        if (k == 0) return new byte[] { 0x1C, 0x01, 0x9E, 0x04, 0x1D, 0x01, 0x9E, 0x02, 0x1E, 0x06, 0x82, 0x02, 0x10, 0x1F, 0x06, 0x82, 0x01, 0x0B,
            0xF7, 0x0B, 0x72, 0x26, 0x06, 0x18, 0x03, 0x00, 0x00, 0x06, 0x7E, 0x06, 0xAD, 0x00 };
        return k < LightOpt ? new byte[0] : Lighting(Entry[k], Entry[k & SweepOpt]);
    }

    // Reads the table. z holds the flash of page 0 from "at" on. Null unless everything, CRC included, is as expected.
    public static Table ReadTable(byte[] z, int at, int[] crc)
    {
        if (crc[4] != States[Active].Crc4) return null;
        for (int i = 1; i < 8; i++) if (i != 4 && !Known(i, crc[i])) return null;
        Table t = new Table();
        int o = TableAddr - at;
        while (t.Slot < Slots - 1 && z[o + 2 * t.Slot] == 0 && z[o + 2 * t.Slot + 1] == 0) t.Slot++;
        t.Cur = Array.IndexOf(Entry, z[o + 2 * t.Slot] << 8 | z[o + 2 * t.Slot + 1]);
        if (t.Cur < 0 || t.Slot > Slots - 2) return null;
        int n = z[o + 2 * t.Slot + 2] << 8 | z[o + 2 * t.Slot + 3];
        if (n != 0xFFFF && (t.Next = Array.IndexOf(Entry, n)) < 0) return null;
        foreach (bool clean in new bool[] { false, true })
        foreach (int k in new int[] { 0, 1, 4, 5, 8, 9, 12, 13 })
            for (int v = 0; v < TripChunks + Trip.Fixes.Length + 1; v++)
            {
                t.Clean = clean; t.Codes = k; t.TripDone = Math.Min(v, TripChunks); t.TripFix = v <= TripChunks ? Trip.Fixes.Length : v - TripChunks - 1;
                if (t.Has(t.Cur) && t.Has(t.Next) && t.Crc0() == crc[0]) return t;
            }
        return null;
    }

    // Pages 0 and 1 with nothing but the wanted options, made from a backup of the same cluster. Null if the stock content cannot be rebuilt.
    public static byte[] CleanImage(byte[] flash, int options)
    {
        byte[] b = new byte[0x8000];
        Array.Copy(flash, b, b.Length);
        for (int i = ZoneAddr - 0x8000; i < Trip.Addr - 0x8000 + trip.Length; i++) b[i] = 0xFF;
        if (Crc(b, 0, 0x4000) != OrigCrc[0] || Crc(b, 0x4000, 0x4000) != OrigCrc[1]) return null;
        byte[] z = Zone();
        for (int a = SlowAddr; a < 0xAD00; a++) z[a - ZoneAddr] = 0xFF;
        Put(z, TableAddr, (byte)(Entry[options] >> 8), (byte)Entry[options]);
        z.CopyTo(b, ZoneAddr - 0x8000);
        int o = options & (SweepOpt | LightOpt);
        if (o >= LightOpt) Code(o).CopyTo(b, Entry[o] - 0x8000);
        if (options >= TripOpt) trip.CopyTo(b, Trip.Addr - 0x8000);
        return IsImage(b) ? b : null;
    }
    // The same check a cluster goes through: known options, known CRCs.
    public static bool IsImage(byte[] b)
    {
        if (b.Length != 0x8000) return false;
        int[] c = (int[])OrigCrc.Clone();
        c[0] = Crc(b, 0, 0x4000); c[1] = Crc(b, 0x4000, 0x4000); c[4] = States[Active].Crc4;
        return ReadTable(b, 0x8000, c) != null;
    }

    // Writes needed to go from a known flash to the wanted options.
    public static List<Step> Plan(int state, Table now, int options)
    {
        List<Step> l = new List<Step>();
        if (now == null)
        {
            int goal = options != 0 ? Active : state == 9 ? 4 : state;
            for (int s = state; s != goal; )
            {
                State a = States[s], b = States[a.Next]; Step q = new Step();
                q.Prog = a.Prog; q.Zone = a.Zone; q.Crc0 = b.Crc0; q.Crc4 = b.Crc4; l.Add(q); s = a.Next;
            }
            if (options == 0) return l;
            now = new Table();
        }
        if (now.Cur == options) return l;
        if (now.Next >= 0) l.Add(now.Switch());             // finish an interrupted change first
        if (now.Cur == options) return l;
        if (now.Left < 1) return null;
        if (options >= TripOpt) now.PrepareTrip(l);
        l.Add(now.Prepare(options)); l.Add(now.Switch());
        return l;
    }
    static void Set(int s, byte[] p, bool zone) { States[s].Prog = p; States[s].Zone = zone; }
    public static byte[][] All()
    {
        List<byte[]> l = new List<byte[]>(); l.Add(Check); l.Add(Dump);
        foreach (State s in States) if (s.Prog != null) l.Add(s.Prog);
        return l.ToArray();
    }

    public static int Crc(byte[] b, int o, int n)
    {
        int c = 0xFFFF;
        for (int i = 0; i < n; i++)
        {
            c ^= b[o + i] << 8;
            for (int k = 0; k < 8; k++) c = ((c & 0x8000) != 0 ? c << 1 ^ 0x1021 : c << 1) & 0xFFFF;
        }
        return c;
    }
    public static int Find(int[] c)
    {
        for (int i = 0; i < 8; i++) if (i != 0 && i != 4 && !Known(i, c[i])) return -1;
        for (int k = 0; k < States.Length; k++) if (c[0] == States[k].Crc0 && c[4] == States[k].Crc4) return k;
        return -1;
    }
    // unknown flash: look at the content itself
    public static Sweep Guess(byte[] f)
    {
        int h = 4 * 0x4000 + 0x1D7E;
        if (f[h] != 0x4A || f[h + 1] != 0xAC) return Sweep.Unknown;
        if (f[h + 2] == 0x46 && f[h + 3] == 2) return Sweep.None;
        if (f[h + 3] != 0) return Sweep.Unknown;
        if (f[h + 2] == 0x40) return Sweep.Off;
        if (f[h + 2] != 0x44) return Sweep.Unknown;
        for (int i = 0; i < fast.Length; i++) if (f[0x2D00 + i] != fast[i]) return Sweep.Unknown;
        return Sweep.Active;
    }
}
