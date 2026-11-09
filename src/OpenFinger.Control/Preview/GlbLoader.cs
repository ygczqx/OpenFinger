using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace OpenFinger.Control.Preview;

/// <summary>
/// 极简 glTF 2.0 (.glb) 读取器：只覆盖 SteamVR 手套模型用到的部分
/// （单 primitive、POSITION/NORMAL/TEXCOORD_0、蒙皮 JOINTS_0/WEIGHTS_0、内嵌贴图）。
/// </summary>
public static class GlbLoader
{
    public sealed class GlbModel
    {
        public string Name = string.Empty;
        public Point3DCollection Positions = new();
        public Vector3DCollection Normals = new();
        public PointCollection TextureCoordinates = new();
        public Int32Collection Indices = new();
        public ImageSource? BaseColorTexture;
        public System.Windows.Media.Color BaseColorFactor = System.Windows.Media.Colors.White;
        public double Metallic;
        public double Roughness;

        public List<string> JointNames = new();
        public double[][] InverseBindMatrices = Array.Empty<double[]>();
        /// <summary>模型自己的绑定姿态（每个关节的绑定世界矩阵），按 skin.joints 顺序。</summary>
        public double[][] BindJointWorld = Array.Empty<double[]>();
        /// <summary>每个关节的绑定局部矩阵（列主序）。</summary>
        public double[][] BindJointLocal = Array.Empty<double[]>();
        /// <summary>每个关节在 skin 顺序里的父关节下标，-1 表示根。</summary>
        public int[] JointParent = Array.Empty<int>();
        public ushort[] JointIndices = Array.Empty<ushort>();   // 每顶点 4 个
        public float[] JointWeights = Array.Empty<float>();     // 每顶点 4 个

        public Rect3D Bounds => ComputeBounds();

        private Rect3D ComputeBounds()
        {
            if (Positions.Count == 0)
            {
                return Rect3D.Empty;
            }

            var min = new Point3D(double.MaxValue, double.MaxValue, double.MaxValue);
            var max = new Point3D(double.MinValue, double.MinValue, double.MinValue);
            foreach (var p in Positions)
            {
                min = new Point3D(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                max = new Point3D(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
            }

            return new Rect3D(min, new Size3D(max.X - min.X, max.Y - min.Y, max.Z - min.Z));
        }
    }

    public static GlbModel Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length < 20 || BitConverter.ToUInt32(bytes, 0) != 0x46546C67)   // "glTF"
        {
            throw new InvalidDataException("不是有效的 GLB 文件");
        }

        var jsonLength = BitConverter.ToInt32(bytes, 12);
        var json = Encoding.UTF8.GetString(bytes, 20, jsonLength);
        var binOffset = 20 + jsonLength;
        var binLength = 0;
        if (binOffset + 8 <= bytes.Length)
        {
            binLength = BitConverter.ToInt32(bytes, binOffset);
            binOffset += 8;
        }

        var bin = new ArraySegment<byte>(bytes, binOffset, Math.Max(0, binLength));
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var model = new GlbModel { Name = Path.GetFileNameWithoutExtension(path) };

        var bufferViews = root.GetProperty("bufferViews").EnumerateArray().ToArray();
        var accessors = root.GetProperty("accessors").EnumerateArray().ToArray();
        var nodes = root.GetProperty("nodes").EnumerateArray().ToArray();

        var mesh = root.GetProperty("meshes")[0];
        var meshName = mesh.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? string.Empty : string.Empty;
        if (!string.IsNullOrEmpty(meshName))
        {
            model.Name = meshName;
        }

        var primitive = mesh.GetProperty("primitives")[0];
        var attributes = primitive.GetProperty("attributes");

        model.Positions = ReadVector3(accessors, bufferViews, bin, attributes.GetProperty("POSITION"));
        if (attributes.TryGetProperty("NORMAL", out var normalAccessor))
        {
            model.Normals = ReadVector3Collection(accessors, bufferViews, bin, normalAccessor);
        }

        if (attributes.TryGetProperty("TEXCOORD_0", out var uvAccessor))
        {
            model.TextureCoordinates = ReadVector2(accessors, bufferViews, bin, uvAccessor);
        }

        if (primitive.TryGetProperty("indices", out var indexAccessor))
        {
            model.Indices = ReadIndices(accessors, bufferViews, bin, indexAccessor);
        }

        if (attributes.TryGetProperty("JOINTS_0", out var jointsAccessor)
            && attributes.TryGetProperty("WEIGHTS_0", out var weightsAccessor))
        {
            model.JointIndices = ReadJoints(accessors, bufferViews, bin, jointsAccessor);
            model.JointWeights = ReadWeights(accessors, bufferViews, bin, weightsAccessor);
        }

        if (root.TryGetProperty("skins", out var skins) && skins.GetArrayLength() > 0)
        {
            var skin = skins[0];
            foreach (var jointIndex in skin.GetProperty("joints").EnumerateArray())
            {
                var node = nodes[jointIndex.GetInt32()];
                model.JointNames.Add(node.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty);
            }

            if (skin.TryGetProperty("inverseBindMatrices", out var ibmAccessor))
            {
                model.InverseBindMatrices = ReadMatrices(accessors, bufferViews, bin, ibmAccessor);
            }

            model.BindJointWorld = ComputeJointBindWorld(nodes, skin);
            PopulateJointHierarchy(nodes, skin, model);
        }

        ReadMaterial(root, accessors, bufferViews, bin, primitive, model);
        return model;
    }

    private static double[][] ComputeJointBindWorld(JsonElement[] nodes, JsonElement skin)
    {
        var parentOf = new Dictionary<int, int>();
        for (var i = 0; i < nodes.Length; i++)
        {
            if (!nodes[i].TryGetProperty("children", out var children))
            {
                continue;
            }

            foreach (var child in children.EnumerateArray())
            {
                parentOf[child.GetInt32()] = i;
            }
        }

        var worldCache = new Dictionary<int, Mat4>();
        Mat4 WorldOf(int nodeIndex)
        {
            if (worldCache.TryGetValue(nodeIndex, out var cached))
            {
                return cached;
            }

            var local = ReadNodeLocal(nodeIndex, nodes);
            var world = parentOf.TryGetValue(nodeIndex, out var parent)
                ? Mat4.Multiply(WorldOf(parent), local)
                : local;
            worldCache[nodeIndex] = world;
            return world;
        }

        var joints = skin.GetProperty("joints").EnumerateArray().ToArray();
        var result = new double[joints.Length][];
        for (var i = 0; i < joints.Length; i++)
        {
            result[i] = WorldOf(joints[i].GetInt32()).M;
        }

        return result;
    }

    private static void PopulateJointHierarchy(JsonElement[] nodes, JsonElement skin, GlbModel model)
    {
        var joints = skin.GetProperty("joints").EnumerateArray().Select(v => v.GetInt32()).ToArray();
        var slotOfNode = new Dictionary<int, int>();
        for (var i = 0; i < joints.Length; i++)
        {
            slotOfNode[joints[i]] = i;
        }

        var parentOfNode = new Dictionary<int, int>();
        for (var i = 0; i < nodes.Length; i++)
        {
            if (!nodes[i].TryGetProperty("children", out var children))
            {
                continue;
            }

            foreach (var child in children.EnumerateArray())
            {
                parentOfNode[child.GetInt32()] = i;
            }
        }

        model.BindJointLocal = new double[joints.Length][];
        model.JointParent = new int[joints.Length];
        for (var slot = 0; slot < joints.Length; slot++)
        {
            model.BindJointLocal[slot] = ReadNodeLocal(joints[slot], nodes).M;
            model.JointParent[slot] = parentOfNode.TryGetValue(joints[slot], out var parent)
                && slotOfNode.TryGetValue(parent, out var parentSlot)
                ? parentSlot
                : -1;
        }
    }

    private static Mat4 ReadNodeLocal(int nodeIndex, JsonElement[] nodes)
    {
        var node = nodes[nodeIndex];
        if (node.TryGetProperty("matrix", out var matrixElement))
        {
            var values = matrixElement.EnumerateArray().Select(v => v.GetDouble()).ToArray();
            return Mat4.FromArray(values);
        }

        var tx = 0.0; var ty = 0.0; var tz = 0.0;
        if (node.TryGetProperty("translation", out var translation) && translation.GetArrayLength() >= 3)
        {
            tx = translation[0].GetDouble();
            ty = translation[1].GetDouble();
            tz = translation[2].GetDouble();
        }

        var qx = 0.0; var qy = 0.0; var qz = 0.0; var qw = 1.0;
        if (node.TryGetProperty("rotation", out var rotation) && rotation.GetArrayLength() >= 4)
        {
            qx = rotation[0].GetDouble();
            qy = rotation[1].GetDouble();
            qz = rotation[2].GetDouble();
            qw = rotation[3].GetDouble();
        }

        var matrix = Mat4.FromQuaternionTranslation(qx, qy, qz, qw, tx, ty, tz);

        if (node.TryGetProperty("scale", out var scale) && scale.GetArrayLength() >= 3)
        {
            var sx = scale[0].GetDouble();
            var sy = scale[1].GetDouble();
            var sz = scale[2].GetDouble();
            for (var row = 0; row < 3; row++)
            {
                matrix[row, 0] *= sx;
                matrix[row, 1] *= sy;
                matrix[row, 2] *= sz;
            }
        }

        return matrix;
    }

    private static void ReadMaterial(
        JsonElement root,
        JsonElement[] accessors,
        JsonElement[] bufferViews,
        ArraySegment<byte> bin,
        JsonElement primitive,
        GlbModel model)
    {
        if (!primitive.TryGetProperty("material", out var materialIndex)
            || !root.TryGetProperty("materials", out var materials))
        {
            return;
        }

        var material = materials[materialIndex.GetInt32()];
        if (!material.TryGetProperty("pbrMetallicRoughness", out var pbr))
        {
            return;
        }

        if (pbr.TryGetProperty("baseColorFactor", out var factor) && factor.GetArrayLength() >= 3)
        {
            model.BaseColorFactor = System.Windows.Media.Color.FromRgb(
                ToByte(factor[0].GetDouble()),
                ToByte(factor[1].GetDouble()),
                ToByte(factor[2].GetDouble()));
        }

        if (pbr.TryGetProperty("metallicFactor", out var metallic))
        {
            model.Metallic = metallic.GetDouble();
        }

        if (pbr.TryGetProperty("roughnessFactor", out var roughness))
        {
            model.Roughness = roughness.GetDouble();
        }

        if (!pbr.TryGetProperty("baseColorTexture", out var baseColorTexture)
            || !root.TryGetProperty("textures", out var textures)
            || !root.TryGetProperty("images", out var images))
        {
            return;
        }

        var textureIndex = baseColorTexture.GetProperty("index").GetInt32();
        var texture = textures[textureIndex];
        if (!texture.TryGetProperty("source", out var source))
        {
            return;
        }

        var image = images[source.GetInt32()];
        byte[]? imageBytes = null;
        if (image.TryGetProperty("bufferView", out var imageView))
        {
            var view = bufferViews[imageView.GetInt32()];
            var offset = view.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
            var length = view.GetProperty("byteLength").GetInt32();
            imageBytes = bin.Slice(offset, length).ToArray();
        }
        else if (image.TryGetProperty("uri", out var uri))
        {
            var dataUri = uri.GetString();
            var comma = dataUri?.IndexOf(",", StringComparison.Ordinal) ?? -1;
            if (dataUri is not null && dataUri.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0)
            {
                imageBytes = Convert.FromBase64String(dataUri[(comma + 1)..]);
            }
        }

        if (imageBytes is null || imageBytes.Length == 0)
        {
            return;
        }

        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = new MemoryStream(imageBytes);
        bitmap.EndInit();
        bitmap.Freeze();

        // SteamVR 的 slim 模型里贴图是 1x1 透明占位图，贴上去会让整只手变黑，
        // 这种占位图直接忽略，改用 baseColorFactor。
        if (bitmap.PixelWidth > 2 && bitmap.PixelHeight > 2)
        {
            model.BaseColorTexture = bitmap;
        }
    }

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value * 255.0), 0, 255);

    private static Point3DCollection ReadVector3(JsonElement[] accessors, JsonElement[] views, ArraySegment<byte> bin, JsonElement accessorElement)
    {
        var accessor = accessors[accessorElement.GetInt32()];
        var (view, stride) = ResolveView(accessor, views);
        var count = accessor.GetProperty("count").GetInt32();
        var start = view.TryGetProperty("byteOffset", out var viewOffset) ? viewOffset.GetInt32() : 0;

        var result = new Point3DCollection(count);
        for (var i = 0; i < count; i++)
        {
            var offset = start + i * stride;
            var x = ReadSingle(bin, offset);
            var y = ReadSingle(bin, offset + 4);
            var z = ReadSingle(bin, offset + 8);
            result.Add(new Point3D(x, y, z));
        }

        return result;
    }

    private static Vector3DCollection ReadVector3Collection(JsonElement[] accessors, JsonElement[] views, ArraySegment<byte> bin, JsonElement accessorElement)
    {
        var accessor = accessors[accessorElement.GetInt32()];
        var (view, stride) = ResolveView(accessor, views);
        var count = accessor.GetProperty("count").GetInt32();
        var start = view.TryGetProperty("byteOffset", out var viewOffset) ? viewOffset.GetInt32() : 0;

        var result = new Vector3DCollection(count);
        for (var i = 0; i < count; i++)
        {
            var offset = start + i * stride;
            result.Add(new Vector3D(ReadSingle(bin, offset), ReadSingle(bin, offset + 4), ReadSingle(bin, offset + 8)));
        }

        return result;
    }

    private static PointCollection ReadVector2(JsonElement[] accessors, JsonElement[] views, ArraySegment<byte> bin, JsonElement accessorElement)
    {
        var accessor = accessors[accessorElement.GetInt32()];
        var (view, stride) = ResolveView(accessor, views);
        var count = accessor.GetProperty("count").GetInt32();
        var start = view.TryGetProperty("byteOffset", out var viewOffset) ? viewOffset.GetInt32() : 0;

        var result = new PointCollection(count);
        for (var i = 0; i < count; i++)
        {
            var offset = start + i * stride;
            result.Add(new Point(ReadSingle(bin, offset), ReadSingle(bin, offset + 4)));
        }

        return result;
    }

    private static Int32Collection ReadIndices(JsonElement[] accessors, JsonElement[] views, ArraySegment<byte> bin, JsonElement accessorElement)
    {
        var accessor = accessors[accessorElement.GetInt32()];
        var (view, stride) = ResolveView(accessor, views);
        var count = accessor.GetProperty("count").GetInt32();
        var start = view.TryGetProperty("byteOffset", out var viewOffset) ? viewOffset.GetInt32() : 0;
        var componentType = accessor.GetProperty("componentType").GetInt32();

        var result = new Int32Collection(count);
        for (var i = 0; i < count; i++)
        {
            var offset = start + i * stride;
            result.Add(componentType switch
            {
                5121 => bin[offset],
                5123 => BitConverter.ToUInt16(bin.AsSpan(offset, 2)),
                5125 => (int)BitConverter.ToUInt32(bin.AsSpan(offset, 4)),
                _ => throw new InvalidDataException($"不支持的索引类型 {componentType}")
            });
        }

        return result;
    }

    private static ushort[] ReadJoints(JsonElement[] accessors, JsonElement[] views, ArraySegment<byte> bin, JsonElement accessorElement)
    {
        var accessor = accessors[accessorElement.GetInt32()];
        var (view, stride) = ResolveView(accessor, views);
        var count = accessor.GetProperty("count").GetInt32();
        var start = view.TryGetProperty("byteOffset", out var viewOffset) ? viewOffset.GetInt32() : 0;

        var result = new ushort[count * 4];
        for (var i = 0; i < count; i++)
        {
            var offset = start + i * stride;
            for (var c = 0; c < 4; c++)
            {
                result[(i * 4) + c] = BitConverter.ToUInt16(bin.AsSpan(offset + (c * 2), 2));
            }
        }

        return result;
    }

    private static float[] ReadWeights(JsonElement[] accessors, JsonElement[] views, ArraySegment<byte> bin, JsonElement accessorElement)
    {
        var accessor = accessors[accessorElement.GetInt32()];
        var (view, stride) = ResolveView(accessor, views);
        var count = accessor.GetProperty("count").GetInt32();
        var start = view.TryGetProperty("byteOffset", out var viewOffset) ? viewOffset.GetInt32() : 0;

        var result = new float[count * 4];
        for (var i = 0; i < count; i++)
        {
            var offset = start + i * stride;
            for (var c = 0; c < 4; c++)
            {
                result[(i * 4) + c] = ReadSingle(bin, offset + (c * 4));
            }
        }

        return result;
    }

    private static double[][] ReadMatrices(JsonElement[] accessors, JsonElement[] views, ArraySegment<byte> bin, JsonElement accessorElement)
    {
        var accessor = accessors[accessorElement.GetInt32()];
        var (view, stride) = ResolveView(accessor, views);
        var count = accessor.GetProperty("count").GetInt32();
        var start = view.TryGetProperty("byteOffset", out var viewOffset) ? viewOffset.GetInt32() : 0;

        var result = new double[count][];
        for (var i = 0; i < count; i++)
        {
            var offset = start + i * stride;
            var values = new double[16];
            for (var c = 0; c < 16; c++)
            {
                values[c] = ReadSingle(bin, offset + (c * 4));
            }

            // 保持 glTF 的列主序原样，后续统一用 Mat4 运算
            result[i] = values;
        }

        return result;
    }

    private static (JsonElement View, int Stride) ResolveView(JsonElement accessor, JsonElement[] views)
    {
        var view = views[accessor.GetProperty("bufferView").GetInt32()];
        var stride = view.TryGetProperty("byteStride", out var s) ? s.GetInt32() : 0;
        if (stride <= 0)
        {
            var type = accessor.GetProperty("type").GetString();
            var components = type switch
            {
                "SCALAR" => 1,
                "VEC2" => 2,
                "VEC3" => 3,
                "VEC4" => 4,
                "MAT4" => 16,
                _ => 1
            };
            // 元素大小由 componentType 决定（ushort 索引是 2 字节，不是 4 字节）
            var componentSize = accessor.GetProperty("componentType").GetInt32() switch
            {
                5120 or 5121 => 1,
                5122 or 5123 => 2,
                _ => 4
            };
            stride = components * componentSize;
        }

        return (view, stride);
    }

    private static float ReadSingle(ArraySegment<byte> bin, int offset)
        => BitConverter.ToSingle(bin.AsSpan(offset, 4));
}
