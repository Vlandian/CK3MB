using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Web.Script.Serialization;

using static CK3Browser.UiText;

namespace CK3Browser {
    internal static class Export {
        public static Tuple<string, string> ToFolder(Model model, int lod, string folder, string type) {
            string baseName = Path.GetFileNameWithoutExtension(model.Path) + "_" + type;
            string staging = Path.Combine(folder, ".ck3-export-" + Guid.NewGuid().ToString("N"));
            try {
                string warnings = Run(model, lod, staging, type);
                string destination = Path.Combine(folder, baseName);
                for (int i = 2; Directory.Exists(destination) || File.Exists(destination); i++)
                    destination = Path.Combine(folder, baseName + "_" + i);
                Directory.Move(staging, destination);
                return Tuple.Create(destination, warnings);
            } finally {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
            }
        }
        public static string Run(Model model, int lod, string destination, string type) {
            Directory.CreateDirectory(destination);
            var parts = model.AtLod(lod).ToList();
            var files = new TextureOutput(destination);
            string name = System.IO.Path.GetFileNameWithoutExtension(model.Path);
            if (type == "glb") {
                using (var writer = new GlbWriter(files)) writer.Save(parts, Path.Combine(destination, name + ".glb"));
            } else if (type == "obj") {
                Obj(parts, destination, name, files);
            } else if (type == "fbx") {
                new FbxWriter(files).Save(parts, Path.Combine(destination, name + ".fbx"));
            } else if (type == "ply") {
                Ply(parts, Path.Combine(destination, name + ".ply"));
            } else if (ImageFormats.Supports(type)) {
                foreach (string p in parts.SelectMany(part => part.Material.Textures()).Distinct(StringComparer.OrdinalIgnoreCase))
                    files.Save(p, "original", type);
                if (files.Count == 0) throw new IOException(T("Для выбранной модели не найдено текстур.", "The selected model has no available textures."));
            } else throw new NotSupportedException(T("Формат экспорта: ", "Unsupported export format: ") + type);
            return String.Join(Environment.NewLine, files.Warnings.Distinct());
        }

        static string Format(float value) { return value.ToString("R", CultureInfo.InvariantCulture); }
        static void Ply(List<ModelPart> parts, string path) {
            bool normals = parts.All(part => part.Normals != null);
            bool uv = parts.All(part => part.UV[0] != null);
            var header = new StringBuilder("ply\nformat binary_little_endian 1.0\ncomment CK3MB\n");
            header.Append("element vertex ").Append(parts.Sum(p => p.Positions.Length / 3)).Append('\n');
            header.Append("property float x\nproperty float y\nproperty float z\n");
            if (normals) header.Append("property float nx\nproperty float ny\nproperty float nz\n");
            if (uv) header.Append("property float s\nproperty float t\n");
            header.Append("element face ").Append(parts.Sum(p => p.Triangles.Length / 3))
                  .Append("\nproperty list uchar int vertex_indices\nend_header\n");
            using (var writer = new BinaryWriter(File.Create(path))) {
                writer.Write(Encoding.ASCII.GetBytes(header.ToString()));
                foreach (var part in parts) for (int i = 0; i < part.Positions.Length / 3; i++) {
                    // PLY does not signal an up axis. Write in Blender's Z-up coordinates.
                    var positions = part.Positions;
                    writer.Write(positions[i * 3]); writer.Write(-positions[i * 3 + 2]); writer.Write(positions[i * 3 + 1]);
                    if (normals) {
                        writer.Write(part.Normals[i * 3]); writer.Write(-part.Normals[i * 3 + 2]); writer.Write(part.Normals[i * 3 + 1]);
                    }
                    if (uv) { writer.Write(part.UV[0][i * 2]); writer.Write(1f - part.UV[0][i * 2 + 1]); }
                }
                int vertexOffset = 0;
                foreach (var part in parts) {
                    for (int i = 0; i < part.Triangles.Length; i += 3) {
                        writer.Write((byte)3);
                        for (int corner = 0; corner < 3; corner++) writer.Write(vertexOffset + part.Triangles[i + corner]);
                    }
                    vertexOffset += part.Positions.Length / 3;
                }
            }
        }
        static void Obj(List<ModelPart> parts, string directory, string name, TextureOutput textures) {
            using (var obj = new StreamWriter(Path.Combine(directory, name + ".obj"), false, new UTF8Encoding(false)))
            using (var mtl = new StreamWriter(Path.Combine(directory, name + ".mtl"), false, new UTF8Encoding(false))) {
                obj.WriteLine("mtllib " + name + ".mtl");
                int vertices = 1, uv = 1, normal = 1, material = 0;
                foreach (var part in parts) {
                    string id = "Material_" + ++material;
                    obj.WriteLine("o " + part.Name.Replace(' ', '_') + "_" + part.Slot);
                    obj.WriteLine("usemtl " + id);
                    mtl.WriteLine("newmtl " + id);
                    mtl.WriteLine("Kd 1 1 1");
                    string diffuse = textures.Save(part.Material.Diffuse, part.Material.Alpha ? "original" : "opaque");
                    if (diffuse != null) {
                        mtl.WriteLine("map_Kd " + diffuse);
                        if (part.Material.Alpha) mtl.WriteLine("map_d " + diffuse);
                    }
                    string nmap = textures.Save(part.Material.Normal, "normal");
                    if (nmap != null) mtl.WriteLine("norm " + nmap);
                    textures.Save(part.Material.Properties, "original");
                    for (int i = 0; i < part.Positions.Length; i += 3)
                        obj.WriteLine("v " + Format(part.Positions[i]) + " " + Format(part.Positions[i+1]) + " " + Format(part.Positions[i+2]));
                    var coords = part.UV[0];
                    if (coords != null) for (int i = 0; i < coords.Length; i += 2)
                        obj.WriteLine("vt " + Format(coords[i]) + " " + Format(1 - coords[i+1]));
                    if (part.Normals != null) for (int i = 0; i < part.Normals.Length; i += 3)
                        obj.WriteLine("vn " + Format(part.Normals[i]) + " " + Format(part.Normals[i+1]) + " " + Format(part.Normals[i+2]));
                    for (int i = 0; i < part.Triangles.Length; i += 3) {
                        obj.Write("f");
                        for (int j = 0; j < 3; j++) {
                            int ix = part.Triangles[i + j];
                            obj.Write(" " + (vertices + ix));
                            if (coords != null || part.Normals != null) {
                                obj.Write("/");
                                if (coords != null) obj.Write(uv + ix);
                                if (part.Normals != null) obj.Write("/" + (normal + ix));
                            }
                        }
                        obj.WriteLine();
                    }
                    vertices += part.Positions.Length / 3;
                    if (coords != null) uv += coords.Length / 2;
                    if (part.Normals != null) normal += part.Normals.Length / 3;
                }
            }
        }
    }

    internal sealed class TextureOutput {
        readonly string root;
        readonly Dictionary<string, string> paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Warnings = new List<string>();
        public int Count { get { return paths.Values.Count(v => v != null); } }
        public TextureOutput(string root) { this.root = root; }
        public string Save(string source, string role, string format = "png") {
            if (source == null) return null;
            format = ImageFormats.Normalize(format);
            string key = source + "|" + role + "|" + format;
            string relative;
            if (paths.TryGetValue(key, out relative)) return relative;
            try {
                var image = ImageData.Read(source);
                if (role == "normal") image = image.NormalMap();
                if (role == "pbr") image = image.MetallicRoughness();
                string stem = Path.GetFileNameWithoutExtension(source);
                string suffix = role == "normal" || role == "pbr" ? "_" + role : "";
                string file = stem + suffix + "." + format;
                int number = 1;
                while (!names.Add(file)) file = stem + suffix + "_" + ++number + "." + format;
                Directory.CreateDirectory(Path.Combine(root, "textures"));
                relative = "textures/" + file;
                File.WriteAllBytes(Path.Combine(root, relative), image.Encode(format, role == "opaque"));
                return paths[key] = relative;
            } catch (Exception error) when (error is IOException || error is NotSupportedException || error is FormatException) {
                Warnings.Add(Path.GetFileName(source) + ": " + error.Message);
                return paths[key] = null;
            }
        }
        public byte[] Bytes(string relative) { return File.ReadAllBytes(Path.Combine(root, relative)); }
    }

    internal sealed class GlbWriter : IDisposable {
        readonly TextureOutput output;
        readonly MemoryStream bin = new MemoryStream();
        readonly BinaryWriter writer;
        readonly List<object> accessors = new List<object>(), views = new List<object>(), meshes = new List<object>(),
            materials = new List<object>(), textures = new List<object>(), images = new List<object>(), skins = new List<object>();
        readonly List<Dictionary<string, object>> nodes = new List<Dictionary<string, object>>();
        readonly List<int> roots = new List<int>();
        readonly Dictionary<string, int> textureIds = new Dictionary<string, int>();
        readonly Dictionary<string, int> skinIds = new Dictionary<string, int>();
        public GlbWriter(TextureOutput output) { this.output = output; writer = new BinaryWriter(bin); }
        int View(byte[] data, int target = 0) {
            while (bin.Position % 4 != 0) writer.Write((byte)0);
            var view = new Dictionary<string, object> { {"buffer", 0}, {"byteOffset", (int)bin.Position}, {"byteLength", data.Length} };
            if (target != 0) view["target"] = target;
            views.Add(view);
            writer.Write(data);
            return views.Count - 1;
        }
        int Access(Array array, string type, int count, int component, int bytes, int target = 0, float[] min = null, float[] max = null) {
            var data = new byte[array.Length * bytes];
            Buffer.BlockCopy(array, 0, data, 0, data.Length);
            var a = new Dictionary<string, object> {{"bufferView", View(data, target)}, {"componentType", component}, {"count", count}, {"type", type}};
            if (min != null) { a["min"] = min; a["max"] = max; }
            accessors.Add(a);
            return accessors.Count - 1;
        }
        int? Texture(string source, string role) {
            string path = output.Save(source, role);
            if (path == null) return null;
            int id;
            if (textureIds.TryGetValue(path, out id)) return id;
            images.Add(new { bufferView = View(output.Bytes(path)), mimeType = "image/png", name = Path.GetFileNameWithoutExtension(path) });
            textures.Add(new { source = images.Count - 1 });
            textureIds.Add(path, textures.Count - 1);
            return textures.Count - 1;
        }
        int Material(MaterialInfo material, bool hasUV) {
            var pbr = new Dictionary<string, object> {{"metallicFactor", 0}, {"roughnessFactor", 0.65}};
            var item = new Dictionary<string, object> {{"name", material.Shader}, {"pbrMetallicRoughness", pbr}};
            if (hasUV) {
                int? color = Texture(material.Diffuse, material.Alpha ? "original" : "opaque");
                int? normal = Texture(material.Normal, "normal");
                int? properties = Texture(material.Properties, "pbr");
                if (color.HasValue) pbr["baseColorTexture"] = new { index = color.Value };
                if (normal.HasValue) item["normalTexture"] = new { index = normal.Value };
                if (properties.HasValue) {
                    pbr["metallicRoughnessTexture"] = new { index = properties.Value };
                    pbr["metallicFactor"] = pbr["roughnessFactor"] = 1;
                }
                if (material.Alpha && color.HasValue) {
                    item["alphaMode"] = "MASK"; item["alphaCutoff"] = 0.5; item["doubleSided"] = true;
                }
            }
            materials.Add(item);
            return materials.Count - 1;
        }
        int Skin(ModelPart part, Dictionary<string, int> attrs) {
            var rig = SkinData.Read(part);
            if (rig == null) return -1;
            int vertexCount = part.Positions.Length / 3;
            int skin;
            if (!skinIds.TryGetValue(rig.Key, out skin)) {
                int first = nodes.Count;
                for (int i = 0; i < rig.Names.Length; i++) {
                    int parent = rig.Parents[i];
                    nodes.Add(new Dictionary<string, object> {
                        {"name",rig.Names[i]},
                        {"matrix", SkinData.Flatten(rig.Local(i))}
                    });
                    if (parent < 0) roots.Add(first + i);
                }
                for (int i = 0; i < rig.Names.Length; i++) {
                    var children = Enumerable.Range(0, rig.Names.Length).Where(j => rig.Parents[j] == i).Select(j => first + j).ToArray();
                    if (children.Length > 0) nodes[first + i]["children"] = children;
                }
                int matrices = Access(rig.Inverse.SelectMany(SkinData.Flatten).ToArray(), "MAT4", rig.Names.Length, 5126, 4);
                skins.Add(new { joints = Enumerable.Range(first, rig.Names.Length).ToArray(), inverseBindMatrices = matrices });
                skinIds[rig.Key] = skin = skins.Count - 1;
            }
            attrs["JOINTS_0"] = Access(rig.Joints, "VEC4", vertexCount, 5123, 2, 34962);
            attrs["WEIGHTS_0"] = Access(rig.Weights, "VEC4", vertexCount, 5126, 4, 34962);
            return skin;
        }
        public void Save(List<ModelPart> parts, string path) {
            foreach (var part in parts) {
                var attrs = new Dictionary<string, int>();
                var min = new[] {float.MaxValue,float.MaxValue,float.MaxValue};
                var max = new[] {float.MinValue,float.MinValue,float.MinValue};
                for (int i = 0; i < part.Positions.Length; i++) {
                    min[i%3] = Math.Min(min[i%3], part.Positions[i]); max[i%3] = Math.Max(max[i%3], part.Positions[i]);
                }
                int vertexCount = part.Positions.Length / 3;
                attrs["POSITION"] = Access(part.Positions, "VEC3", vertexCount, 5126, 4, 34962, min, max);
                if (part.Normals != null) {
                    var normals = (float[])part.Normals.Clone();
                    for (int i = 0; i < normals.Length; i += 3) {
                        var n = new Vector3(normals[i], normals[i+1], normals[i+2]);
                        n = n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitY;
                        normals[i] = n.X; normals[i+1] = n.Y; normals[i+2] = n.Z;
                    }
                    attrs["NORMAL"] = Access(normals, "VEC3", vertexCount, 5126, 4, 34962);
                }
                for (int i = 0; i < part.UV.Length; i++) if (part.UV[i] != null)
                    attrs["TEXCOORD_" + i] = Access(part.UV[i], "VEC2", vertexCount, 5126, 4, 34962);
                int skin = Skin(part, attrs);
                int indices = Access(part.Triangles, "SCALAR", part.Triangles.Length, 5125, 4, 34963);
                meshes.Add(new { name = part.Name, primitives = new[] {
                    new { attributes = attrs, indices, material = Material(part.Material, part.UV[0] != null) }
                }});
                var node = new Dictionary<string, object> {{"name", part.Name + "_" + part.Slot}, {"mesh", meshes.Count - 1}};
                if (skin >= 0) node["skin"] = skin;
                roots.Add(nodes.Count); nodes.Add(node);
            }
            while (bin.Position % 4 != 0) writer.Write((byte)0);
            var doc = new Dictionary<string, object> {
                {"asset", new {version = "2.0", generator = "CK3 Model Browser"}},
                {"scene", 0}, {"scenes", new[] {new {nodes = roots}}},
                {"nodes", nodes}, {"meshes", meshes}, {"materials", materials},
                {"accessors", accessors}, {"bufferViews", views}, {"buffers", new[] {new {byteLength = bin.Length}}}
            };
            if (skins.Count > 0) doc["skins"] = skins;
            if (textures.Count > 0) { doc["textures"] = textures; doc["images"] = images; }
            byte[] json = Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(doc));
            using (var file = new BinaryWriter(File.Create(path))) {
                int padded = (json.Length + 3) & ~3;
                file.Write(0x46546C67); file.Write(2); file.Write(28 + padded + (int)bin.Length);
                file.Write(padded); file.Write(0x4E4F534A); file.Write(json);
                for (int i = json.Length; i < padded; i++) file.Write((byte)32);
                file.Write((int)bin.Length); file.Write(0x004E4942);
                bin.Position = 0; bin.CopyTo(file.BaseStream);
            }
        }
        public void Dispose() { writer.Dispose(); bin.Dispose(); }
    }
}
