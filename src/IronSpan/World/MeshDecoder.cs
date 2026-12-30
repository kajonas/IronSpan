using System;
using System.Collections.Generic;
using System.Linq;

namespace IronSpan.World
{
    /// <summary>Plain mesh data decoded from a game Mesh asset (Unity 2019.4 layout).</summary>
    internal sealed class MeshData
    {
        public string Name;
        public int VertexCount;
        public float[] Positions;   // xyz
        public float[] Normals;     // xyz or null
        public float[] Tangents;    // xyzw or null
        public float[] UV0;         // uv or null
        public List<int[]> SubMeshIndices = new List<int[]>(); // already offset by base vertex
    }

    internal static class MeshDecoder
    {
        private static TypeNode _meshTree, _texTree;
        public static TypeNode MeshTree => _meshTree ?? (_meshTree = TypeNode.Load("IronSpan.TypeTrees.Mesh.txt"));
        public static TypeNode TextureTree => _texTree ?? (_texTree = TypeNode.Load("IronSpan.TypeTrees.Texture2D.txt"));

        public const int ClassMesh = 43, ClassTexture2D = 28;

        public static MeshData Decode(AssetFile file, AssetFile.Obj obj)
        {
            var d = MeshTree.ReadObject(file.ReadBytes(obj), file.BigEndian);
            var md = new MeshData { Name = (string)d["m_Name"] };
            var vd = (Dictionary<string, object>)d["m_VertexData"];
            int vc = Convert.ToInt32(vd["m_VertexCount"]);
            md.VertexCount = vc;
            var data = (byte[])vd["m_DataSize"];
            var sd = (Dictionary<string, object>)d["m_StreamData"];
            long sdSize = Convert.ToInt64(sd["size"]);
            if ((data == null || data.Length == 0) && sdSize > 0)
                data = file.ReadStream((string)sd["path"], Convert.ToInt64(sd["offset"]), sdSize);
            if (Convert.ToInt32(d["m_MeshCompression"]) != 0) throw new NotSupportedException("compressed mesh");

            var channels = ((List<object>)vd["m_Channels"]).Cast<Dictionary<string, object>>()
                .Select(c => new { Stream = (byte)c["stream"], Offset = (byte)c["offset"], Format = (byte)c["format"], Dim = (byte)c["dimension"] & 0xF })
                .ToList();
            // Streams lie one after another, each 16-byte aligned; a stream's stride is the sum of its channels.
            int streamCount = channels.Where(c => c.Dim > 0).Select(c => (int)c.Stream).DefaultIfEmpty(0).Max() + 1;
            var stride = new int[streamCount];
            foreach (var c in channels) if (c.Dim > 0) stride[c.Stream] += FormatSize(c.Format) * c.Dim;
            var streamStart = new int[streamCount];
            int off = 0;
            for (int s = 0; s < streamCount; s++) { streamStart[s] = off; off += vc * stride[s]; off = (off + 15) & ~15; }

            float[] Channel(int index, int want)
            {
                if (index >= channels.Count) return null;
                var c = channels[index];
                if (c.Dim == 0) return null;
                int dim = Math.Min(c.Dim, want);
                var outp = new float[vc * want];
                int size = FormatSize(c.Format);
                for (int v = 0; v < vc; v++)
                {
                    int p = streamStart[c.Stream] + v * stride[c.Stream] + c.Offset;
                    for (int k = 0; k < dim; k++) outp[v * want + k] = ReadComponent(data, p + k * size, c.Format);
                }
                return outp;
            }

            md.Positions = Channel(0, 3) ?? throw new InvalidOperationException("mesh has no positions");
            md.Normals = Channel(1, 3);
            md.Tangents = Channel(2, 4);
            md.UV0 = Channel(4, 2);

            var ib = (byte[])d["m_IndexBuffer"];
            bool use32 = Convert.ToInt32(d["m_IndexFormat"]) == 1;
            foreach (Dictionary<string, object> sm in (List<object>)d["m_SubMeshes"])
            {
                int first = Convert.ToInt32(sm["firstByte"]), count = Convert.ToInt32(sm["indexCount"]);
                int topology = Convert.ToInt32(sm["topology"]), baseVertex = Convert.ToInt32(sm["baseVertex"]);
                var idx = new int[topology == 0 ? count : 0];
                if (topology == 0)
                    for (int i = 0; i < count; i++)
                        idx[i] = (use32 ? BitConverter.ToInt32(ib, first + i * 4) : BitConverter.ToUInt16(ib, first + i * 2)) + baseVertex;
                md.SubMeshIndices.Add(idx);
            }
            return md;
        }

        private static int FormatSize(int f)
        {
            switch (f)
            {
                case 0: return 4;          // float
                case 1: return 2;          // half
                case 2: case 3: return 1;  // unorm8 / snorm8
                case 4: case 5: return 2;  // unorm16 / snorm16
                case 6: case 7: return 1;  // uint8 / sint8
                case 8: case 9: return 2;  // uint16 / sint16
                case 10: case 11: return 4;// uint32 / sint32
                default: throw new NotSupportedException("vertex format " + f);
            }
        }

        private static float ReadComponent(byte[] b, int p, int f)
        {
            switch (f)
            {
                case 0: return BitConverter.ToSingle(b, p);
                case 1: return HalfToFloat(BitConverter.ToUInt16(b, p));
                case 2: return b[p] / 255f;
                case 3: return Math.Max((sbyte)b[p] / 127f, -1f);
                case 4: return BitConverter.ToUInt16(b, p) / 65535f;
                case 5: return Math.Max(BitConverter.ToInt16(b, p) / 32767f, -1f);
                case 6: return b[p];
                case 7: return (sbyte)b[p];
                case 8: return BitConverter.ToUInt16(b, p);
                case 9: return BitConverter.ToInt16(b, p);
                case 10: return BitConverter.ToUInt32(b, p);
                case 11: return BitConverter.ToInt32(b, p);
                default: return 0f;
            }
        }

        private static float HalfToFloat(ushort h)
        {
            int sign = (h >> 15) & 1, exp = (h >> 10) & 0x1F, mant = h & 0x3FF;
            float v;
            if (exp == 0) v = (float)(mant / 1024.0 * Math.Pow(2, -14));
            else if (exp == 31) v = mant == 0 ? float.PositiveInfinity : float.NaN;
            else v = (float)((1 + mant / 1024.0) * Math.Pow(2, exp - 15));
            return sign == 1 ? -v : v;
        }

        // ---------------- textures ----------------

        public sealed class TextureData
        {
            public string Name;
            public int Width, Height, Format, MipCount;
            public byte[] Data;
        }

        public static TextureData DecodeTexture(AssetFile file, AssetFile.Obj obj)
        {
            var d = TextureTree.ReadObject(file.ReadBytes(obj), file.BigEndian);
            var t = new TextureData
            {
                Name = (string)d["m_Name"],
                Width = Convert.ToInt32(d["m_Width"]),
                Height = Convert.ToInt32(d["m_Height"]),
                Format = Convert.ToInt32(d["m_TextureFormat"]),
                MipCount = Convert.ToInt32(d["m_MipCount"]),
                Data = (byte[])d["image data"],
            };
            var sd = (Dictionary<string, object>)d["m_StreamData"];
            long size = Convert.ToInt64(sd["size"]);
            if ((t.Data == null || t.Data.Length == 0) && size > 0)
                t.Data = file.ReadStream((string)sd["path"], Convert.ToInt64(sd["offset"]), size);
            return t;
        }
    }
}
