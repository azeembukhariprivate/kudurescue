// A small Mac OS Extended drive made byte by byte, laid out like one made by Apple's own tool, with files deleted the
// way a Mac deletes them: for the tests and the self-test (Mac drives can't be made or changed on Windows).
// lang.py: only Lang.T texts (a made-up drive for the tests and the self-test; nothing in it is shown as the app's own words).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Kudurescue.Core
{
    /// <summary>
    /// An 8 MB journaled Mac OS Extended drive ("Mac Stick"). There now: Photos\beach.jpg, notes.txt, new.bin. Deleted,
    /// with older catalog pieces in the journal: Photos\party.jpg (in two pieces), Trip\map.png (Trip deleted too),
    /// huge.dat (ten pieces: the last two in an older piece of the extents file), reused.bin (its blocks now new.bin's)
    /// and .DS_Store; old.txt is only in a catalog piece no longer used.
    /// </summary>
    public static class HfsPlusSample
    {
        private const int Block = 4096, Blocks = 2048, NodeSize = 4096;
        private const long JournalStart = 3, JournalBlocks = 128, ExtentsStart = 131, CatalogStart = 163, TreeBlocks = 16;
        private const uint RootId = 2;

        /// <summary>A file or folder on the sample drive.</summary>
        private sealed class Entry
        {
            public uint Id, Parent;
            public string Name;
            public bool Folder;
            public byte[] Data = new byte[0];
            public List<(uint Start, uint Count)> Pieces = new List<(uint, uint)>();
            public string Type = "\0\0\0\0", Creator = "\0\0\0\0";
            public ushort FinderFlags;
        }

        /// <summary>The deleted files that come back whole, by their path, and the one whose blocks were used again.</summary>
        public sealed class Made
        {
            public Dictionary<string, byte[]> Recoverable = new Dictionary<string, byte[]>();
            public string Overwritten;
            public string[] Existing;
            public string Skipped;
        }

        /// <summary>Some bytes that differ from file to file.</summary>
        public static byte[] Content(int size, int seed)
        {
            var b = new byte[size];
            var x = (uint)(seed * 2654435761u + 12345);
            for (var i = 0; i < size; i++)
            {
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                b[i] = (byte)x;
            }
            return b;
        }

        /// <summary>Writes the drive into a file and says what's on it.</summary>
        public static Made Write(string path)
        {
            var image = new byte[(long)Block * Blocks];
            var used = new bool[Blocks];
            void Use(long start, long count) { for (var i = start; i < start + count; i++) used[i] = true; }

            Entry File(uint id, uint parent, string name, int size, int seed, params (uint, uint)[] pieces)
            {
                var e = new Entry { Id = id, Parent = parent, Name = name, Data = Content(size, seed), Pieces = pieces.ToList() };
                // The data is written where the file's blocks are (deleted files' too: deleting doesn't wipe them).
                var at = 0;
                foreach (var (start, count) in e.Pieces)
                {
                    var n = Math.Min(e.Data.Length - at, (int)count * Block);
                    if (n > 0) Array.Copy(e.Data, at, image, (long)start * Block, n);
                    at += n;
                }
                return e;
            }

            var root = new Entry { Id = RootId, Parent = 1, Name = "Mac Stick", Folder = true };
            var journal = new Entry { Id = 16, Parent = RootId, Name = ".journal", Data = new byte[JournalBlocks * Block], Type = "jrnl", Creator = "hfs+", FinderFlags = 0x5000 };
            journal.Pieces.Add(((uint)JournalStart, (uint)JournalBlocks));
            var journalInfo = new Entry { Id = 17, Parent = RootId, Name = ".journal_info_block", Data = new byte[Block], Type = "jinf", Creator = "hfs+", FinderFlags = 0x5000 };
            journalInfo.Pieces.Add((2, 1));
            var photos = new Entry { Id = 18, Parent = RootId, Name = "Photos", Folder = true };
            var trip = new Entry { Id = 22, Parent = RootId, Name = "Trip", Folder = true };

            // Deleted first, so that new.bin then writes over reused.bin's blocks.
            var party = File(21, 18, "party.jpg", 15000, 21, (183, 2), (190, 2));
            var map = File(23, 22, "map.png", 6000, 23, (192, 2));
            var old = File(24, RootId, "old.txt", 1000, 24, (194, 1));
            var reused = File(25, RootId, "reused.bin", 9000, 25, (185, 3));
            var dsStore = File(28, RootId, ".DS_Store", 6148, 28, (195, 2));
            var hugePieces = Enumerable.Range(0, 10).Select(i => ((uint)(200 + 2 * i), 1u)).ToArray();
            var huge = File(27, RootId, "huge.dat", 10 * Block - 100, 27, hugePieces);
            // There now.
            var beach = File(19, 18, "beach.jpg", 10000, 19, (179, 3));
            var notes = File(20, RootId, "notes.txt", 300, 20, (182, 1));
            var fresh = File(26, RootId, "new.bin", 9000, 26, (185, 3));

            var now = new List<Entry> { root, journal, journalInfo, photos, beach, notes, fresh };
            var before = new List<Entry> { root, journal, journalInfo, photos, beach, notes, trip, party, map, reused, huge, dsStore };

            Use(0, 3);
            Use(JournalStart, JournalBlocks);
            Use(ExtentsStart, TreeBlocks);
            Use(CatalogStart, TreeBlocks);
            foreach (var e in now.Where(e => !e.Folder)) foreach (var (s, c) in e.Pieces) Use(s, c);
            Use(Blocks - 1, 1);

            // The catalog: header node, the leaf as it is now (node 1), and a leaf no longer used (node 3) with old.txt.
            var catalog = CatalogStart * Block;
            var nowRecords = Records(now);
            Header(image, catalog, NodeSize, depth: 1, root: 1, leafRecords: nowRecords.Count, firstLeaf: 1, maxKey: 516, compare: 0xCF, attributes: 6, used: 2);
            Leaf(image, catalog + NodeSize, nowRecords);
            Leaf(image, catalog + 3 * NodeSize, Records(new List<Entry> { old }));
            // The extents file is empty now.
            Header(image, ExtentsStart * Block, NodeSize, depth: 0, root: 0, leafRecords: 0, firstLeaf: 0, maxKey: 10, compare: 0, attributes: 2, used: 1);

            // The journal: a header saying it's empty, and the last change still in it, with the catalog leaf as it was
            // before the deletions and the extents leaf that held huge.dat's last pieces.
            var j = JournalStart * Block;
            var oldExtents = new byte[NodeSize];
            Leaf(oldExtents, 0, new List<byte[]> { ExtentsRecord(27, 8, hugePieces.Skip(8).ToList()) });
            var oldCatalog = new byte[NodeSize];
            Leaf(oldCatalog, 0, Records(before));
            const int headerSize = 512, listSize = 4096;
            var list = j + headerSize;
            LE16(image, list, 3);                 // how many blocks it can hold, then how many it holds (block_info[0] counts)
            LE16(image, list + 2, 3);
            LE32(image, list + 4, listSize + 2 * NodeSize);
            LE64(image, list + 16 + 16, (catalog + NodeSize) / 512);
            LE32(image, list + 16 + 24, NodeSize);
            LE64(image, list + 16 + 32, (ExtentsStart * Block + NodeSize) / 512);
            LE32(image, list + 16 + 40, NodeSize);
            Array.Copy(oldCatalog, 0, image, list + listSize, NodeSize);
            Array.Copy(oldExtents, 0, image, list + listSize + NodeSize, NodeSize);
            var end = (long)headerSize + listSize + 2 * NodeSize;
            LE32(image, j, 0x4A4E4C78);           // "JNLx", written in the Mac's own (Intel) order
            LE32(image, j + 4, 0x12345678);
            LE64(image, j + 8, end);              // start = end: nothing left to replay
            LE64(image, j + 16, end);
            LE64(image, j + 24, JournalBlocks * Block);
            LE32(image, j + 32, listSize);
            LE32(image, j + 40, headerSize);
            LE32(image, j + 36, (uint)Checksum(image, j, 44));

            // The journal's details (block 2).
            BE32(image, 2 * Block, 1);            // the journal is on this drive
            BE64(image, 2 * Block + 36, (ulong)(JournalStart * Block));
            BE64(image, 2 * Block + 44, (ulong)(JournalBlocks * Block));

            // The allocation file (block 1): one bit per block.
            for (var b = 0; b < Blocks; b++) if (used[b]) image[Block + b / 8] |= (byte)(0x80 >> (b % 8));

            // The volume header, and its copy 1024 bytes before the end.
            var h = new byte[512];
            BE16(h, 0, 0x482B);
            BE16(h, 2, 4);
            BE32(h, 4, 0x00002100);               // journaled, cleanly unmounted
            Encoding.ASCII.GetBytes("HFSJ").CopyTo(h, 8);
            BE32(h, 12, 2);
            var date = MacDate(new DateTime(2024, 5, 1, 10, 0, 0, DateTimeKind.Utc));
            BE32(h, 16, date);
            BE32(h, 20, date);
            BE32(h, 28, date);
            BE32(h, 32, (uint)now.Count(e => !e.Folder));
            BE32(h, 36, (uint)now.Count(e => e.Folder && e.Id != RootId));
            BE32(h, 40, Block);
            BE32(h, 44, Blocks);
            BE32(h, 48, (uint)used.Count(u => !u));
            BE32(h, 52, 230);
            BE32(h, 56, 65536);
            BE32(h, 60, 65536);
            BE32(h, 64, 29);
            BE32(h, 68, 7);
            BE64(h, 72, 1);
            ForkData(h, 112, Block, 4096, (1, 1));
            ForkData(h, 192, TreeBlocks * Block, 65536, ((uint)ExtentsStart, (uint)TreeBlocks));
            ForkData(h, 272, TreeBlocks * Block, 65536, ((uint)CatalogStart, (uint)TreeBlocks));
            Array.Copy(h, 0, image, 1024, 512);
            Array.Copy(h, 0, image, image.Length - 1024, 512);

            System.IO.File.WriteAllBytes(path, image);
            return new Made
            {
                Recoverable = new Dictionary<string, byte[]>
                {
                    [@"Photos\party.jpg"] = party.Data, [@"Trip\map.png"] = map.Data, ["old.txt"] = old.Data, ["huge.dat"] = huge.Data
                },
                Overwritten = "reused.bin",
                Existing = new[] { @"Photos\beach.jpg", "notes.txt", "new.bin", ".journal", ".journal_info_block" },
                Skipped = ".DS_Store"
            };
        }

        // ------------------------------------------------------------------ catalog records

        /// <summary>The catalog records of these folders and files (each with its thread), in the catalog's order.</summary>
        private static List<byte[]> Records(List<Entry> entries)
        {
            var keyed = new List<(uint Parent, string Name, byte[] Record)>();
            foreach (var e in entries)
            {
                keyed.Add((e.Parent, e.Name, Concat(Key(e.Parent, e.Name), e.Folder ? FolderRecord(e, entries) : FileRecord(e))));
                keyed.Add((e.Id, string.Empty, Concat(Key(e.Id, string.Empty), Thread(e))));
            }
            // Parent first, then the name with upper and lower case alike (as HFS+ compares them).
            return keyed.OrderBy(k => k.Parent).ThenBy(k => k.Name.ToLowerInvariant(), StringComparer.Ordinal).Select(k => k.Record).ToList();
        }

        /// <summary>A catalog key: its length, the parent folder's ID and the name.</summary>
        private static byte[] Key(uint parent, string name)
        {
            var b = new byte[8 + 2 * name.Length];
            BE16(b, 0, (ushort)(6 + 2 * name.Length));
            BE32(b, 2, parent);
            BE16(b, 6, (ushort)name.Length);
            for (var i = 0; i < name.Length; i++) BE16(b, 8 + 2 * i, name[i]);
            return b;
        }

        /// <summary>A folder record (88 bytes).</summary>
        private static byte[] FolderRecord(Entry e, List<Entry> all)
        {
            var b = new byte[88];
            BE16(b, 0, 1);
            BE32(b, 4, (uint)all.Count(x => x.Parent == e.Id));
            BE32(b, 8, e.Id);
            Dates(b, 12);
            BE16(b, 42, 0x41ED);                  // a folder others may read
            return b;
        }

        /// <summary>A file record (248 bytes), with its data's place.</summary>
        private static byte[] FileRecord(Entry e)
        {
            var b = new byte[248];
            BE16(b, 0, 2);
            BE16(b, 2, 0x0002);                   // it has a thread
            BE32(b, 8, e.Id);
            Dates(b, 12);
            BE16(b, 42, 0x81A4);                  // a file others may read
            Encoding.ASCII.GetBytes(e.Type).CopyTo(b, 48);
            Encoding.ASCII.GetBytes(e.Creator).CopyTo(b, 52);
            BE16(b, 56, e.FinderFlags);
            var blocks = (uint)e.Pieces.Sum(p => p.Count);
            ForkData(b, 88, e.Data.Length, 0, e.Pieces.Take(8).ToArray(), blocks);
            return b;
        }

        /// <summary>A thread: the record that finds a folder or file by its ID.</summary>
        private static byte[] Thread(Entry e)
        {
            var b = new byte[10 + 2 * e.Name.Length];
            BE16(b, 0, (ushort)(e.Folder ? 3 : 4));
            BE32(b, 4, e.Parent);
            BE16(b, 8, (ushort)e.Name.Length);
            for (var i = 0; i < e.Name.Length; i++) BE16(b, 10 + 2 * i, e.Name[i]);
            return b;
        }

        /// <summary>An extents file record: a file's pieces from block <paramref name="startBlock"/> of its data on.</summary>
        private static byte[] ExtentsRecord(uint id, uint startBlock, List<(uint, uint)> pieces)
        {
            var b = new byte[76];
            BE16(b, 0, 10);
            BE32(b, 4, id);
            BE32(b, 8, startBlock);
            for (var i = 0; i < pieces.Count && i < 8; i++)
            {
                BE32(b, 12 + i * 8, pieces[i].Item1);
                BE32(b, 16 + i * 8, pieces[i].Item2);
            }
            return b;
        }

        /// <summary>Made, changed, attributes changed, opened and backed up, all on one day.</summary>
        private static void Dates(byte[] b, int at)
        {
            var d = MacDate(new DateTime(2024, 4, 20, 15, 30, 0, DateTimeKind.Utc));
            for (var i = 0; i < 4; i++) BE32(b, at + i * 4, d);
        }

        /// <summary>A fork's 80 bytes: size, clump size, blocks and up to 8 pieces.</summary>
        private static void ForkData(byte[] b, int at, long size, uint clump, (uint Start, uint Count)[] pieces, uint? totalBlocks = null)
        {
            BE64(b, at, (ulong)size);
            BE32(b, at + 8, clump);
            BE32(b, at + 12, totalBlocks ?? (uint)pieces.Sum(p => p.Count));
            for (var i = 0; i < pieces.Length && i < 8; i++)
            {
                BE32(b, at + 16 + i * 8, pieces[i].Start);
                BE32(b, at + 20 + i * 8, pieces[i].Count);
            }
        }

        private static void ForkData(byte[] b, int at, long size, uint clump, params (uint, uint)[] pieces) => ForkData(b, at, size, clump, pieces, null);

        // ------------------------------------------------------------------ B-tree nodes

        /// <summary>A B-tree's header node: the header record, 128 spare bytes and the map of nodes in use.</summary>
        private static void Header(byte[] image, long at, int nodeSize, int depth, uint root, int leafRecords, uint firstLeaf, int maxKey, byte compare, uint attributes, int used)
        {
            var n = new byte[nodeSize];
            n[8] = 1;
            BE16(n, 10, 3);
            var h = 14;
            BE16(n, h, (ushort)depth);
            BE32(n, h + 2, root);
            BE32(n, h + 6, (uint)leafRecords);
            BE32(n, h + 10, firstLeaf);
            BE32(n, h + 14, firstLeaf);
            BE16(n, h + 18, (ushort)nodeSize);
            BE16(n, h + 20, (ushort)maxKey);
            BE32(n, h + 22, (uint)(TreeBlocks * Block / nodeSize));
            BE32(n, h + 26, (uint)(TreeBlocks * Block / nodeSize - used));
            BE32(n, h + 32, 65536);
            n[h + 37] = compare;
            BE32(n, h + 38, attributes);
            for (var i = 0; i < used; i++) n[248 + i / 8] |= (byte)(0x80 >> (i % 8));
            BE16(n, nodeSize - 2, 14);
            BE16(n, nodeSize - 4, 120);
            BE16(n, nodeSize - 6, 248);
            BE16(n, nodeSize - 8, (ushort)(nodeSize - 8));
            Array.Copy(n, 0, image, at, nodeSize);
        }

        /// <summary>A leaf node holding these records.</summary>
        private static void Leaf(byte[] image, long at, List<byte[]> records)
        {
            var n = new byte[NodeSize];
            n[8] = 0xFF;
            n[9] = 1;
            BE16(n, 10, (ushort)records.Count);
            var pos = 14;
            for (var i = 0; i < records.Count; i++)
            {
                BE16(n, NodeSize - 2 * (i + 1), (ushort)pos);
                Array.Copy(records[i], 0, n, pos, records[i].Length);
                pos += records[i].Length;
            }
            if (pos > NodeSize - 2 * (records.Count + 1)) throw new InvalidOperationException("Too many records for one node.");
            BE16(n, NodeSize - 2 * (records.Count + 1), (ushort)pos);
            Array.Copy(n, 0, image, at, NodeSize);
        }

        // ------------------------------------------------------------------ bytes

        private static byte[] Concat(byte[] a, byte[] b)
        {
            var r = new byte[a.Length + b.Length];
            a.CopyTo(r, 0);
            b.CopyTo(r, a.Length);
            return r;
        }

        /// <summary>The journal header's checksum, as Macs work it out.</summary>
        private static int Checksum(byte[] b, long at, int length)
        {
            var sum = 0;
            for (var i = 0; i < length; i++) sum = (sum << 8) ^ (sum + b[at + i]);
            return ~sum;
        }

        private static uint MacDate(DateTime utc) => (uint)(utc - new DateTime(1904, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;

        private static void BE16(byte[] b, long at, ushort v) { b[at] = (byte)(v >> 8); b[at + 1] = (byte)v; }
        private static void BE32(byte[] b, long at, uint v) { BE16(b, at, (ushort)(v >> 16)); BE16(b, at + 2, (ushort)v); }
        private static void BE64(byte[] b, long at, ulong v) { BE32(b, at, (uint)(v >> 32)); BE32(b, at + 4, (uint)v); }
        private static void LE16(byte[] b, long at, ushort v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); }
        private static void LE32(byte[] b, long at, uint v) { LE16(b, at, (ushort)v); LE16(b, at + 2, (ushort)(v >> 16)); }
        private static void LE64(byte[] b, long at, long v) { LE32(b, at, (uint)v); LE32(b, at + 4, (uint)(v >> 32)); }
    }
}
