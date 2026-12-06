// Reading Mac OS Extended (HFS+ and HFSX) drives: memory cards, USB sticks and disks formatted on a Mac. Deleting a file
// takes its entry out of the drive's catalog, but older copies of the catalog's pieces are often still in the drive's
// journal (a record of recent changes) and in catalog pieces no longer used; they still say where the file's blocks are.
// lang.py: only Lang.T texts (the rest are the drive's own names); messages and notes are marked with Shown(...).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Kudurescue.Core
{
    /// <summary>
    /// A Mac OS Extended drive (Apple's "HFS+", and "HFSX", the case-sensitive kind), opened read-only. Everything is in
    /// big-endian order. The volume header (at byte 1024) says where the special files are: the allocation file (one bit
    /// per block), the catalog (a B-tree of folders and files: name, parent folder, dates and the first 8 pieces of each
    /// file) and the extents file (the pieces after the eighth). A journaled drive also has a journal, where each change to
    /// those files is written first, so earlier versions of catalog pieces stay in it until it goes round.
    /// </summary>
    public sealed class HfsPlusVolume : IVolume, IFreeSpace
    {
        /// <summary>The folder ID of the top folder, and of the made-up folder above it.</summary>
        private const uint RootId = 2, RootParentId = 1;
        /// <summary>The catalog file's and the extents file's own IDs.</summary>
        private const uint ExtentsFileId = 3, CatalogFileId = 4, AllocationFileId = 6;
        /// <summary>The volume header attribute that says the drive keeps a journal.</summary>
        private const uint JournaledBit = 0x2000;
        /// <summary>How much of the journal or the catalog is read at a time.</summary>
        private const int ChunkBytes = 4 << 20;

        /// <summary>True when closing this closes the drive.</summary>
        private readonly bool _ownsDevice;
        /// <summary>The allocation file's bits, read once (null until needed).</summary>
        private byte[] _bitmap;
        /// <summary>The special files.</summary>
        private Fork _allocation, _extents, _catalog;
        /// <summary>The pieces after the eighth of files, from the live extents file: (file ID, fork) → pieces in order.</summary>
        private Dictionary<(uint, byte), List<ExtentRecord>> _liveExtents;

        /// <summary>A Mac drive (made by Open).</summary>
        private HfsPlusVolume(IBlockDevice device, bool ownsDevice)
        {
            Device = device;
            _ownsDevice = ownsDevice;
        }

        /// <summary>The drive.</summary>
        public IBlockDevice Device { get; }
        /// <summary>The file system's name.</summary>
        public string FormatName => CaseSensitive ? "Mac OS Extended (case-sensitive)" : "Mac OS Extended";
        /// <summary>True for HFSX, where upper and lower case names are different files.</summary>
        public bool CaseSensitive { get; private set; }
        /// <summary>How big a block is.</summary>
        public int ClusterSize { get; private set; }
        /// <summary>How many blocks there are.</summary>
        public long TotalBlocks { get; private set; }
        /// <summary>The block holding the journal's details (0 without a journal).</summary>
        public long JournalInfoBlock { get; private set; }
        /// <summary>True when the drive keeps a journal.</summary>
        public bool Journaled { get; private set; }
        /// <summary>The next ID the drive would give a file or folder (IDs found above it are made up).</summary>
        public uint NextId { get; private set; }

        /// <summary>Where a block starts, in bytes.</summary>
        public long ClusterOffset(long cluster) => cluster * ClusterSize;

        // ------------------------------------------------------------------ opening

        /// <summary>True when these first bytes of a drive (at least 1026) are a Mac OS Extended volume header.</summary>
        public static bool Looks(byte[] start)
        {
            if (start == null || start.Length < 1028) return false;
            var signature = BE16(start, 1024);
            var version = BE16(start, 1026);
            return (signature == 0x482B && version == 4) || (signature == 0x4858 && version == 5);
        }

        /// <summary>True when these first bytes (at least 36) are an APFS container, the format Macs use since 2017.</summary>
        public static bool LooksApfs(byte[] start) =>
            start != null && start.Length >= 36 && start[32] == (byte)'N' && start[33] == (byte)'X' && start[34] == (byte)'S' && start[35] == (byte)'B';

        /// <summary>Opens a drive as Mac OS Extended.</summary>
        public static HfsPlusVolume Open(IBlockDevice device, bool ownsDevice = true)
        {
            var start = new byte[1536];
            if (device.Length < 4096) throw new InvalidDataException(Shown("This drive isn't formatted as Mac OS Extended."));
            device.Read(0, start, 0, start.Length);
            if (!Looks(start)) throw new InvalidDataException(Shown("This drive isn't formatted as Mac OS Extended."));
            var h = 1024;
            var blockSize = BE32(start, h + 40);
            var total = BE32(start, h + 44);
            if (blockSize < 512 || blockSize > (1 << 20) || (blockSize & (blockSize - 1)) != 0 || total == 0)
                throw new InvalidDataException(Shown("The start of this Mac OS Extended drive is damaged."));
            var v = new HfsPlusVolume(device, ownsDevice)
            {
                CaseSensitive = BE16(start, h) == 0x4858,
                ClusterSize = (int)blockSize,
                TotalBlocks = total,
                JournalInfoBlock = BE32(start, h + 12),
                NextId = BE32(start, h + 64)
            };
            v.Journaled = (BE32(start, h + 4) & JournaledBit) != 0 && v.JournalInfoBlock > 0 && v.JournalInfoBlock < total;
            v._allocation = Fork.Read(start, h + 112);
            v._extents = Fork.Read(start, h + 192);
            v._catalog = Fork.Read(start, h + 272);
            if (v._catalog.LogicalSize < 1024 || !v.Valid(v._catalog)) throw new InvalidDataException(Shown("This Mac OS Extended drive's list of files can't be found."));
            v._liveExtents = v.ReadLiveExtents();
            // The special files may have more than 8 pieces themselves.
            v._catalog = v.Whole(v._catalog, CatalogFileId);
            v._allocation = v.Whole(v._allocation, AllocationFileId);
            return v;
        }

        // ------------------------------------------------------------------ forks (a file's data, in pieces)

        /// <summary>A piece of a file: a run of blocks.</summary>
        public struct Extent
        {
            /// <summary>The first block.</summary>
            public uint Start;
            /// <summary>How many blocks.</summary>
            public uint Count;
        }

        /// <summary>One file's data (its "fork"): its size and where its blocks are.</summary>
        public sealed class Fork
        {
            /// <summary>How many bytes it holds.</summary>
            public long LogicalSize;
            /// <summary>How many blocks it takes.</summary>
            public uint TotalBlocks;
            /// <summary>Its pieces, in order.</summary>
            public List<Extent> Extents = new List<Extent>();

            /// <summary>How many blocks its pieces hold.</summary>
            public long Blocks => Extents.Sum(e => (long)e.Count);

            /// <summary>A fork as the drive keeps it (80 bytes: size, clump size, blocks, then 8 pieces).</summary>
            public static Fork Read(byte[] b, int at)
            {
                var f = new Fork { LogicalSize = (long)BE64(b, at), TotalBlocks = BE32(b, at + 12) };
                for (var i = 0; i < 8; i++)
                {
                    var e = new Extent { Start = BE32(b, at + 16 + i * 8), Count = BE32(b, at + 20 + i * 8) };
                    if (e.Count == 0) break;
                    f.Extents.Add(e);
                }
                return f;
            }
        }

        /// <summary>True when every piece of a fork is on the drive.</summary>
        private bool Valid(Fork f) => f.Extents.All(e => (long)e.Start + e.Count <= TotalBlocks);

        /// <summary>A special file with all its pieces (those after the eighth come from the extents file).</summary>
        private Fork Whole(Fork f, uint id)
        {
            if (f.Blocks >= f.TotalBlocks || !_liveExtents.TryGetValue((id, 0), out var more)) return f;
            var whole = new Fork { LogicalSize = f.LogicalSize, TotalBlocks = f.TotalBlocks, Extents = f.Extents.ToList() };
            foreach (var r in more.Where(r => r.StartBlock >= f.Blocks).OrderBy(r => r.StartBlock))
            {
                if (r.StartBlock != whole.Blocks) break;
                whole.Extents.AddRange(r.Extents);
            }
            return Valid(whole) ? whole : f;
        }

        /// <summary>Reads bytes of a fork.</summary>
        private void ReadFork(Fork f, long offset, byte[] buffer, int index, int count)
        {
            long pos = 0;
            foreach (var e in f.Extents)
            {
                var length = (long)e.Count * ClusterSize;
                if (count > 0 && offset < pos + length)
                {
                    var within = offset - pos;
                    var n = (int)Math.Min(count, length - within);
                    SafeRead.Read(Device, (long)e.Start * ClusterSize + within, buffer, index, n);
                    offset += n;
                    index += n;
                    count -= n;
                }
                pos += length;
                if (count == 0) return;
            }
            // Past the end of the fork: nothing there.
            Array.Clear(buffer, index, count);
        }

        // ------------------------------------------------------------------ B-trees

        /// <summary>A catalog or extents B-tree: how big its nodes are, how many, which are used, and its first leaf.</summary>
        private sealed class Tree
        {
            public Fork Fork;
            public int NodeSize;
            public uint TotalNodes, FirstLeaf;
            public byte[] Map = new byte[0];

            /// <summary>True when a node is in use (a node past the map counts as used).</summary>
            public bool Used(uint node)
            {
                var i = node / 8;
                return i >= Map.Length || (Map[i] & (0x80 >> (int)(node % 8))) != 0;
            }
        }

        /// <summary>Reads a B-tree's header node and its map of nodes in use.</summary>
        private Tree OpenTree(Fork fork)
        {
            var first = new byte[512];
            ReadFork(fork, 0, first, 0, first.Length);
            if ((sbyte)first[8] != 1) throw new InvalidDataException(Shown("This Mac OS Extended drive's list of files is damaged."));
            var nodeSize = BE16(first, 32);
            if (nodeSize < 512 || nodeSize > 32768 || (nodeSize & (nodeSize - 1)) != 0) throw new InvalidDataException(Shown("This Mac OS Extended drive's list of files is damaged."));
            var t = new Tree { Fork = fork, NodeSize = nodeSize, FirstLeaf = BE32(first, 24), TotalNodes = BE32(first, 36) };
            t.TotalNodes = (uint)Math.Min(t.TotalNodes, Math.Max(0, fork.Blocks * ClusterSize / nodeSize));

            // The map: the header node's third record, then map nodes linked one after another.
            var map = new List<byte>();
            var node = ReadNode(t, 0);
            var seen = new HashSet<uint> { 0 };
            var records = Offsets(node, nodeSize);
            if (records != null && records.Length >= 4) map.AddRange(node.Skip(records[2]).Take(records[3] - records[2]));
            var next = BE32(node, 0);
            while (next != 0 && next < t.TotalNodes && seen.Add(next) && map.Count * 8L < t.TotalNodes)
            {
                node = ReadNode(t, next);
                if ((sbyte)node[8] != 2) break;
                records = Offsets(node, nodeSize);
                if (records == null || records.Length < 2) break;
                map.AddRange(node.Skip(records[0]).Take(records[1] - records[0]));
                next = BE32(node, 0);
            }
            t.Map = map.ToArray();
            return t;
        }

        /// <summary>Reads one node of a B-tree.</summary>
        private byte[] ReadNode(Tree t, uint node)
        {
            var b = new byte[t.NodeSize];
            ReadFork(t.Fork, (long)node * t.NodeSize, b, 0, b.Length);
            return b;
        }

        /// <summary>A node's record starts and, last, where its free space starts; null when the node doesn't hold together.</summary>
        private static int[] Offsets(byte[] b, int nodeSize, int at = 0)
        {
            int n = BE16(b, at + 10);
            if (n == 0 || n > (nodeSize - 14) / 8) return null;
            var offsets = new int[n + 1];
            var last = 13;
            for (var i = 0; i <= n; i++)
            {
                int o = BE16(b, at + nodeSize - 2 * (i + 1));
                if (o <= last || (o & 1) != 0 || o > nodeSize - 2 * (n + 1)) return null;
                offsets[i] = o;
                last = o;
            }
            return offsets[0] == 14 ? offsets : null;
        }

        /// <summary>True when the bytes at a place look like a leaf node: its kind, height and record table all fit.</summary>
        private static int[] Leaf(byte[] b, int at, int nodeSize) =>
            at + nodeSize <= b.Length && b[at + 8] == 0xFF && b[at + 9] == 1 ? Offsets(b, nodeSize, at) : null;

        // ------------------------------------------------------------------ catalog records

        /// <summary>A folder or file in the catalog (or a thread, which names one by its ID).</summary>
        private sealed class CatalogRecord
        {
            public short Type;
            public uint Parent;
            public string Name;
            public uint Id;
            public DateTime Created, Modified;
            public Fork Data;
            public bool Skip;
        }

        /// <summary>An extents file record: a file's pieces from block <see cref="StartBlock"/> of its data on.</summary>
        private sealed class ExtentRecord
        {
            public uint FileId;
            public byte ForkType;
            public uint StartBlock;
            public List<Extent> Extents = new List<Extent>();
        }

        /// <summary>A catalog record between two places of a node, or null when it isn't one.</summary>
        private CatalogRecord ParseCatalog(byte[] b, int start, int end)
        {
            if (end - start < 8) return null;
            int keyLength = BE16(b, start);
            if (keyLength < 6 || keyLength > 516) return null;
            int nameLength = BE16(b, start + 6);
            if (6 + 2 * nameLength != keyLength) return null;
            var data = start + 2 + keyLength;
            if (data + 2 > end) return null;
            var r = new CatalogRecord { Parent = BE32(b, start + 2), Name = Name(b, start + 8, nameLength), Type = (short)BE16(b, data) };
            if (r.Name == null) return null;
            switch (r.Type)
            {
                case 1: // folder
                    if (data + 88 > end || nameLength == 0) return null;
                    r.Id = BE32(b, data + 8);
                    r.Created = Date(BE32(b, data + 12));
                    r.Modified = Date(BE32(b, data + 16));
                    return r.Id >= RootId && r.Parent >= RootParentId ? r : null;
                case 2: // file
                    if (data + 248 > end || nameLength == 0) return null;
                    r.Id = BE32(b, data + 8);
                    r.Created = Date(BE32(b, data + 12));
                    r.Modified = Date(BE32(b, data + 16));
                    r.Data = Fork.Read(b, data + 88);
                    var ownerFlags = b[data + 41];
                    var type = Encoding.ASCII.GetString(b, data + 48, 4);
                    var creator = Encoding.ASCII.GetString(b, data + 52, 4);
                    // Kept compressed by the Mac (the data is elsewhere), hard links and aliases to other files.
                    r.Skip = (ownerFlags & 0x20) != 0 || (type == "hlnk" && creator == "hfs+") || (type == "slnk" && creator == "rhap");
                    return r.Id >= 16 && r.Parent >= RootId && r.Data.LogicalSize >= 0 ? r : null;
                case 3: // folder thread
                case 4: // file thread
                    if (data + 10 > end || keyLength != 6) return null;
                    int threadName = BE16(b, data + 8);
                    if (data + 10 + 2 * threadName > end) return null;
                    r.Id = r.Parent;
                    r.Parent = BE32(b, data + 4);
                    r.Name = Name(b, data + 10, threadName);
                    return r.Name != null ? r : null;
                default:
                    return null;
            }
        }

        /// <summary>An extents file record (always 10-byte key, 8 pieces), or null.</summary>
        private static ExtentRecord ParseExtents(byte[] b, int start, int end)
        {
            if (end - start != 76 || BE16(b, start) != 10 || b[start + 3] != 0 || (b[start + 2] != 0 && b[start + 2] != 0xFF)) return null;
            var r = new ExtentRecord { ForkType = b[start + 2], FileId = BE32(b, start + 4), StartBlock = BE32(b, start + 8) };
            for (var i = 0; i < 8; i++)
            {
                var e = new Extent { Start = BE32(b, start + 12 + i * 8), Count = BE32(b, start + 16 + i * 8) };
                if (e.Count == 0) break;
                r.Extents.Add(e);
            }
            return r.Extents.Count > 0 ? r : null;
        }

        /// <summary>A name written as big-endian UTF-16 (decomposed, as Macs keep them), put together the Windows way.</summary>
        private static string Name(byte[] b, int at, int length)
        {
            if (length > 255 || at + 2 * length > b.Length) return null;
            var chars = new char[length];
            for (var i = 0; i < length; i++)
            {
                var c = (char)BE16(b, at + 2 * i);
                // Control characters only appear in the drive's own hidden folders.
                if (c < 0x20 && c != 0 && c != '\r') return null;
                chars[i] = c;
            }
            var s = new string(chars);
            try { return s.Normalize(NormalizationForm.FormC); }
            catch (ArgumentException) { return s; }
        }

        /// <summary>A Mac date: seconds since the start of 1904, in UTC.</summary>
        private static DateTime Date(uint seconds) =>
            seconds == 0 ? DateTime.MinValue : new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds);

        /// <summary>The records of a leaf node, of either kind.</summary>
        private void ReadLeaf(byte[] b, int at, int nodeSize, int[] offsets, List<CatalogRecord> catalog, List<ExtentRecord> extents)
        {
            var n = offsets.Length - 1;
            // An extents node: every record is 76 bytes with a 10-byte key.
            var allExtents = true;
            for (var i = 0; i < n && allExtents; i++) allExtents = offsets[i + 1] - offsets[i] == 76 && BE16(b, at + offsets[i]) == 10;
            for (var i = 0; i < n; i++)
            {
                if (allExtents)
                {
                    var e = ParseExtents(b, at + offsets[i], at + offsets[i + 1]);
                    if (e != null) extents?.Add(e);
                }
                else
                {
                    var r = ParseCatalog(b, at + offsets[i], at + offsets[i + 1]);
                    if (r != null) catalog?.Add(r);
                }
            }
        }

        /// <summary>The live extents file's records.</summary>
        private Dictionary<(uint, byte), List<ExtentRecord>> ReadLiveExtents()
        {
            var found = new Dictionary<(uint, byte), List<ExtentRecord>>();
            if (_extents.LogicalSize < 512 || !Valid(_extents)) return found;
            Tree t;
            try { t = OpenTree(_extents); }
            catch (InvalidDataException) { return found; }
            var records = new List<ExtentRecord>();
            var seen = new HashSet<uint>();
            for (var node = t.FirstLeaf; node != 0 && node < t.TotalNodes && seen.Add(node);)
            {
                var b = ReadNode(t, node);
                var offsets = Leaf(b, 0, t.NodeSize);
                if (offsets == null) break;
                ReadLeaf(b, 0, t.NodeSize, offsets, null, records);
                node = BE32(b, 0);
            }
            foreach (var r in records)
            {
                if (!found.TryGetValue((r.FileId, r.ForkType), out var list)) found[(r.FileId, r.ForkType)] = list = new List<ExtentRecord>();
                list.Add(r);
            }
            return found;
        }

        // ------------------------------------------------------------------ allocation

        /// <summary>True when a block is used now.</summary>
        public bool IsUsed(long block)
        {
            if (block < 0 || block >= TotalBlocks) return true;
            var map = Bitmap();
            var i = block / 8;
            return i >= map.Length || (map[i] & (0x80 >> (int)(block % 8))) != 0;
        }

        /// <summary>The allocation file: one bit per block, the first block's bit the highest of the first byte.</summary>
        private byte[] Bitmap()
        {
            if (_bitmap != null) return _bitmap;
            var length = (int)Math.Min((TotalBlocks + 7) / 8, Math.Min(_allocation.LogicalSize, int.MaxValue));
            var map = new byte[Math.Max(0, length)];
            if (Valid(_allocation)) ReadFork(_allocation, 0, map, 0, map.Length);
            return _bitmap = map;
        }

        /// <summary>How many of a run of blocks are used now (by other files).</summary>
        public long CountUsed(long cluster, long length)
        {
            long used = 0;
            for (var c = cluster; c < cluster + length; c++) if (IsUsed(c)) used++;
            return used;
        }

        /// <summary>The free ranges of the drive.</summary>
        public IEnumerable<(long Start, long Length)> FreeRanges()
        {
            long start = -1;
            for (long c = 0; c <= TotalBlocks; c++)
            {
                var free = c < TotalBlocks && !IsUsed(c);
                if (free && start < 0) start = c;
                else if (!free && start >= 0)
                {
                    yield return (ClusterOffset(start), (c - start) * ClusterSize);
                    start = -1;
                }
            }
        }

        // ------------------------------------------------------------------ scan

        /// <summary>Folders the drive and the Mac keep for themselves: what was deleted in them isn't the person's.</summary>
        private static readonly string[] OwnFolders =
            { ".fseventsd", ".Spotlight-V100", ".DocumentRevisions-V100", ".TemporaryItems", ".HFS+ Private Directory Data\r", "\0\0\0\0HFS+ Private Data" };

        /// <summary>
        /// Lists the deleted files: the catalog as it is now says which files still exist; older copies of catalog pieces
        /// (in the journal, and in catalog pieces no longer used) name the others, with where their blocks were.
        /// </summary>
        public void Scan(QuickScan scan, CancellationToken cancel)
        {
            scan.ProgressLabel = Shown("Index entries");
            var catalog = OpenTree(_catalog);
            long journalStart = 0, journalLength = 0;
            if (Journaled) (journalStart, journalLength) = JournalPlace();
            var catalogChunks = ((long)catalog.TotalNodes * catalog.NodeSize + ChunkBytes - 1) / ChunkBytes;
            var journalChunks = (journalLength + ChunkBytes - 1) / ChunkBytes;
            scan.SetTotal(catalog.TotalNodes + journalChunks);

            var live = new List<CatalogRecord>();
            var old = new List<CatalogRecord>();
            var oldExtents = new List<ExtentRecord>();
            long done = 0;

            // The catalog, node by node: leaves in use are the files there now, the others hold earlier records.
            var perChunk = Math.Max(1, ChunkBytes / catalog.NodeSize);
            var buffer = new byte[perChunk * catalog.NodeSize];
            for (uint first = 0; first < catalog.TotalNodes; first += (uint)perChunk)
            {
                scan.Checkpoint(cancel);
                var count = (int)Math.Min(perChunk, catalog.TotalNodes - first);
                try { ReadFork(_catalog, (long)first * catalog.NodeSize, buffer, 0, count * catalog.NodeSize); }
                catch (IOException) { scan.Unreadable++; done += count; scan.SetDone(done); continue; }
                for (var k = 0; k < count; k++)
                {
                    var at = k * catalog.NodeSize;
                    var offsets = Leaf(buffer, at, catalog.NodeSize);
                    if (offsets != null) ReadLeaf(buffer, at, catalog.NodeSize, offsets, catalog.Used(first + (uint)k) ? live : old, oldExtents);
                }
                done += count;
                scan.SetDone(done);
            }

            // The journal: every leaf node written to it, wherever it is now.
            if (journalLength > 0)
            {
                var chunk = new byte[ChunkBytes + catalog.NodeSize];
                for (long pos = 0; pos < journalLength; pos += ChunkBytes)
                {
                    scan.Checkpoint(cancel);
                    var n = (int)Math.Min(chunk.Length, journalLength - pos);
                    try { SafeRead.Read(Device, journalStart + pos, chunk, 0, n); }
                    catch (IOException) { scan.Unreadable++; scan.SetDone(++done); continue; }
                    for (var at = 0; at < Math.Min(ChunkBytes, n); at += 512)
                    {
                        // Catalog nodes in the journal are the catalog's node size; extents nodes may be smaller.
                        foreach (var size in new[] { catalog.NodeSize, 4096, 1024, 512 }.Distinct())
                        {
                            if (at + size > n) continue;
                            var offsets = Leaf(chunk, at, size);
                            if (offsets == null) continue;
                            ReadLeaf(chunk, at, size, offsets, old, oldExtents);
                            break;
                        }
                    }
                    scan.SetDone(++done);
                }
            }

            foreach (var f in Deleted(live, old, oldExtents)) scan.Add(f);
        }

        /// <summary>The files on the drive now (not deleted), each with its folder and blocks. For the tests.</summary>
        public List<FoundFile> Existing()
        {
            var catalog = OpenTree(_catalog);
            var live = new List<CatalogRecord>();
            var seen = new HashSet<uint>();
            for (var node = catalog.FirstLeaf; node != 0 && node < catalog.TotalNodes && seen.Add(node);)
            {
                var b = ReadNode(catalog, node);
                var offsets = Leaf(b, 0, catalog.NodeSize);
                if (offsets == null) break;
                ReadLeaf(b, 0, catalog.NodeSize, offsets, live, null);
                node = BE32(b, 0);
            }
            var folders = live.Where(r => r.Type == 1).ToDictionary(r => r.Id, r => (r.Parent, r.Name));
            var extents = _liveExtents.ToDictionary(p => p.Key, p => p.Value);
            return live.Where(r => r.Type == 2 && !r.Skip).Select(r => Describe(r, PathOf(r.Parent, folders, out _), extents)).Where(f => f != null).ToList();
        }

        /// <summary>Where the journal is on the drive (0 length when it's elsewhere or can't be read).</summary>
        private (long Start, long Length) JournalPlace()
        {
            try
            {
                var info = new byte[52];
                SafeRead.Read(Device, JournalInfoBlock * ClusterSize, info, 0, info.Length);
                if ((BE32(info, 0) & 1) == 0) return (0, 0); // on another drive
                var start = (long)BE64(info, 36);
                var length = (long)BE64(info, 44);
                if (start <= 0 || length <= 0 || start + length > Device.Length) return (0, 0);
                return (start, length);
            }
            catch (IOException)
            {
                return (0, 0);
            }
        }

        /// <summary>The deleted files: records of files that aren't in the catalog now, with their folders put back.</summary>
        private List<FoundFile> Deleted(List<CatalogRecord> live, List<CatalogRecord> old, List<ExtentRecord> oldExtents)
        {
            var liveIds = new HashSet<uint>(live.Where(r => r.Type == 1 || r.Type == 2).Select(r => r.Id));
            // Folders by ID: as they are now, else as an earlier record had them.
            var folders = new Dictionary<uint, (uint Parent, string Name)>();
            foreach (var r in live.Where(r => r.Type == 1 || r.Type == 3)) folders[r.Id] = (r.Parent, r.Name);
            foreach (var r in old.Where(r => r.Type == 1 || r.Type == 3))
                if (!folders.ContainsKey(r.Id) && (r.Type == 1 || r.Name.Length > 0)) folders[r.Id] = (r.Parent, r.Name);

            // The pieces after the eighth, now or in earlier records.
            var extents = new Dictionary<(uint, byte), List<ExtentRecord>>();
            foreach (var r in _liveExtents.Values.SelectMany(l => l).Concat(oldExtents))
            {
                if (!extents.TryGetValue((r.FileId, r.ForkType), out var list)) extents[(r.FileId, r.ForkType)] = list = new List<ExtentRecord>();
                list.Add(r);
            }

            // Each deleted file once: its latest record (the one with more of its pieces known when they tie).
            var best = new Dictionary<uint, CatalogRecord>();
            foreach (var r in old.Where(r => r.Type == 2 && !r.Skip && !liveIds.Contains(r.Id) && (NextId == 0 || r.Id < NextId + 1000000)))
            {
                if (!best.TryGetValue(r.Id, out var b) || r.Modified > b.Modified || (r.Modified == b.Modified && r.Data.Blocks > b.Data.Blocks)) best[r.Id] = r;
            }

            var files = new List<FoundFile>();
            foreach (var r in best.Values)
            {
                var path = PathOf(r.Parent, folders, out var own);
                if (own || r.Name == ".DS_Store") continue;
                var f = Describe(r, path, extents);
                if (f != null) files.Add(f);
            }
            return files;
        }

        /// <summary>A folder's path from the top folder ("" for the top); <paramref name="own"/> is true inside the Mac's own folders.</summary>
        private static string PathOf(uint id, Dictionary<uint, (uint Parent, string Name)> folders, out bool own)
        {
            own = false;
            var parts = new List<string>();
            var seen = new HashSet<uint>();
            while (id != RootId && id != RootParentId)
            {
                if (!seen.Add(id) || parts.Count > 64 || !folders.TryGetValue(id, out var folder))
                {
                    parts.Add(QuickScan.LostFolders);
                    break;
                }
                if (OwnFolders.Contains(folder.Name)) own = true;
                parts.Add(Safe(folder.Name));
                id = folder.Parent;
            }
            parts.Reverse();
            return string.Join("\\", parts);
        }

        /// <summary>A file found, with where its blocks are and its chance of coming back whole.</summary>
        private FoundFile Describe(CatalogRecord r, string folder, Dictionary<(uint, byte), List<ExtentRecord>> extents)
        {
            var size = r.Data.LogicalSize;
            if (size < 0 || size > Device.Length) return null;
            var f = new FoundFile
            {
                Source = FoundSource.Index,
                Name = Safe(r.Name),
                Folder = folder,
                Size = size,
                InitializedSize = size,
                Created = r.Created,
                Modified = r.Modified,
                Kind = FileKinds.Of(r.Name),
                Runs = new List<DataRun>()
            };
            var needed = (size + ClusterSize - 1) / ClusterSize;
            var pieces = r.Data.Extents.ToList();
            long have = pieces.Sum(e => (long)e.Count);
            if (have < needed && extents.TryGetValue((r.Id, 0), out var more))
            {
                // Later pieces: the record that starts where the known ones end, again and again.
                var guard = 0;
                while (have < needed && guard++ < 10000)
                {
                    var next = more.FirstOrDefault(m => m.StartBlock == have);
                    if (next == null) break;
                    pieces.AddRange(next.Extents);
                    have += next.Extents.Sum(e => (long)e.Count);
                }
            }
            long vcn = 0;
            foreach (var e in pieces)
            {
                if (vcn >= needed) break;
                if ((long)e.Start + e.Count > TotalBlocks) break;
                var length = Math.Min(e.Count, needed - vcn);
                f.Runs.Add(new DataRun(vcn, e.Start, length));
                vcn += length;
            }
            if (vcn < needed)
            {
                f.Runs.Add(new DataRun(vcn, -1, needed - vcn));
                f.Note = Shown("This file was stored in many pieces and where the last ones were is no longer known, so its end is missing.");
            }
            QuickScan.SetChance(f, ClusterSize, CountUsed);
            return f;
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>A text people read, kept in English here and put into their language where it's shown.</summary>
        private static string Shown(string english) => english;

        /// <summary>A Mac name Windows can keep: a Mac shows a "/" where the drive has ":", and Windows allows neither.</summary>
        private static string Safe(string name) => name.Replace(':', '-').Replace('/', '-').Replace('\\', '-');

        /// <summary>Big-endian numbers.</summary>
        private static ushort BE16(byte[] b, int at) => (ushort)(b[at] << 8 | b[at + 1]);
        private static uint BE32(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
        private static ulong BE64(byte[] b, int at) => (ulong)BE32(b, at) << 32 | BE32(b, at + 4);

        /// <summary>Closes the drive when it's this one's own.</summary>
        public void Dispose()
        {
            if (_ownsDevice) Device.Dispose();
        }
    }
}
