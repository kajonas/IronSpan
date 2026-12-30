using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IronSpan.World
{
    /// <summary>
    /// A minimal reader for the game's own Unity asset files (DerailValley_Data/sharedassetsN.assets and their .resS
    /// streams), so Iron Span can build copies of the game's building models at runtime without shipping any game
    /// content. Read-only; nothing is ever written to the game's files.
    /// </summary>
    internal sealed class AssetFile
    {
        public struct Obj { public long PathId; public long Start; public long Size; public int ClassId; }

        public readonly string Path;
        public readonly string Dir;
        public uint Version;
        public long DataOffset;
        public bool BigEndian;
        public string UnityVersion;
        public readonly List<Obj> Objects = new List<Obj>();
        private readonly List<int> _classIds = new List<int>();
        private Dictionary<string, Obj> _byName;   // first object of a class by name, built on demand per class
        private readonly Dictionary<int, Dictionary<string, Obj>> _names = new Dictionary<int, Dictionary<string, Obj>>();

        private AssetFile(string path) { Path = path; Dir = System.IO.Path.GetDirectoryName(path); }

        private static readonly Dictionary<string, AssetFile> Cache = new Dictionary<string, AssetFile>(StringComparer.OrdinalIgnoreCase);

        private static string _dataDir;
        public static string DataDir
        {
#if TEST_HARNESS
            get => _dataDir;
#else
            get => _dataDir ?? (_dataDir = UnityEngine.Application.dataPath);
#endif
            set => _dataDir = value;
        }

        /// <summary>Opens (and caches) one of the game's asset files by file name, e.g. "sharedassets406.assets".</summary>
        public static AssetFile Open(string fileName)
        {
            if (Cache.TryGetValue(fileName, out var f)) return f;
            var path = System.IO.Path.Combine(DataDir, fileName);
            if (!File.Exists(path)) throw new FileNotFoundException("game asset file not found", fileName);
            f = new AssetFile(path);
            f.ReadHeader();
            Cache[fileName] = f;
            return f;
        }

        public static void ClearCache() => Cache.Clear();

        private void ReadHeader()
        {
            using (var fs = File.OpenRead(Path))
            using (var r = new EndianReader(fs, bigEndian: true))
            {
                uint metadataSize = r.U32();
                long fileSize = r.U32();
                Version = r.U32();
                DataOffset = r.U32();
                if (Version < 9 || Version > 22) throw new NotSupportedException($"asset file version {Version}");
                BigEndian = r.U8() != 0;
                r.Skip(3);
                if (Version >= 22) { metadataSize = r.U32(); fileSize = r.I64(); DataOffset = r.I64(); r.I64(); }
                r.BigEndian = BigEndian;
                UnityVersion = r.CString();
                r.I32(); // target platform
                bool typeTree = Version >= 13 && r.U8() != 0;
                int typeCount = r.I32();
                for (int i = 0; i < typeCount; i++)
                {
                    int classId = r.I32();
                    if (Version >= 16) r.U8();          // stripped
                    if (Version >= 17) r.I16();         // script type index
                    if ((Version < 16 && classId < 0) || (Version >= 16 && classId == 114)) r.Skip(16);
                    r.Skip(16);                          // old type hash
                    if (typeTree) SkipTypeTree(r);
                    _classIds.Add(classId);
                }
                if (Version >= 7 && Version < 14) r.I32(); // big id enabled
                int objCount = r.I32();
                for (int i = 0; i < objCount; i++)
                {
                    if (Version >= 14) r.Align(4);
                    var o = new Obj { PathId = Version >= 14 ? r.I64() : r.I32() };
                    o.Start = Version >= 22 ? r.I64() : r.U32();
                    o.Size = r.U32();
                    int typeIndex = r.I32();
                    o.ClassId = Version >= 16 ? (typeIndex >= 0 && typeIndex < _classIds.Count ? _classIds[typeIndex] : -1) : typeIndex;
                    if (Version < 16) r.U16();
                    if (Version < 11) r.U16();
                    if (Version >= 15 && Version < 17) r.U8();
                    Objects.Add(o);
                }
            }
        }

        private void SkipTypeTree(EndianReader r)
        {
            int nodes = r.I32(), strings = r.I32();
            int nodeSize = Version >= 19 ? 32 : 24;
            r.Skip(nodes * nodeSize + strings);
            if (Version >= 21) { int deps = r.I32(); r.Skip(deps * 4); }
        }

        public byte[] ReadBytes(Obj o)
        {
            using (var fs = File.OpenRead(Path))
            {
                fs.Position = DataOffset + o.Start;
                var b = new byte[o.Size];
                int read = 0;
                while (read < b.Length) { int n = fs.Read(b, read, b.Length - read); if (n <= 0) break; read += n; }
                return b;
            }
        }

        /// <summary>Finds an object of a class by its m_Name (the first field of most asset classes).</summary>
        public Obj? FindByName(int classId, string name)
        {
            if (!_names.TryGetValue(classId, out var map))
            {
                map = new Dictionary<string, Obj>();
                using (var fs = File.OpenRead(Path))
                {
                    var buf = new byte[260];
                    foreach (var o in Objects)
                    {
                        if (o.ClassId != classId) continue;
                        fs.Position = DataOffset + o.Start;
                        int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, o.Size));
                        if (n < 4) continue;
                        int len = BigEndian ? (buf[0] << 24 | buf[1] << 16 | buf[2] << 8 | buf[3]) : BitConverter.ToInt32(buf, 0);
                        if (len <= 0 || len > n - 4) continue;
                        var s = Encoding.UTF8.GetString(buf, 4, len);
                        if (!map.ContainsKey(s)) map[s] = o;
                    }
                }
                _names[classId] = map;
            }
            return map.TryGetValue(name, out var found) ? found : (Obj?)null;
        }

        /// <summary>Reads a stream block from a .resS / .resource file next to this one.</summary>
        public byte[] ReadStream(string path, long offset, long size)
        {
            var file = System.IO.Path.Combine(Dir, System.IO.Path.GetFileName(path.Replace("archive:/", "")));
            using (var fs = File.OpenRead(file))
            {
                fs.Position = offset;
                var b = new byte[size];
                int read = 0;
                while (read < b.Length) { int n = fs.Read(b, read, b.Length - read); if (n <= 0) break; read += n; }
                return b;
            }
        }
    }

    /// <summary>Big/little endian binary reader with Unity's 4-byte alignment.</summary>
    internal sealed class EndianReader : IDisposable
    {
        private readonly Stream _s;
        private readonly byte[] _b = new byte[8];
        public bool BigEndian;
        public EndianReader(Stream s, bool bigEndian) { _s = s; BigEndian = bigEndian; }
        public long Position { get => _s.Position; set => _s.Position = value; }
        public void Dispose() { }

        private byte[] Fill(int n)
        {
            int read = 0;
            while (read < n) { int k = _s.Read(_b, read, n - read); if (k <= 0) throw new EndOfStreamException(); read += k; }
            if (BigEndian && n > 1) Array.Reverse(_b, 0, n);
            return _b;
        }

        public byte U8() { int v = _s.ReadByte(); if (v < 0) throw new EndOfStreamException(); return (byte)v; }
        public short I16() => BitConverter.ToInt16(Fill(2), 0);
        public ushort U16() => BitConverter.ToUInt16(Fill(2), 0);
        public int I32() => BitConverter.ToInt32(Fill(4), 0);
        public uint U32() => BitConverter.ToUInt32(Fill(4), 0);
        public long I64() => BitConverter.ToInt64(Fill(8), 0);
        public ulong U64() => BitConverter.ToUInt64(Fill(8), 0);
        public float F32() => BitConverter.ToSingle(Fill(4), 0);
        public double F64() => BitConverter.ToDouble(Fill(8), 0);
        public void Skip(long n) => _s.Position += n;
        public void Align(int a) { long p = _s.Position; long m = p % a; if (m != 0) _s.Position = p + (a - m); }
        public byte[] Bytes(int n)
        {
            var b = new byte[n];
            int read = 0;
            while (read < n) { int k = _s.Read(b, read, n - read); if (k <= 0) throw new EndOfStreamException(); read += k; }
            return b;
        }
        public string CString()
        {
            var sb = new List<byte>();
            int c;
            while ((c = _s.ReadByte()) > 0) sb.Add((byte)c);
            return Encoding.UTF8.GetString(sb.ToArray());
        }
    }

    /// <summary>
    /// A Unity type tree (field layout of one asset class), embedded as text (level, type, name, meta flags, size),
    /// used to read objects from asset files that were built without type trees.
    /// </summary>
    internal sealed class TypeNode
    {
        public string Type, Name;
        public int Meta, Size;
        public readonly List<TypeNode> Children = new List<TypeNode>();
        private bool AlignAfter => (Meta & 0x4000) != 0;

        public static TypeNode Load(string resourceName)
        {
            using (var s = typeof(TypeNode).Assembly.GetManifestResourceStream(resourceName))
            using (var sr = new StreamReader(s ?? throw new InvalidOperationException("missing " + resourceName)))
            {
                var stack = new List<TypeNode>();
                TypeNode root = null;
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    var p = line.Split('\t');
                    if (p.Length < 5) continue;
                    int level = int.Parse(p[0]);
                    var n = new TypeNode { Type = p[1], Name = p[2], Meta = int.Parse(p[3]), Size = int.Parse(p[4]) };
                    if (level == 0) root = n; else stack[level - 1].Children.Add(n);
                    if (stack.Count > level) stack[level] = n; else stack.Add(n);
                }
                return root;
            }
        }

        /// <summary>Reads one object: structs become dictionaries, arrays lists or typed arrays, primitives boxed values.</summary>
        public Dictionary<string, object> ReadObject(byte[] data, bool bigEndian)
        {
            using (var ms = new MemoryStream(data))
            {
                var r = new EndianReader(ms, bigEndian);
                var d = new Dictionary<string, object>();
                foreach (var c in Children) d[c.Name] = c.Read(r);
                return d;
            }
        }

        private object Read(EndianReader r)
        {
            object v;
            switch (Type)
            {
                case "bool": v = r.U8() != 0; break;
                case "SInt8": v = (sbyte)r.U8(); break;
                case "UInt8": case "char": v = r.U8(); break;
                case "SInt16": case "short": v = r.I16(); break;
                case "UInt16": case "unsigned short": v = r.U16(); break;
                case "int": case "SInt32": case "Type*": v = r.I32(); break;
                case "unsigned int": case "UInt32": v = r.U32(); break;
                case "SInt64": case "long long": v = r.I64(); break;
                case "UInt64": case "unsigned long long": case "FileSize": v = r.U64(); break;
                case "float": v = r.F32(); break;
                case "double": v = r.F64(); break;
                case "string":
                {
                    int len = r.I32();
                    v = Encoding.UTF8.GetString(r.Bytes(len));
                    if (Children.Count > 0 && (Children[0].Meta & 0x4000) != 0) r.Align(4);
                    break;
                }
                case "TypelessData":
                {
                    int len = r.I32();
                    v = r.Bytes(len);
                    break;
                }
                default:
                    if (Children.Count > 0 && Children[0].Type == "Array")
                    {
                        var arr = Children[0];
                        int count = r.I32();
                        var elem = arr.Children[1];
                        if (elem.Type == "UInt8" || elem.Type == "char") v = r.Bytes(count);
                        else
                        {
                            var list = new List<object>(count);
                            for (int i = 0; i < count; i++) list.Add(elem.Read(r));
                            v = list;
                        }
                        if ((arr.Meta & 0x4000) != 0) r.Align(4);
                    }
                    else if (Type == "pair")
                    {
                        v = new KeyValuePair<object, object>(Children[0].Read(r), Children[1].Read(r));
                    }
                    else
                    {
                        var d = new Dictionary<string, object>();
                        foreach (var c in Children) d[c.Name] = c.Read(r);
                        v = d;
                    }
                    break;
            }
            if (AlignAfter) r.Align(4);
            return v;
        }
    }
}
