using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace AllTheSpecs.Services;

/// <summary>CPU facts read from the CPUID instruction and the Windows topology API.</summary>
public sealed class CpuDetails
{
    public int PCores { get; private set; }
    public int ECores { get; private set; }
    public Dictionary<string, long> Caches { get; } = [];
    public string Signature { get; private set; } = "";
    public string CodeName { get; private set; } = "";
    public string Instructions { get; private set; } = "";

    public static CpuDetails Read()
    {
        var d = new CpuDetails();
        d.ReadTopology();
        if (X86Base.IsSupported) d.ReadCpuId();
        return d;
    }

    private void ReadCpuId()
    {
        var (maxLeaf, vendorEbx, _, _) = X86Base.CpuId(0, 0);
        var (sig, _, ecx, edx) = X86Base.CpuId(1, 0);
        int stepping = sig & 0xF, model = sig >> 4 & 0xF, family = sig >> 8 & 0xF;
        if (family is 6 or 15) model |= (sig >> 16 & 0xF) << 4;
        if (family == 15) family += sig >> 20 & 0xFF;
        Signature = $"Family {family}, Model {model}, Stepping {stepping}";

        bool intel = vendorEbx == 0x756E6547; // "Genu"
        if (intel && family == 6)
            CodeName = model switch
            {
                142 or 158 => "Kaby Lake / Coffee Lake",
                165 or 166 => "Comet Lake",
                125 or 126 => "Ice Lake",
                140 or 141 => "Tiger Lake",
                167 => "Rocket Lake",
                151 or 154 => "Alder Lake",
                183 or 186 or 191 => "Raptor Lake",
                170 => "Meteor Lake",
                189 => "Lunar Lake",
                197 or 198 => "Arrow Lake",
                _ => ""
            };

        var list = new List<string>();
        void Add(int reg, int bit, string name) { if ((reg >> bit & 1) != 0) list.Add(name); }
        Add(edx, 23, "MMX"); Add(edx, 25, "SSE"); Add(edx, 26, "SSE2"); Add(ecx, 0, "SSE3");
        Add(ecx, 9, "SSSE3"); Add(ecx, 19, "SSE4.1"); Add(ecx, 20, "SSE4.2");
        Add(ecx, 25, "AES"); Add(ecx, 28, "AVX"); Add(ecx, 12, "FMA3");
        if (maxLeaf >= 7)
        {
            var (_, ebx7, _, _) = X86Base.CpuId(7, 0);
            Add(ebx7, 5, "AVX2"); Add(ebx7, 16, "AVX-512F"); Add(ebx7, 29, "SHA");
            var (eax71, _, _, _) = X86Base.CpuId(7, 1);
            Add(eax71, 4, "AVX-VNNI");
        }
        if (intel) Add(ecx, 5, "VT-x");
        else Add(X86Base.CpuId(unchecked((int)0x80000001), 0).Ecx, 2, "AMD-V");
        Instructions = string.Join(", ", list);
    }

    private void ReadTopology()
    {
        const int relationAll = 0xFFFF;
        uint length = 0;
        GetLogicalProcessorInformationEx(relationAll, IntPtr.Zero, ref length);
        if (length == 0) return;
        var buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformationEx(relationAll, buffer, ref length)) return;
            var efficiency = new List<byte>();
            for (int offset = 0; offset < length;)
            {
                var p = buffer + offset;
                int relation = Marshal.ReadInt32(p), size = Marshal.ReadInt32(p, 4);
                if (relation == 0) efficiency.Add(Marshal.ReadByte(p, 9)); // RelationProcessorCore
                else if (relation == 2) // RelationCache
                {
                    int level = Marshal.ReadByte(p, 8), type = Marshal.ReadInt32(p, 16);
                    string key = $"L{level}{type switch { 1 => " lệnh", 2 => " dữ liệu", _ => "" }}";
                    Caches[key] = Caches.GetValueOrDefault(key) + (uint)Marshal.ReadInt32(p, 12);
                }
                offset += size;
            }
            // A higher efficiency class means a faster core; a single class means a non-hybrid CPU.
            if (efficiency.Count == 0) return;
            byte max = efficiency.Max();
            PCores = efficiency.Count(e => e == max);
            ECores = efficiency.Count - PCores;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(int relation, IntPtr buffer, ref uint length);
}
