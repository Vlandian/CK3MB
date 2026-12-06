using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

using static CK3Browser.UiText;

namespace CK3Browser {
    internal sealed class PdxBlock {
        public string Name;
        public readonly Dictionary<string, object> Values = new Dictionary<string, object>();
        public readonly List<PdxBlock> Blocks = new List<PdxBlock>();
        public T Get<T>(string key, T fallback = default(T)) {
            object value;
            return Values.TryGetValue(key, out value) && value is T ? (T)value : fallback;
        }
        public PdxBlock Child(string name) { return Blocks.FirstOrDefault(b => b.Name == name); }
        public static PdxBlock Read(string path) {
            using (var reader = new BinaryReader(File.OpenRead(path), Encoding.GetEncoding(28591))) {
                if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "@@b@")
                    throw new InvalidDataException(T("Неизвестный формат .mesh", "Unknown .mesh format."));
                var root = new PdxBlock { Name = "File" };
                var parents = new List<PdxBlock> { root };
                while (reader.BaseStream.Position < reader.BaseStream.Length) {
                    byte marker = reader.ReadByte();
                    if (marker == '[') {
                        int depth = 1;
                        byte next = reader.ReadByte();
                        while (next == '[') { depth++; next = reader.ReadByte(); }
                        if (depth > parents.Count) throw new InvalidDataException(T("Повреждена иерархия .mesh", "Invalid .mesh hierarchy."));
                        var name = new StringBuilder();
                        while (next != 0) { name.Append((char)next); next = reader.ReadByte(); }
                        var item = new PdxBlock { Name = name.ToString() };
                        parents.RemoveRange(depth, parents.Count - depth);
                        parents[depth - 1].Blocks.Add(item);
                        parents.Add(item);
                    } else if (marker == '!') {
                        var key = Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));
                        char kind = (char)reader.ReadByte();
                        int count = reader.ReadInt32();
                        long remaining = reader.BaseStream.Length - reader.BaseStream.Position;
                        if (count < 0 || count * 4L > remaining) throw new InvalidDataException(T("Некорректный размер поля ", "Invalid size for field ") + key);
                        object value;
                        if (kind == 'i') {
                            var data = new int[count];
                            for (int i = 0; i < count; i++) data[i] = reader.ReadInt32();
                            value = data;
                        } else if (kind == 'f') {
                            var data = new float[count];
                            for (int i = 0; i < count; i++) data[i] = reader.ReadSingle();
                            value = data;
                        } else if (kind == 's' && count == 1) {
                            int size = reader.ReadInt32();
                            if (size < 0 || size > remaining - 4) throw new InvalidDataException(T("Повреждена строка ", "Invalid string in field ") + key);
                            value = Encoding.GetEncoding(28591).GetString(reader.ReadBytes(size)).TrimEnd('\0');
                        } else {
                            throw new InvalidDataException(T("Неизвестный тип поля ", "Unknown field type for ") + key);
                        }
                        parents.Last().Values[key] = value;
                    } else {
                        throw new InvalidDataException(T("Неизвестный блок .mesh", "Unknown .mesh block."));
                    }
                }
                return root;
            }
        }
    }

    internal sealed class Catalog {
        public string Root;
        public string[] Files;
        public LibraryMod[] Mods { get; private set; }
        readonly Dictionary<LibraryMod, LibraryMod[]> dependencies = new Dictionary<LibraryMod, LibraryMod[]>();
        readonly List<string> assetFiles = new List<string>();
        readonly Lazy<Dictionary<string, List<AssetDefinition>>> definitions;
        readonly Dictionary<string, List<string>> textures = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        public Catalog(string selected) : this(selected, new LibraryMod[0]) {}
        public Catalog(string selected, IEnumerable<LibraryMod> mods) {
            Mods = mods.OrderByDescending(m => m.Root.Length).ToArray();
            foreach (var mod in Mods) {
                var found = new List<LibraryMod>();
                GatherDependencies(mod, new HashSet<LibraryMod> { mod }, found);
                dependencies[mod] = found.ToArray();
            }
            var starts = new List<string>();
            if (selected != null) {
                Root = Path.GetFullPath(selected).TrimEnd(Path.DirectorySeparatorChar);
                if (Directory.Exists(Path.Combine(Root, "game", "gfx"))) Root = Path.Combine(Root, "game");
                if (!Directory.Exists(Path.Combine(Root, "gfx")) && !Directory.Exists(Path.Combine(Root, "dlc")))
                    throw new IOException(T("Выберите папку CK3 или её подпапку game.", "Select the CK3 folder or its game subfolder."));
                starts.Add(Path.Combine(Root, "gfx"));
                starts.Add(Path.Combine(Root, "dlc"));
            }
            starts.AddRange(Mods.Select(mod => Path.Combine(mod.Root, "gfx")));
            var meshes = new List<string>();
            foreach (var file in starts.Where(Directory.Exists).SelectMany(Walk).Distinct(StringComparer.OrdinalIgnoreCase)) {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                switch (extension) {
                    case ".mesh": meshes.Add(file); break;
                    case ".asset": assetFiles.Add(file); break;
                    case ".dds": case ".png": case ".bmp": case ".jpg": case ".jpeg": case ".tif": case ".tiff":
                        string name = Path.GetFileName(file);
                        List<string> items;
                        if (!textures.TryGetValue(name, out items)) textures[name] = items = new List<string>();
                        items.Add(file);
                        break;
                }
            }
            Files = meshes.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
            definitions = new Lazy<Dictionary<string, List<AssetDefinition>>>(IndexAssets);
        }
        static IEnumerable<string> Walk(string root) {
            var pending = new Stack<string>();
            pending.Push(root);
            while (pending.Count > 0) {
                var dir = pending.Pop();
                string[] files, children;
                try { files = Directory.GetFiles(dir); children = Directory.GetDirectories(dir); }
                catch (UnauthorizedAccessException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
                foreach (var file in files) yield return file;
                foreach (var child in children)
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) pending.Push(child);
            }
        }
        void GatherDependencies(LibraryMod mod, HashSet<LibraryMod> seen, List<LibraryMod> found) {
            foreach (string name in mod.Dependencies) {
                var matches = Mods.Where(other => Equal(other.Name, name)).Take(2).ToArray();
                if (matches.Length != 1 || !seen.Add(matches[0])) continue;
                var dependency = matches[0];
                found.Add(dependency);
                GatherDependencies(dependency, seen, found);
            }
        }
        public LibraryMod ModFor(string path) { return Mods.FirstOrDefault(m => Under(path, m.Root)); }
        public string Relative(string path) { return path.Substring((ModFor(path)?.Root ?? Root).Length + 1); }
        static bool Under(string path, string root) {
            return root != null && path.StartsWith(root + @"\", StringComparison.OrdinalIgnoreCase);
        }
        public IEnumerable<string> VisibleFiles(LibraryMod mod) { return Files.Where(file => ModFor(file) == mod); }

        static bool Equal(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        internal static string ContentRoot(string file) {
            for (string dir = Path.GetDirectoryName(file); dir != null; dir = Path.GetDirectoryName(dir))
                if (Equal(Path.GetFileName(dir), "gfx")) return Path.GetDirectoryName(dir);
            return null;
        }
        IEnumerable<string> Paths(string source, string path, LibraryMod contextMod = null) {
            if (Path.IsPathRooted(path)) { yield return path; yield break; }
            string context = Path.GetDirectoryName(source);
            string scope = ContentRoot(source) ?? Root;
            var mod = contextMod ?? ModFor(source);
            string relative = Under(context, scope) ? context.Substring(scope.Length + 1) : "";
            if (path.StartsWith(@"gfx\", StringComparison.OrdinalIgnoreCase)) {
                foreach (var root in SearchRoots(scope, mod)) yield return Path.Combine(root, path);
            } else {
                if (mod != null && mod.Root != scope && relative.Length > 0) {
                    yield return Path.Combine(mod.Root, relative, path);
                    yield return Path.Combine(mod.Root, relative, "textures", path);
                }
                yield return Path.Combine(context, path);
                yield return Path.Combine(context, "textures", path);
                if (relative.Length > 0) {
                    foreach (var root in SearchRoots(scope, mod)) {
                        for (string dir = Path.Combine(root, relative); Under(dir, root); dir = Path.GetDirectoryName(dir)) {
                            yield return Path.Combine(dir, path);
                            yield return Path.Combine(dir, "textures", path);
                            if (path != Path.GetFileName(path)) break;
                        }
                    }
                }
            }
        }
        IEnumerable<string> SearchRoots(string scope, LibraryMod mod) {
            if (mod != null) yield return mod.Root;
            if (scope != null && !Equal(scope, mod?.Root)) yield return scope;
            if (mod != null) foreach (var dependency in dependencies[mod])
                if (!Equal(scope, dependency.Root)) yield return dependency.Root;
            if (Root != null && !Equal(scope, Root)) yield return Root;
        }
        int ScopeRank(string file, LibraryMod active) {
            var owner = ModFor(file);
            if (owner == null) return 0;
            if (owner == active) return 2;
            if (active != null && dependencies[active].Contains(owner)) return 1;
            return -1;
        }
        public string Texture(string mesh, string reference, string asset = null, bool localOnly = false) {
            if (String.IsNullOrWhiteSpace(reference)) return null;
            string path = reference.Trim().Replace('/', '\\');
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.StartsWith("@", StringComparison.Ordinal)) return null;
            var active = ModFor(mesh) ?? (asset == null ? null : ModFor(asset));
            foreach (string context in new[] { asset ?? mesh, mesh }.Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (string candidate in Paths(context, path, active))
                    if (File.Exists(candidate) && ScopeRank(Path.GetFullPath(candidate), active) >= 0)
                        return Path.GetFullPath(candidate);
            List<string> matches;
            if (localOnly || path != Path.GetFileName(path) || !textures.TryGetValue(path, out matches)) return null;

            string source = asset ?? mesh;
            string scopeRoot = ContentRoot(source);
            string meshRoot = ContentRoot(mesh);
            var ranked = matches.Where(file => ScopeRank(file, active) >= 0 && File.Exists(file)).Select(file => new {
                File = file, Owner = ScopeRank(file, active), Zone = Equal(ContentRoot(file), scopeRoot) ? 2 : Equal(ContentRoot(file), meshRoot) ||
                    Equal(ContentRoot(file), Root) ? 1 : 0,
                Proximity = Math.Max(CommonContentDepth(file, source), CommonContentDepth(file, mesh))
            }).OrderByDescending(v => v.Owner).ThenByDescending(v => v.Zone).ThenByDescending(v => v.Proximity).Take(2).ToArray();
            if (ranked.Length == 0) return null;
            if (ranked.Length == 2 && ranked[0].Owner == ranked[1].Owner &&
                ranked[0].Zone == ranked[1].Zone && ranked[0].Proximity == ranked[1].Proximity) return null;
            return ranked[0].File;
        }
        static int CommonFolderDepth(string a, string b) {
            string[] left = Path.GetDirectoryName(a).Split('\\');
            string[] right = Path.GetDirectoryName(b).Split('\\');
            int count = 0;
            while (count < Math.Min(left.Length, right.Length) && Equal(left[count], right[count])) count++;
            return count;
        }
        static int CommonContentDepth(string a, string b) {
            string left = ContentRoot(a), right = ContentRoot(b);
            return left != null && right != null ? CommonFolderDepth(a.Substring(left.Length), b.Substring(right.Length))
                : CommonFolderDepth(a, b);
        }
        Dictionary<string, List<AssetDefinition>> IndexAssets() {
            var result = new Dictionary<string, List<AssetDefinition>>(StringComparer.OrdinalIgnoreCase);
            var meshes = new HashSet<string>(Files, StringComparer.OrdinalIgnoreCase);
            var meshNames = Files.ToLookup(Path.GetFileName, StringComparer.OrdinalIgnoreCase);
            foreach (string file in assetFiles.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)) {
                var owner = ModFor(file);
                string data;
                try { data = File.ReadAllText(file); }
                catch (IOException) { continue; }
                catch (UnauthorizedAccessException) { continue; }
                if (data.IndexOf("pdxmesh", StringComparison.OrdinalIgnoreCase) < 0) continue;
                foreach (var asset in AssetDefinition.Read(file, data)) {
                    foreach (string reference in new[] { asset.MeshReference }.Concat(asset.BlendShapes)) {
                        string name = reference.Replace('/', '\\');
                        if (name.IndexOfAny(Path.GetInvalidPathChars()) >= 0) continue;
                        string mesh;
                        try { mesh = Paths(file, name).Select(Path.GetFullPath).FirstOrDefault(meshes.Contains); }
                        catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { continue; }
                        if (mesh == null && name == Path.GetFileName(name)) {
                            var candidates = meshNames[name].Where(p => ModFor(p) == owner).Take(2).ToArray();
                            if (candidates.Length == 1) mesh = candidates[0];
                        }
                        if (mesh == null) continue;
                        List<AssetDefinition> list;
                        if (!result.TryGetValue(mesh, out list)) result.Add(mesh, list = new List<AssetDefinition>());
                        list.Add(reference == asset.MeshReference ? asset : asset.ForBlendShape());
                    }
                }
            }
            return result;
        }
        public List<AssetDefinition> ForMesh(string path) {
            var active = ModFor(path);
            var matches = new List<AssetDefinition>();
            List<AssetDefinition> found;
            if (definitions.Value.TryGetValue(path, out found)) matches.AddRange(found);
            if (active != null) {
                string relative = Relative(path);
                foreach (string root in SearchRoots(active.Root, active).Skip(1)) {
                    if (definitions.Value.TryGetValue(Path.Combine(root, relative), out found)) matches.AddRange(found);
                }
            }
            string stem = Path.GetFileNameWithoutExtension(path);
            return matches.Where(a => ScopeRank(a.Path, active) >= 0)
                .OrderByDescending(a => ScopeRank(a.Path, active)).ThenBy(a => a.Inherits)
                .ThenByDescending(a => Equal(Path.GetFileNameWithoutExtension(a.Path), stem))
                .ThenByDescending(a => Equal(a.Name, stem + "_mesh") || Equal(a.Name, stem))
                .ThenByDescending(a => CommonFolderDepth(a.Path, path)).ToList();
        }
    }

    internal sealed class AssetEntry {
        public string Name, Value;
        public List<AssetEntry> Entries;
        public static string Field(List<AssetEntry> entries, string field) {
            return entries.LastOrDefault(e => String.Equals(e.Name, field, StringComparison.OrdinalIgnoreCase))?.Value;
        }
        static readonly Regex Token = new Regex(@"""[^""]*""|#[^\r\n]*|[{}=]|[^\s""#{}=]+");
        public static List<AssetEntry> Parse(string text) {
            string[] tokens = Token.Matches(text).Cast<Match>().Select(m => m.Value).Where(t => t[0] != '#').ToArray();
            var root = new List<AssetEntry>();
            var stack = new Stack<List<AssetEntry>>();
            stack.Push(root);
            for (int i = 0; i < tokens.Length; i++) {
                var key = tokens[i];
                if (key == "}") { if (stack.Count > 1) stack.Pop(); }
                else if (key == "{") stack.Push(new List<AssetEntry>());
                else if (i + 2 < tokens.Length && tokens[i + 1] == "=") {
                    var entry = new AssetEntry { Name = key };
                    stack.Peek().Add(entry);
                    i += 2;
                    if (tokens[i] == "{") {
                        entry.Entries = new List<AssetEntry>();
                        stack.Push(entry.Entries);
                    } else entry.Value = tokens[i].Trim('"');
                } else if (key != "=") stack.Peek().Add(new AssetEntry { Name = "", Value = key.Trim('"') });
            }
            return root;
        }
    }
    internal sealed class AssetDefinition {
        public string Path, Name, MeshReference;
        public bool Inherits;
        public List<string> BlendShapes = new List<string>();
        public Dictionary<string, AssetEntry> Sections = new Dictionary<string, AssetEntry>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> variables;
        public string Value(List<AssetEntry> entries, string field) {
            if (entries == null) return null;
            string value = AssetEntry.Field(entries, field);
            for (int i = 0; i < 12 && value != null && value.StartsWith("@", StringComparison.Ordinal); i++)
                if (!variables.TryGetValue(value, out value)) return null;
            return value != null && !value.StartsWith("@", StringComparison.Ordinal) ? value : null;
        }
        internal static string ShapeKey(string shape, int index) {
            return shape.Split(':').Last().Replace('|', '_') + ":" + index;
        }
        public AssetDefinition ForBlendShape() {
            var copy = (AssetDefinition)MemberwiseClone();
            copy.Inherits = true;
            return copy;
        }
        public AssetEntry FindSection(string shape, int index, bool onlySection) {
            AssetEntry exact;
            if (Sections.TryGetValue(ShapeKey(shape, index), out exact)) return exact;
            if (!Inherits) return null;
            if (onlySection && Sections.Count == 1) return Sections.Values.First();
            var bySlot = Sections.Where(kv => kv.Key.EndsWith(":" + index, StringComparison.Ordinal)).Select(kv => kv.Value).Take(2).ToArray();
            return bySlot.Length == 1 ? bySlot[0] : null;
        }
        public static IEnumerable<AssetDefinition> Read(string path, string content) {
            var parsed = AssetEntry.Parse(content);
            var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in parsed)
                if (entry.Name.StartsWith("@", StringComparison.Ordinal) && entry.Value != null) vars[entry.Name] = entry.Value;
            foreach (var block in parsed.Where(e => e.Name == "pdxmesh" && e.Entries != null)) {
                var asset = new AssetDefinition { Path = path, variables = vars };
                asset.Name = asset.Value(block.Entries, "name");
                asset.MeshReference = asset.Value(block.Entries, "file");
                if (String.IsNullOrWhiteSpace(asset.MeshReference)) continue;
                foreach (var shape in block.Entries.Where(e => e.Name == "blend_shape" && e.Entries != null)) {
                    string target = asset.Value(shape.Entries, "type");
                    if (target != null && target.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)) asset.BlendShapes.Add(target);
                }
                foreach (var section in block.Entries.Where(e => e.Name == "meshsettings" && e.Entries != null)) {
                    string name = asset.Value(section.Entries, "name");
                    int slot;
                    if (name != null && Int32.TryParse(asset.Value(section.Entries, "index") ?? "0", out slot))
                        asset.Sections[ShapeKey(name, slot)] = section;
                }
                if (asset.Sections.Count > 0) yield return asset;
            }
        }
    }

    internal sealed class MaterialInfo {
        public string Shader, Diffuse, Normal, Properties;
        public string[] Missing;
        public string[] References, Automatic;
        public TextureSource[] Sources;
        public bool Alpha { get { return Regex.IsMatch(Shader, "alpha|^portrait_hair$|^tree$", RegexOptions.IgnoreCase); } }
        public IEnumerable<string> Textures() { return new[] { Diffuse, Normal, Properties }.Where(p => p != null); }
        public string GetMap(int index) { return index == 0 ? Diffuse : index == 1 ? Normal : Properties; }
        public void SetMap(int index, string path) {
            if (index == 0) Diffuse = path;
            else if (index == 1) Normal = path;
            else Properties = path;
            Missing = References.Where((value, slot) => GetMap(slot) == null && value != null).ToArray();
        }
    }
    internal sealed class ModelPart {
        public string Name;
        public int Slot, Lod;
        public float[] Positions, Normals, Weights;
        public int[] Triangles, BoneIndices;
        public float[][] UV;
        public MaterialInfo Material;
        public PdxBlock Skeleton;
    }
    internal sealed class Model {
        public string Path;
        public readonly List<ModelPart> Parts = new List<ModelPart>();
        public IEnumerable<ModelPart> AtLod(int lod) { return Parts.Where(p => lod < 0 || p.Lod < 0 || p.Lod == lod); }
        public static Model Read(Catalog catalog, string path) {
            path = System.IO.Path.GetFullPath(path);
            var model = new Model { Path = path };
            var settings = catalog.ForMesh(path);
            var root = PdxBlock.Read(path);
            var objects = root.Child("object");
            if (objects == null) throw new InvalidDataException(T("В файле нет геометрии.", "The file contains no geometry."));
            foreach (var shape in objects.Blocks) {
                var lod = shape.Get<int[]>("lod");
                var match = Regex.Match(shape.Name, @"lod_?(\d+)", RegexOptions.IgnoreCase);
                int level = lod?.Length > 0 ? lod[0] : match.Success ? Int32.Parse(match.Groups[1].Value) : -1;
                int slot = 0;
                var sections = shape.Blocks.Where(b => b.Name == "mesh").ToArray();
                foreach (var item in sections) {
                    int index = slot++;
                    var positions = item.Get<float[]>("p");
                    var triangles = item.Get<int[]>("tri");
                    if (positions == null || triangles == null || triangles.Length == 0) continue;
                    if (positions.Length % 3 != 0 || triangles.Length % 3 != 0 ||
                        triangles.Any(v => v < 0 || v >= positions.Length / 3) || positions.Any(f => Single.IsNaN(f) || Single.IsInfinity(f)))
                        throw new InvalidDataException(T("Повреждена геометрия ", "Invalid geometry in ") + shape.Name);
                    var normals = item.Get<float[]>("n");
                    if (normals?.Length != positions.Length) normals = null;
                    // Clausewitz and glTF are both Y-up. Negating Z changes handedness.
                    for (int i = 2; i < positions.Length; i += 3) positions[i] = -positions[i];
                    if (normals != null) for (int i = 2; i < normals.Length; i += 3) normals[i] = -normals[i];
                    for (int i = 0; i < triangles.Length; i += 3) {
                        int swap = triangles[i + 1]; triangles[i + 1] = triangles[i + 2]; triangles[i + 2] = swap;
                    }
                    var material = item.Child("material");
                    var declared = settings.Select(a => new { Asset = a, Section = a.FindSection(shape.Name, index, sections.Length == 1) })
                        .FirstOrDefault(matchSection => matchSection.Section != null);
                    model.Parts.Add(new ModelPart {
                        Name = shape.Name, Slot = index, Lod = level, Positions = positions, Normals = normals, Triangles = triangles,
                        UV = Enumerable.Range(0, 4).Select(i => item.Get<float[]>("u" + i)).Select(uv => uv?.Length == positions.Length / 3 * 2 ? uv : null).ToArray(),
                        Material = TextureMaps.Resolve(catalog, path, sections.Length == 1, material, declared?.Asset, declared?.Section.Entries),
                        Skeleton = shape.Child("skeleton"), Weights = item.Child("skin")?.Get<float[]>("w"),
                        BoneIndices = item.Child("skin")?.Get<int[]>("ix")
                    });
                }
            }
            if (model.Parts.Count == 0) throw new InvalidDataException(T("В файле нет треугольников.", "The file contains no triangles."));
            return model;
        }
    }
}
