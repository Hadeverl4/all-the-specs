using System.IO;
using System.IO.Enumeration;

namespace AllTheSpecs.Services;

public sealed class FolderNode(string name, string path, FolderNode? parent)
{
    public string Name { get; } = name;
    public string Path { get; } = path;
    public FolderNode? Parent { get; } = parent;
    public List<FolderNode> Children { get; internal set; } = [];
    /// <summary>Everything below, subfolders included.</summary>
    public long Size { get; internal set; }
}

public sealed record BigFile(string Path, long Size);

/// <summary>Adds up the size of every folder. Only reads names and sizes, never file contents.</summary>
public sealed class SpaceScanner(CancellationToken stop)
{
    private const int TopCount = 200, ParallelDepth = 12;
    // Links lead somewhere that is counted already; cloud files take no space until they are opened.
    private const FileAttributes OnlineOnly = (FileAttributes)0x400000 | FileAttributes.Offline;
    private static readonly EnumerationOptions Everything = new() { AttributesToSkip = 0, IgnoreInaccessible = false, BufferSize = 32768 };

    private readonly PriorityQueue<BigFile, long> _top = new();
    private long _files, _denied;

    public long Files => Interlocked.Read(ref _files);
    public long Denied => Interlocked.Read(ref _denied);
    public List<BigFile> TopFiles { get { lock (_top) return [.. _top.UnorderedItems.Select(i => i.Element).OrderByDescending(f => f.Size)]; } }

    public FolderNode Scan(string root)
    {
        var node = new FolderNode(root, root, null);
        Fill(node, 0);
        return node;
    }

    /// <summary>The files directly inside one folder.</summary>
    public static List<BigFile> FilesIn(string folder)
    {
        try { return [.. Entries(folder).Where(e => !e.Folder).Select(e => new BigFile(Path.Combine(folder, e.Name), e.Size))]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static FileSystemEnumerable<(string Name, bool Folder, long Size)> Entries(string folder) =>
        new(folder, (ref FileSystemEntry e) => (e.FileName.ToString(), e.IsDirectory, (e.Attributes & OnlineOnly) != 0 ? 0 : e.Length), Everything)
        {
            ShouldIncludePredicate = (ref FileSystemEntry e) => !e.IsDirectory || (e.Attributes & FileAttributes.ReparsePoint) == 0
        };

    private void Fill(FolderNode node, int depth)
    {
        stop.ThrowIfCancellationRequested();
        long own = 0;
        try
        {
            foreach (var (name, folder, size) in Entries(node.Path))
            {
                string path = Path.Combine(node.Path, name);
                if (folder) { node.Children.Add(new(name, path, node)); continue; }
                own += size;
                Interlocked.Increment(ref _files);
                Consider(path, size);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Interlocked.Increment(ref _denied); }

        if (depth < ParallelDepth && node.Children.Count > 1)
            Parallel.ForEach(node.Children, new ParallelOptions { CancellationToken = stop, MaxDegreeOfParallelism = Environment.ProcessorCount },
                child => Fill(child, depth + 1));
        else foreach (var child in node.Children) Fill(child, depth + 1);
        node.Size = own + node.Children.Sum(c => c.Size);
    }

    private long _smallestTop;

    private void Consider(string path, long size)
    {
        if (size <= Interlocked.Read(ref _smallestTop)) return;
        lock (_top)
        {
            _top.Enqueue(new(path, size), size);
            if (_top.Count <= TopCount) return;
            _top.Dequeue();
            _top.TryPeek(out _, out long smallest);
            Interlocked.Exchange(ref _smallestTop, smallest);
        }
    }
}
