// Tiny CPU12 assembler: raw bytes, labels, 8-bit relative branches and 16-bit absolute addresses.
using System;
using System.Collections.Generic;

class Asm
{
    struct Fix { public int Pos; public string Name; public bool Rel; }
    readonly int org;
    readonly List<byte> code = new List<byte>();
    readonly Dictionary<string, int> labels = new Dictionary<string, int>();
    readonly List<Fix> fixes = new List<Fix>();

    public Asm(int origin) { org = origin; }
    public int Here { get { return org + code.Count; } }
    public int Count { get { return code.Count; } }

    public Asm B(params int[] b) { foreach (int x in b) code.Add((byte)x); return this; }
    public Asm Bytes(byte[] b) { code.AddRange(b); return this; }
    public Asm W(int op, int word) { return B(op, word >> 8, word); }              // opcode + 16-bit word
    public Asm Def(string name) { labels[name] = Here; return this; }
    public Asm Def(string name, int value) { labels[name] = value; return this; }
    public Asm Rel(string name, params int[] op) { B(op); Add(name, true); code.Add(0); return this; }
    public Asm Abs(string name, params int[] op) { B(op); Add(name, false); code.Add(0); code.Add(0); return this; }
    void Add(string name, bool rel) { Fix f; f.Pos = code.Count; f.Name = name; f.Rel = rel; fixes.Add(f); }

    // instructions used everywhere
    public Asm Movb(int value, int addr) { return B(0x18, 0x0B, value, addr >> 8, addr); }
    public Asm Movw(int value, int addr) { return B(0x18, 0x03, value >> 8, value, addr >> 8, addr); }
    public Asm Bset(int addr, int mask) { return B(0x1C, addr >> 8, addr, mask); }
    public Asm Beq(string l) { return Rel(l, 0x27); }
    public Asm Bne(string l) { return Rel(l, 0x26); }
    public Asm Bhi(string l) { return Rel(l, 0x22); }
    public Asm Bls(string l) { return Rel(l, 0x23); }
    public Asm Bcs(string l) { return Rel(l, 0x25); }
    public Asm Bcc(string l) { return Rel(l, 0x24); }
    public Asm Bra(string l) { return Rel(l, 0x20); }
    public Asm Jsr(string l) { return Abs(l, 0x16); }
    public Asm Delay(int n) { return B(0x86, n, 0x04, 0x30, 0xFD); }               // ldaa #n ; dbne a,* : 3n cycles

    public byte[] Done()
    {
        byte[] o = code.ToArray();
        foreach (Fix f in fixes)
        {
            int t = labels[f.Name];
            if (f.Rel)
            {
                int d = t - (org + f.Pos + 1);
                if (d < -128 || d > 127) throw new InvalidOperationException("branch out of range: " + f.Name);
                o[f.Pos] = (byte)d;
            }
            else { o[f.Pos] = (byte)(t >> 8); o[f.Pos + 1] = (byte)t; }
        }
        return o;
    }
}
