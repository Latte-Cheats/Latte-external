using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace Latte;

/// <summary>
/// Loads the R6 avatar (.glb) into WPF 3D and plays its baked node animations.
/// Supports exactly what the file uses: rigid node hierarchy, PBR base colour / texture, linear TRS keyframes.
/// </summary>
public sealed class R6Avatar
{
    private sealed class Node
    {
        public string? Name;
        public Vector3D T, BaseT;
        public Quaternion R = Quaternion.Identity, BaseR = Quaternion.Identity;
        public Vector3D S = new(1, 1, 1);
        public int[] Children = [];
        public int Mesh = -1;
        public Matrix3D World = Matrix3D.Identity;
    }

    private sealed record Channel(int Node, bool IsRotation, float[] Times, float[] Values);
    private sealed record Clip(double Duration, Channel[] Channels);

    public sealed class Part
    {
        public required int Node;
        public required GeometryModel3D Model;
        public required Material Material;
        public required Rect3D Bounds;          // mesh-local bounds
        public readonly MatrixTransform3D Transform = new();
    }

    private readonly List<Node> _nodes = [];
    private readonly int[] _roots;
    private readonly List<Clip> _clips = [];
    private readonly Dictionary<string, int> _byName = new();

    public Model3DGroup Model { get; } = new();
    public List<Part> Parts { get; } = [];
    public int ClipCount => _clips.Count;

    public static R6Avatar Load(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return new R6Avatar(ms.ToArray());
    }

    private R6Avatar(byte[] glb)
    {
        // --- GLB container: header, JSON chunk, BIN chunk
        if (Encoding.ASCII.GetString(glb, 0, 4) != "glTF") throw new InvalidDataException("Not a GLB file");
        int off = 12;
        ReadOnlyMemory<byte> json = default, bin = default;
        while (off + 8 <= glb.Length)
        {
            int len = BitConverter.ToInt32(glb, off);
            string type = Encoding.ASCII.GetString(glb, off + 4, 4);
            var data = new ReadOnlyMemory<byte>(glb, off + 8, len);
            if (type == "JSON") json = data; else if (type.StartsWith("BIN")) bin = data;
            off += 8 + len;
        }

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var views = root.GetProperty("bufferViews");
        var accessors = root.GetProperty("accessors");

        float[] ReadFloats(int accessor)
        {
            var a = accessors[accessor];
            var v = views[a.GetProperty("bufferView").GetInt32()];
            int comps = a.GetProperty("type").GetString() switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, var t => throw new InvalidDataException(t) };
            int count = a.GetProperty("count").GetInt32() * comps;
            int start = (v.TryGetProperty("byteOffset", out var bo) ? bo.GetInt32() : 0)
                      + (a.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
            var result = new float[count];
            var span = bin.Span;
            for (int i = 0; i < count; i++) result[i] = BitConverter.ToSingle(span.Slice(start + i * 4, 4));
            return result;
        }

        int[] ReadIndices(int accessor)
        {
            var a = accessors[accessor];
            var v = views[a.GetProperty("bufferView").GetInt32()];
            int count = a.GetProperty("count").GetInt32();
            int ct = a.GetProperty("componentType").GetInt32();
            int start = (v.TryGetProperty("byteOffset", out var bo) ? bo.GetInt32() : 0)
                      + (a.TryGetProperty("byteOffset", out var ao) ? ao.GetInt32() : 0);
            var span = bin.Span;
            var result = new int[count];
            for (int i = 0; i < count; i++)
                result[i] = ct switch
                {
                    5125 => (int)BitConverter.ToUInt32(span.Slice(start + i * 4, 4)),
                    5123 => BitConverter.ToUInt16(span.Slice(start + i * 2, 2)),
                    5121 => span[start + i],
                    _ => throw new InvalidDataException($"index type {ct}"),
                };
            return result;
        }

        // --- texture (the face decal)
        var textures = new List<ImageSource>();
        if (root.TryGetProperty("images", out var images))
        {
            foreach (var img in images.EnumerateArray())
            {
                var v = views[img.GetProperty("bufferView").GetInt32()];
                int start = v.TryGetProperty("byteOffset", out var bo) ? bo.GetInt32() : 0;
                var bytes = bin.Slice(start, v.GetProperty("byteLength").GetInt32()).ToArray();
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.EndInit();
                bmp.Freeze();
                textures.Add(bmp);
            }
        }

        // --- materials: glTF colours are linear, WPF wants sRGB
        static byte ToSrgb(double c) => (byte)Math.Round(255 * Math.Clamp(c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055, 0, 1));
        var materials = new List<Material>();
        foreach (var m in root.GetProperty("materials").EnumerateArray())
        {
            var pbr = m.GetProperty("pbrMetallicRoughness");
            Brush brush;
            if (pbr.TryGetProperty("baseColorTexture", out var tex))
            {
                int src = root.GetProperty("textures")[tex.GetProperty("index").GetInt32()].GetProperty("source").GetInt32();
                // Absolute viewport so UVs map 1:1 onto the image instead of onto the UVs' bounding box
                brush = new ImageBrush(textures[src])
                {
                    ViewportUnits = BrushMappingMode.Absolute,
                    Viewport = new Rect(0, 0, 1, 1),
                    Stretch = Stretch.Fill,
                };
            }
            else
            {
                var f = pbr.TryGetProperty("baseColorFactor", out var bc) ? bc.EnumerateArray().Select(e => e.GetDouble()).ToArray() : [1, 1, 1, 1];
                brush = new SolidColorBrush(Color.FromRgb(ToSrgb(f[0]), ToSrgb(f[1]), ToSrgb(f[2])));
            }
            brush.Freeze();
            var group = new MaterialGroup();
            group.Children.Add(new DiffuseMaterial(brush));
            // a little plastic sheen, like Roblox parts
            var sheen = new SolidColorBrush(Color.FromArgb(46, 255, 246, 232)); sheen.Freeze();
            group.Children.Add(new SpecularMaterial(sheen, 28));
            group.Freeze();
            materials.Add(group);
        }

        // --- meshes
        var meshes = new List<(MeshGeometry3D Geo, int Material, Rect3D Bounds)>();
        foreach (var mesh in root.GetProperty("meshes").EnumerateArray())
        {
            var prim = mesh.GetProperty("primitives")[0];
            var attr = prim.GetProperty("attributes");
            var pos = ReadFloats(attr.GetProperty("POSITION").GetInt32());
            var nrm = ReadFloats(attr.GetProperty("NORMAL").GetInt32());
            var uv = attr.TryGetProperty("TEXCOORD_0", out var uvA) ? ReadFloats(uvA.GetInt32()) : null;
            var idx = ReadIndices(prim.GetProperty("indices").GetInt32());

            var geo = new MeshGeometry3D();
            var p = new Point3DCollection(pos.Length / 3);
            var n = new Vector3DCollection(pos.Length / 3);
            for (int i = 0; i < pos.Length; i += 3)
            {
                p.Add(new Point3D(pos[i], pos[i + 1], pos[i + 2]));
                n.Add(new Vector3D(nrm[i], nrm[i + 1], nrm[i + 2]));
            }
            geo.Positions = p;
            geo.Normals = n;
            if (uv != null)
            {
                var t = new PointCollection(uv.Length / 2);
                for (int i = 0; i < uv.Length; i += 2) t.Add(new Point(uv[i], uv[i + 1]));
                geo.TextureCoordinates = t;
            }
            geo.TriangleIndices = new Int32Collection(idx);
            geo.Freeze();
            meshes.Add((geo, prim.TryGetProperty("material", out var mi) ? mi.GetInt32() : 0, geo.Bounds));
        }

        // --- nodes
        foreach (var n in root.GetProperty("nodes").EnumerateArray())
        {
            var node = new Node();
            if (n.TryGetProperty("name", out var name)) node.Name = name.GetString();
            if (n.TryGetProperty("translation", out var t)) node.T = new Vector3D(t[0].GetDouble(), t[1].GetDouble(), t[2].GetDouble());
            if (n.TryGetProperty("rotation", out var r)) node.R = new Quaternion(r[0].GetDouble(), r[1].GetDouble(), r[2].GetDouble(), r[3].GetDouble());
            if (n.TryGetProperty("scale", out var s)) node.S = new Vector3D(s[0].GetDouble(), s[1].GetDouble(), s[2].GetDouble());
            if (n.TryGetProperty("children", out var c)) node.Children = c.EnumerateArray().Select(e => e.GetInt32()).ToArray();
            if (n.TryGetProperty("mesh", out var m)) node.Mesh = m.GetInt32();
            node.BaseT = node.T;
            node.BaseR = node.R;
            if (node.Name != null) _byName[node.Name] = _nodes.Count;
            _nodes.Add(node);
        }
        int scene = root.TryGetProperty("scene", out var sc) ? sc.GetInt32() : 0;
        _roots = root.GetProperty("scenes")[scene].GetProperty("nodes").EnumerateArray().Select(e => e.GetInt32()).ToArray();

        for (int i = 0; i < _nodes.Count; i++)
        {
            if (_nodes[i].Mesh < 0) continue;
            var (geo, mat, bounds) = meshes[_nodes[i].Mesh];
            var part = new Part
            {
                Node = i,
                Material = materials[mat],
                Model = new GeometryModel3D(geo, materials[mat]),
                Bounds = bounds,
            };
            part.Model.Transform = part.Transform;
            Parts.Add(part);
            Model.Children.Add(part.Model);
        }

        // --- animations (all LINEAR translation / rotation channels)
        if (root.TryGetProperty("animations", out var anims))
        {
            foreach (var anim in anims.EnumerateArray())
            {
                var samplers = anim.GetProperty("samplers");
                var channels = new List<Channel>();
                double duration = 0;
                foreach (var ch in anim.GetProperty("channels").EnumerateArray())
                {
                    var target = ch.GetProperty("target");
                    var path = target.GetProperty("path").GetString();
                    if (path is not ("translation" or "rotation")) continue;
                    var smp = samplers[ch.GetProperty("sampler").GetInt32()];
                    var times = ReadFloats(smp.GetProperty("input").GetInt32());
                    var values = ReadFloats(smp.GetProperty("output").GetInt32());
                    duration = Math.Max(duration, times[^1]);
                    channels.Add(new Channel(target.GetProperty("node").GetInt32(), path == "rotation", times, values));
                }
                _clips.Add(new Clip(duration, channels.ToArray()));
            }
        }

        Pose(-1, 0);
    }

    /// <summary>Samples clip <paramref name="clip"/> at <paramref name="time"/> seconds (looping). -1 = bind pose.</summary>
    public void Pose(int clip, double time) => PoseBlend(clip, time, clip, time, 0, new Vector3D());

    /// <summary>
    /// Mixes two clips: <paramref name="weight"/> 0 = all of A, 1 = all of B. <paramref name="lift"/> moves the whole
    /// figure (used for the jump's hop, since the clips have no root motion).
    /// </summary>
    public void PoseBlend(int clipA, double timeA, int clipB, double timeB, double weight, Vector3D lift)
    {
        Sample(clipA, timeA);
        if (weight > 0.0005 && (clipB != clipA || timeB != timeA))
        {
            var t = new Vector3D[_nodes.Count];
            var r = new Quaternion[_nodes.Count];
            for (int i = 0; i < _nodes.Count; i++) { t[i] = _nodes[i].T; r[i] = _nodes[i].R; }
            Sample(clipB, timeB);
            double w = Math.Clamp(weight, 0, 1);
            for (int i = 0; i < _nodes.Count; i++)
            {
                var n = _nodes[i];
                n.T = t[i] + (n.T - t[i]) * w;
                n.R = Quaternion.Slerp(r[i], n.R, w);
            }
        }
        var root = Matrix3D.Identity;
        root.Translate(lift);
        foreach (var rt in _roots) UpdateWorld(rt, root);
    }

    private void Sample(int clip, double time)
    {
        foreach (var n in _nodes) { n.T = n.BaseT; n.R = n.BaseR; }

        if (clip >= 0 && clip < _clips.Count)
        {
            var c = _clips[clip];
            double t = c.Duration > 0 ? time % c.Duration : 0;
            foreach (var ch in c.Channels)
            {
                int k = 0;
                while (k < ch.Times.Length - 2 && t > ch.Times[k + 1]) k++;
                double t0 = ch.Times[k], t1 = ch.Times[Math.Min(k + 1, ch.Times.Length - 1)];
                double f = t1 > t0 ? Math.Clamp((t - t0) / (t1 - t0), 0, 1) : 0;
                int k1 = Math.Min(k + 1, ch.Times.Length - 1);
                var node = _nodes[ch.Node];
                if (ch.IsRotation)
                {
                    var a = new Quaternion(ch.Values[k * 4], ch.Values[k * 4 + 1], ch.Values[k * 4 + 2], ch.Values[k * 4 + 3]);
                    var b = new Quaternion(ch.Values[k1 * 4], ch.Values[k1 * 4 + 1], ch.Values[k1 * 4 + 2], ch.Values[k1 * 4 + 3]);
                    node.R = Quaternion.Slerp(a, b, f);
                }
                else
                {
                    var a = new Vector3D(ch.Values[k * 3], ch.Values[k * 3 + 1], ch.Values[k * 3 + 2]);
                    var b = new Vector3D(ch.Values[k1 * 3], ch.Values[k1 * 3 + 1], ch.Values[k1 * 3 + 2]);
                    node.T = a + (b - a) * f;
                }
            }
        }
    }

    private void UpdateWorld(int index, Matrix3D parent)
    {
        var n = _nodes[index];
        var m = Matrix3D.Identity;
        m.Scale(n.S);
        if (!n.R.IsIdentity) m.Rotate(n.R);
        m.Translate(n.T);
        n.World = m * parent;
        foreach (var c in n.Children) UpdateWorld(c, n.World);
    }

    /// <summary>Applies the current pose, followed by <paramref name="view"/>, to every part.</summary>
    public void Apply(Matrix3D view)
    {
        foreach (var p in Parts) p.Transform.Matrix = _nodes[p.Node].World * view;
    }

    /// <summary>World-space matrix of a part's mesh (pose only, no view).</summary>
    public Matrix3D PartWorld(Part p) => _nodes[p.Node].World;

    /// <summary>A point given in a named node's local space, in world space (pose only).</summary>
    public Point3D PointOn(string nodeName, Point3D local) =>
        _byName.TryGetValue(nodeName, out var i) ? _nodes[i].World.Transform(local) : local;

    /// <summary>Axis-aligned bounds of the posed avatar in world space.</summary>
    public Rect3D WorldBounds()
    {
        var r = Rect3D.Empty;
        foreach (var p in Parts)
            foreach (var c in Corners(p.Bounds))
                r.Union(_nodes[p.Node].World.Transform(c));
        return r;
    }

    public static IEnumerable<Point3D> Corners(Rect3D b)
    {
        for (int i = 0; i < 8; i++)
            yield return new Point3D(
                (i & 1) == 0 ? b.X : b.X + b.SizeX,
                (i & 2) == 0 ? b.Y : b.Y + b.SizeY,
                (i & 4) == 0 ? b.Z : b.Z + b.SizeZ);
    }
}
