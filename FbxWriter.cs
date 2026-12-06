using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

using static CK3Browser.UiText;

namespace CK3Browser {
    /// <summary>Writes an FBX 7.4 binary scene with external PNG textures.</summary>
    internal sealed class FbxWriter {
        readonly FbxNode objects = new FbxNode("Objects");
        readonly FbxNode connections = new FbxNode("Connections");
        readonly TextureOutput files;
        readonly Dictionary<string, long> clips = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, long[]> rigs = new Dictionary<string, long[]>();
        long nextId = 1000;

        public FbxWriter(TextureOutput files) { this.files = files; }
        long Object(string type, string name, string subtype, string nameClass = null) {
            long id = ++nextId;
            objects.Add(type, id, name + "\0\u0001" + (nameClass ?? type), subtype);
            return id;
        }
        FbxNode Last { get { return objects.Children.Last(); } }
        void Connect(long source, long target, string property = null) {
            if (property == null) connections.Add("C", "OO", source, target);
            else connections.Add("C", "OP", source, target, property);
        }
        static void Number(FbxNode props, string key, double value) { props.Add("P", key, "double", "Number", "", value); }
        static void Integer(FbxNode props, string key, int value) { props.Add("P", key, "int", "Integer", "", value); }
        static void Vector(FbxNode props, string key, string type, double x, double y, double z) {
            props.Add("P", key, type, "", "A", x, y, z);
        }
        static double[] AsDoubles(float[] values) { return Array.ConvertAll(values, value => (double)value); }
        static FbxNode Layer(FbxNode mesh, string type, int index, int version, string name, string mapping, string reference) {
            var layer = mesh.Add(type, index);
            layer.Add("Version", version); layer.Add("Name", name);
            layer.Add("MappingInformationType", mapping);
            layer.Add("ReferenceInformationType", reference);
            return layer;
        }
        static void LayerRef(FbxNode layer, string type, int index) {
            var element = layer.Add("LayerElement");
            element.Add("Type", type); element.Add("TypedIndex", index);
        }

        void Geometry(ModelPart part) {
            string name = part.Name + "_" + part.Slot;
            long model = Object("Model", name, "Mesh");
            Last.Add("Version", 232);
            Last.Add("Shading", true);
            Last.Add("Culling", "CullingOff");
            Connect(model, 0);

            long geometry = Object("Geometry", name, "Mesh");
            var mesh = Last;
            mesh.Add("GeometryVersion", 124);
            mesh.Add("Vertices", AsDoubles(part.Positions));
            var polygons = (int[])part.Triangles.Clone();
            for (int i = 2; i < polygons.Length; i += 3) polygons[i] = ~polygons[i];
            mesh.Add("PolygonVertexIndex", polygons);

            if (part.Normals != null) {
                var n = Layer(mesh, "LayerElementNormal", 0, 101, "", "ByVertice", "Direct");
                n.Add("Normals", AsDoubles(part.Normals));
            }
            for (int i = 0; i < part.UV.Length; i++) {
                if (part.UV[i] == null) continue;
                var values = AsDoubles(part.UV[i]);
                for (int v = 1; v < values.Length; v += 2) values[v] = 1.0 - values[v];
                var uv = Layer(mesh, "LayerElementUV", i, 101, "UV" + i, "ByPolygonVertex", "IndexToDirect");
                uv.Add("UV", values);
                uv.Add("UVIndex", part.Triangles);
            }
            Layer(mesh, "LayerElementMaterial", 0, 101, "", "AllSame", "IndexToDirect").Add("Materials", new[] {0});
            int layers = Math.Max(1, Array.FindLastIndex(part.UV, values => values != null) + 1);
            for (int i = 0; i < layers; i++) {
                var layer = mesh.Add("Layer", i);
                layer.Add("Version", 100);
                if (i == 0) {
                    LayerRef(layer, "LayerElementMaterial", 0);
                    if (part.Normals != null) LayerRef(layer, "LayerElementNormal", 0);
                }
                if (part.UV[i] != null) LayerRef(layer, "LayerElementUV", i);
            }
            Connect(geometry, model);
            Material(part, model);
            Skin(part, model, geometry);
        }

        void Material(ModelPart part, long model) {
            var info = part.Material;
            long material = Object("Material", info.Shader, "");
            Last.Add("Version", 102);
            Last.Add("ShadingModel", "phong");
            Last.Add("MultiLayer", 0);
            var props = Last.Add("Properties70");
            props.Add("P", "DiffuseColor", "Color", "", "A", 1d, 1d, 1d);
            Number(props, "DiffuseFactor", 1);
            Number(props, "Opacity", 1);
            Connect(material, model);
            if (part.UV[0] == null) return;
            string color = files.Save(info.Diffuse, info.Alpha ? "original" : "opaque");
            Texture(material, "DiffuseColor", color);
            if (info.Alpha) Texture(material, "TransparencyFactor", color);
            Texture(material, "NormalMap", files.Save(info.Normal, "normal"));
            files.Save(info.Properties, "original");
        }
        void Texture(long material, string property, string path) {
            if (path == null) return;
            string relative = path.Replace('/', '\\');
            string name = Path.GetFileNameWithoutExtension(relative);
            long clip;
            if (!clips.TryGetValue(relative, out clip)) {
                clip = Object("Video", name, "Clip");
                Last.Add("Type", "Clip");
                Last.Add("Filename", relative);
                Last.Add("RelativeFilename", relative);
                clips.Add(relative, clip);
            }
            long texture = Object("Texture", name, "");
            var data = Last;
            data.Add("Type", "TextureVideoClip");
            data.Add("Version", 202);
            data.Add("TextureName", name + "\0\u0001Texture");
            data.Add("Media", name + "\0\u0001Video");
            data.Add("FileName", relative);
            data.Add("RelativeFilename", relative);
            data.Add("Properties70").Add("P", "UVSet", "KString", "", "", "UV0");
            Connect(clip, texture);
            Connect(texture, material, property);
        }

        long[] Rig(SkinData skin) {
            long[] ids;
            if (rigs.TryGetValue(skin.Key, out ids)) return ids;
            long armature = Object("Model", "Armature", "Null");
            Last.Add("Version", 232);
            Connect(armature, 0);
            ids = new long[skin.Names.Length];
            for (int i = 0; i < ids.Length; i++) {
                string name = skin.Names[i];
                long attribute = Object("NodeAttribute", name, "LimbNode");
                Last.Add("TypeFlags", "Skeleton");
                ids[i] = Object("Model", name, "LimbNode");
                Last.Add("Version", 232);
                var props = Last.Add("Properties70");
                Matrix4x4 local = skin.Local(i);
                if (!Matrix4x4.Decompose(local, out var scale, out var quaternion, out var translation))
                    throw new InvalidDataException("Invalid bind transform for " + name);
                var rotation = Matrix4x4.CreateFromQuaternion(quaternion);
                double y = Math.Asin(Math.Max(-1d, Math.Min(1d, -rotation.M13)));
                bool gimbal = Math.Abs(rotation.M13) > 0.999999;
                double x = gimbal ? Math.Atan2(-rotation.M32, rotation.M22) : Math.Atan2(rotation.M23, rotation.M33);
                double z = gimbal ? 0 : Math.Atan2(rotation.M12, rotation.M11);
                const double Degrees = 180.0 / Math.PI;
                Vector(props, "Lcl Translation", "Lcl Translation", translation.X, translation.Y, translation.Z);
                Vector(props, "Lcl Rotation", "Lcl Rotation", x * Degrees, y * Degrees, z * Degrees);
                Vector(props, "Lcl Scaling", "Lcl Scaling", scale.X, scale.Y, scale.Z);
                Connect(attribute, ids[i]);
            }
            for (int i = 0; i < ids.Length; i++) Connect(ids[i], skin.Parents[i] < 0 ? armature : ids[skin.Parents[i]]);
            rigs.Add(skin.Key, ids);
            return ids;
        }
        void Skin(ModelPart part, long model, long geometry) {
            var skin = SkinData.Read(part);
            if (skin == null) {
                if (part.Weights != null) files.Warnings.Add(part.Name + T(": некорректные данные скелета FBX.", ": Invalid skeleton data for FBX."));
                return;
            }
            var bones = Rig(skin);
            long deformer = Object("Deformer", part.Name, "Skin");
            Last.Add("Version", 101);
            Last.Add("Link_DeformAcuracy", 50d);
            Connect(deformer, geometry);

            var indexes = bones.Select(_ => new List<int>()).ToArray();
            var weights = bones.Select(_ => new List<double>()).ToArray();
            for (int i = 0; i < skin.Weights.Length; i++) if (skin.Weights[i] > 0) {
                indexes[skin.Joints[i]].Add(i / 4);
                weights[skin.Joints[i]].Add(skin.Weights[i]);
            }
            Object("Pose", part.Name, "BindPose");
            var pose = Last;
            pose.Add("Type", "BindPose"); pose.Add("Version", 100);
            pose.Add("NbPoseNodes", bones.Length + 1);
            PoseNode(pose, model, Matrix4x4.Identity);
            for (int i = 0; i < bones.Length; i++) {
                long cluster = Object("Deformer", skin.Names[i], "Cluster", "SubDeformer");
                Last.Add("Version", 100);
                Last.Add("UserData", "", "");
                Last.Add("Indexes", indexes[i].ToArray());
                Last.Add("Weights", weights[i].ToArray());
                Last.Add("Transform", AsDoubles(SkinData.Flatten(skin.Inverse[i])));
                Last.Add("TransformLink", AsDoubles(SkinData.Flatten(skin.Bind[i])));
                Connect(cluster, deformer);
                Connect(bones[i], cluster);
                PoseNode(pose, bones[i], skin.Bind[i]);
            }
        }
        static void PoseNode(FbxNode pose, long id, Matrix4x4 matrix) {
            var item = pose.Add("PoseNode");
            item.Add("Node", id);
            item.Add("Matrix", AsDoubles(SkinData.Flatten(matrix)));
        }

        public void Save(List<ModelPart> parts, string path) {
            foreach (var part in parts) Geometry(part);
            var header = new FbxNode("FBXHeaderExtension");
            header.Add("FBXHeaderVersion", 1003);
            header.Add("FBXVersion", 7400);
            header.Add("Creator", "CK3MB");
            var settings = new FbxNode("GlobalSettings");
            settings.Add("Version", 1000);
            var axes = settings.Add("Properties70");
            Integer(axes, "UpAxis", 1); Integer(axes, "UpAxisSign", 1);
            Integer(axes, "FrontAxis", 2); Integer(axes, "FrontAxisSign", 1);
            Integer(axes, "CoordAxis", 0); Integer(axes, "CoordAxisSign", 1);
            Number(axes, "UnitScaleFactor", 100); Number(axes, "OriginalUnitScaleFactor", 100);

            var definitions = new FbxNode("Definitions");
            definitions.Add("Version", 100);
            definitions.Add("Count", objects.Children.Count);
            foreach (var group in objects.Children.GroupBy(node => node.Name))
                definitions.Add("ObjectType", group.Key).Add("Count", group.Count());

            var documents = new FbxNode("Documents");
            documents.Add("Count", 1);
            documents.Add("Document", 1L, "", "Scene").Add("RootNode", 0L);

            using (var writer = new BinaryWriter(File.Create(path))) {
                writer.Write(Encoding.ASCII.GetBytes("Kaydara FBX Binary  \0\u001a\0"));
                writer.Write(7400);
                foreach (var node in new[] {header, settings, documents, new FbxNode("References"), definitions, objects, connections})
                    node.Write(writer);
                writer.Write(new byte[13]);
                writer.Write(new byte[] {0xfa,0xbc,0xab,0x09,0xd0,0xc8,0xd4,0x66,0xb1,0x76,0xfb,0x83,0x1c,0xf7,0x26,0x7e});
                writer.Write(0);
                writer.Write(new byte[16 - (int)(writer.BaseStream.Position % 16)]);
                writer.Write(7400);
                writer.Write(new byte[120]);
                writer.Write(new byte[] {0xf8,0x5a,0x8c,0x6a,0xde,0xf5,0xd9,0x7e,0xec,0xe9,0x0c,0xe3,0x75,0x8f,0x29,0x0b});
            }
        }
    }

    internal sealed class FbxNode {
        public readonly string Name;
        public readonly List<FbxNode> Children = new List<FbxNode>();
        readonly object[] values;

        public FbxNode(string name, params object[] values) { Name = name; this.values = values; }
        public FbxNode Add(string name, params object[] values) {
            var child = new FbxNode(name, values);
            Children.Add(child);
            return child;
        }
        public void Write(BinaryWriter writer) {
            var stream = writer.BaseStream;
            long begin = stream.Position;
            writer.Write(0u);
            writer.Write(values.Length);
            writer.Write(0u);
            var name = Encoding.ASCII.GetBytes(Name);
            writer.Write((byte)name.Length);
            writer.Write(name);
            long start = stream.Position;
            foreach (object value in values) Property(writer, value);
            long attributes = stream.Position - start;
            foreach (var child in Children) child.Write(writer);
            if (Children.Count > 0) writer.Write(new byte[13]);
            long end = stream.Position;
            stream.Position = begin;
            writer.Write(checked((uint)end));
            writer.Write(values.Length);
            writer.Write(checked((uint)attributes));
            stream.Position = end;
        }
        static void Property(BinaryWriter writer, object value) {
            switch (value) {
                case int number: writer.Write((byte)'I'); writer.Write(number); break;
                case long number: writer.Write((byte)'L'); writer.Write(number); break;
                case double number: writer.Write((byte)'D'); writer.Write(number); break;
                case bool flag: writer.Write((byte)'C'); writer.Write(flag); break;
                case string words:
                    byte[] text = Encoding.UTF8.GetBytes(words);
                    writer.Write((byte)'S'); writer.Write(text.Length); writer.Write(text); break;
                case int[] indices:
                    ArrayHeader(writer, 'i', indices.Length, sizeof(int));
                    foreach (int item in indices) writer.Write(item);
                    break;
                case double[] numbers:
                    ArrayHeader(writer, 'd', numbers.Length, sizeof(double));
                    foreach (double item in numbers) writer.Write(item);
                    break;
                default: throw new InvalidOperationException("Unsupported FBX property type.");
            }
        }
        static void ArrayHeader(BinaryWriter writer, char type, int count, int size) {
            writer.Write((byte)type); writer.Write(count); writer.Write(0); writer.Write(checked(count * size));
        }
    }
}
