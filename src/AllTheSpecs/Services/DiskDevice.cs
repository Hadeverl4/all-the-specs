using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AllTheSpecs.Services;

/// <summary>Sends read-only health queries to one physical drive. Every command has a timeout.</summary>
public sealed class DiskDevice : IDisposable
{
    private const uint IoctlStorageQueryProperty = 0x2D1400, IoctlScsiPassThroughDirect = 0x4D014, IoctlAtaPassThrough = 0x4D02C;
    private const int TimeoutSeconds = 3;

    private readonly SafeFileHandle _handle;

    /// <param name="readWrite">Pass-through commands need it, and it needs administrator rights.</param>
    public DiskDevice(int number, bool readWrite)
    {
        const uint genericReadWrite = 0xC0000000, shareReadWrite = 3, openExisting = 3;
        _handle = CreateFile($@"\\.\PhysicalDrive{number}", readWrite ? genericReadWrite : 0, shareReadWrite, 0, openExisting, 0, 0);
        if (_handle.IsInvalid) throw new Win32Exception();
    }

    /// <summary>NVMe health log of a drive that Windows drives directly.</summary>
    public byte[] NvmeHealth()
    {
        const int header = 8, protocolData = 40, length = 512;
        var buffer = new byte[header + protocolData + length];
        var ints = MemoryMarshal.Cast<byte, int>(buffer.AsSpan());
        ints[0] = 50;           // StorageDeviceProtocolSpecificProperty
        ints[2] = 3;            // ProtocolTypeNvme
        ints[3] = 2;            // NVMeDataTypeLogPage
        ints[4] = 2;            // log page 2: SMART / health
        ints[6] = protocolData; // data offset
        ints[7] = length;
        Control(IoctlStorageQueryProperty, buffer);
        return buffer[(header + protocolData)..];
    }

    /// <summary>NVMe health log through a Realtek RTL9210/9211 USB bridge.</summary>
    public byte[] RealtekNvmeHealth() => Scsi(RealtekCdb(opcode: 0x02, cdw10: 0x02, 512), 512);

    /// <summary>NVMe controller identity through a Realtek USB bridge.</summary>
    public byte[] RealtekNvmeIdentify() => Scsi(RealtekCdb(opcode: 0x06, cdw10: 0x01, 4096), 4096);

    private static byte[] RealtekCdb(byte opcode, byte cdw10, ushort length)
    {
        var cdb = new byte[16];
        cdb[0] = 0xE4;
        BinaryPrimitives.WriteUInt16LittleEndian(cdb.AsSpan(1), length);
        cdb[3] = opcode;
        cdb[4] = cdw10;
        return cdb;
    }

    /// <summary>One 512-byte ATA read, natively or wrapped in SCSI for USB bridges.</summary>
    public byte[] Ata(byte command, byte feature, bool usb)
    {
        bool smart = command == 0xB0;
        byte mid = (byte)(smart ? 0x4F : 0), high = (byte)(smart ? 0xC2 : 0);
        if (usb) // SAT ATA PASS-THROUGH(16), PIO data-in
            return Scsi([0x85, 0x08, 0x0E, 0, feature, 0, 1, 0, 0, 0, mid, 0, high, 0, command, 0], 512);

        const int header = 48;
        var buffer = new byte[header + 512];
        var span = buffer.AsSpan();
        BinaryPrimitives.WriteUInt16LittleEndian(span, header);
        BinaryPrimitives.WriteUInt16LittleEndian(span[2..], 0x03); // drive ready, data in
        BinaryPrimitives.WriteInt32LittleEndian(span[8..], 512);
        BinaryPrimitives.WriteInt32LittleEndian(span[12..], TimeoutSeconds);
        BinaryPrimitives.WriteInt64LittleEndian(span[24..], header);
        new byte[] { feature, 1, 0, mid, high, 0xA0, command }.CopyTo(span[40..]);
        Control(IoctlAtaPassThrough, buffer);
        if ((buffer[46] & 1) != 0) throw new IOException("Ổ đĩa từ chối lệnh ATA");
        return buffer[header..];
    }

    private unsafe byte[] Scsi(ReadOnlySpan<byte> cdb, int length)
    {
        const int header = 56, sense = 32;
        var data = (byte*)NativeMemory.AlignedAlloc((nuint)length, 4096);
        try
        {
            new Span<byte>(data, length).Clear();
            var buffer = new byte[header + sense];
            var span = buffer.AsSpan();
            BinaryPrimitives.WriteUInt16LittleEndian(span, header);
            span[6] = (byte)cdb.Length;
            span[7] = sense;
            span[8] = 1; // data in
            BinaryPrimitives.WriteInt32LittleEndian(span[12..], length);
            BinaryPrimitives.WriteInt32LittleEndian(span[16..], TimeoutSeconds);
            BinaryPrimitives.WriteInt64LittleEndian(span[24..], (long)data);
            BinaryPrimitives.WriteInt32LittleEndian(span[32..], header);
            cdb.CopyTo(span[36..]);
            Control(IoctlScsiPassThroughDirect, buffer);
            if (buffer[2] != 0) throw new IOException($"Ổ đĩa từ chối lệnh SCSI (mã {buffer[2]})");
            return new ReadOnlySpan<byte>(data, length).ToArray();
        }
        finally { NativeMemory.AlignedFree(data); }
    }

    private void Control(uint code, byte[] buffer)
    {
        if (!DeviceIoControl(_handle, code, buffer, buffer.Length, buffer, buffer.Length, out _, 0)) throw new Win32Exception();
    }

    public void Dispose() => _handle.Dispose();

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, nint overlapped);
}
