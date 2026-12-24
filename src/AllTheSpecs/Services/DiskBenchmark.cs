using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AllTheSpecs.Services;

/// <param name="Random">Jump around the file instead of going through it in order.</param>
/// <param name="WriteCap">Most bytes the write half may send, to spare the drive.</param>
public sealed record BenchTest(string Name, string Meaning, int Block, int Queue, bool Random, long WriteCap);

/// <summary>Measures a drive with a temporary file, bypassing the Windows cache.</summary>
public static class DiskBenchmark
{
    private const long Mega = 1 << 20;
    private const FileOptions NoBuffering = (FileOptions)0x20000000;
    private const int Alignment = 4096;

    public const long FileSize = 1024 * Mega;

    public static readonly BenchTest[] Tests =
    [
        new("Tuần tự 1 MB, hàng đợi 8", "Chép file lớn: phim, bộ cài game", (int)Mega, 8, false, 4096 * Mega),
        new("Ngẫu nhiên 4 KB, hàng đợi 32", "Nhiều việc nhỏ cùng lúc: máy chủ, giải nén", 4096, 32, true, 1024 * Mega),
        new("Ngẫu nhiên 4 KB, hàng đợi 1", "Mở app và khởi động Windows", 4096, 1, true, 256 * Mega)
    ];

    /// <param name="report">Called with the test, whether it is the write half, and megabytes per second.</param>
    public static async Task RunAsync(string drive, long fileSize, TimeSpan perTest, Action<BenchTest, bool, double> report, CancellationToken stop)
    {
        // A normal user may not create files in the root of the Windows drive, but always in Temp.
        string temp = Path.GetTempPath();
        string folder = string.Equals(Path.GetPathRoot(temp), Path.GetPathRoot(drive), StringComparison.OrdinalIgnoreCase) ? temp : drive;
        string path = Path.Combine(folder, $"AllTheSpecs-{Guid.NewGuid():N}.tmp");
        if (new DriveInfo(drive).AvailableFreeSpace < fileSize * 2)
            throw new IOException($"Ổ cần trống ít nhất {Format.Memory((ulong)fileSize * 2)} để đo.");

        // Windows deletes the file when the handle closes, even if the app crashes.
        using var file = File.OpenHandle(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            FileOptions.Asynchronous | FileOptions.WriteThrough | FileOptions.DeleteOnClose | NoBuffering, fileSize);
        // Fill it first: reading never-written space returns zeros without touching the drive.
        await Measure(file, fileSize, new("", "", (int)Mega, 1, false, fileSize), true, TimeSpan.MaxValue, stop);
        foreach (var test in Tests)
            foreach (bool write in new[] { false, true })
                report(test, write, await Measure(file, fileSize, test, write, perTest, stop));
    }

    private static async Task<double> Measure(SafeFileHandle file, long fileSize, BenchTest test, bool write, TimeSpan time, CancellationToken stop)
    {
        long next = -1, done = 0, blocks = fileSize / test.Block, cap = write ? test.WriteCap / test.Block : long.MaxValue;
        var clock = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, test.Queue).Select(_ => Task.Run(async () =>
        {
            var buffer = AlignedBuffer(test.Block);
            Random.Shared.NextBytes(buffer.Span); // random data, because some drives compress
            while (clock.Elapsed < time)
            {
                stop.ThrowIfCancellationRequested();
                long n = Interlocked.Increment(ref next);
                if (n >= cap) break;
                long offset = (test.Random ? Random.Shared.NextInt64(blocks) : n % blocks) * test.Block;
                if (write) await RandomAccess.WriteAsync(file, buffer, offset, stop).ConfigureAwait(false);
                else await RandomAccess.ReadAsync(file, buffer, offset, stop).ConfigureAwait(false);
                Interlocked.Add(ref done, test.Block);
            }
        }, stop)));
        return done / clock.Elapsed.TotalSeconds / 1e6;
    }

    /// <summary>Unbuffered access needs memory that starts on a sector boundary.</summary>
    private static Memory<byte> AlignedBuffer(int size)
    {
        var array = GC.AllocateUninitializedArray<byte>(size + Alignment, pinned: true);
        int skip = (int)(Marshal.UnsafeAddrOfPinnedArrayElement(array, 0) % Alignment);
        return array.AsMemory(skip == 0 ? 0 : Alignment - skip, size);
    }
}
