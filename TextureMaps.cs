using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using static CK3Browser.UiText;

namespace CK3Browser {
    internal sealed class TextureOverrides {
        readonly string file;
        Dictionary<string, string> paths;
        public TextureOverrides(string file) {
            this.file = file;
            try {
                if (File.Exists(file)) paths = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(file));
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException) { }
            if (paths == null) paths = new Dictionary<string, string>();
        }
        static string Key(string mesh, ModelPart part, int slot) {
            return mesh.ToUpperInvariant() + "|" + part.Name + "|" + part.Slot + "|" + slot;
        }
        public Dictionary<string, string> Snapshot() { return new Dictionary<string, string>(paths); }
        public static void Apply(Model model, Dictionary<string, string> overrides) {
            foreach (var part in model.Parts) for (int slot = 0; slot < 3; slot++) {
                string replacement;
                if (overrides.TryGetValue(Key(model.Path, part, slot), out replacement) && File.Exists(replacement))
                    part.Material.SetMap(slot, replacement);
            }
        }
        public void Save(string mesh, ModelPart part, int slot, string replacement) {
            var updated = Snapshot();
            string key = Key(mesh, part, slot);
            if (replacement == null) updated.Remove(key);
            else updated[key] = replacement;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string staging = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(staging, new JavaScriptSerializer().Serialize(updated));
                if (File.Exists(file)) File.Replace(staging, file, null);
                else File.Move(staging, file);
                paths = updated;
            } finally {
                if (File.Exists(staging)) File.Delete(staging);
            }
        }
    }

    internal enum TextureSource { None, ParentAsset, Asset, Mesh, ModelName, TextureSet }

    internal static class TextureMaps {
        public static string Describe(TextureSource source) {
            switch (source) {
                case TextureSource.ParentAsset: return T("Материал родительской модели", "Parent model material");
                case TextureSource.Asset: return T("Из .asset", "From .asset");
                case TextureSource.Mesh: return T("Из .mesh", "From .mesh");
                case TextureSource.ModelName: return T("Подобран комплект по имени модели", "Matched the model's texture set");
                case TextureSource.TextureSet: return T("Подобрано по имени набора", "Matched by texture set name");
                default: return "";
            }
        }
        static readonly string[] Fields = {"texture_diffuse", "texture_normal", "texture_specular"};
        static readonly string[] BinaryFields = {"diff", "n", "spec"};
        static readonly string[][] Suffixes = {
            new[] {"_diffuse", "_basecolor", "_base_color", "_albedo", "_diff", "_color"},
            new[] {"_normal", "_normals", "_nrm", "_n"},
            new[] {"_properties", "_props", "_gloss", "_specular", "_spec"}
        };
        static readonly Regex MapSuffix = new Regex(
            @"_(base_?color|properties|diffuse|normal[s]?|albedo|gloss|roughness|specular|props|nrm|diff|color|spec|n)$",
            RegexOptions.IgnoreCase);
        static readonly Regex Generic = new Regex(@"^(defaultmaterial|neutral_defaultmaterial|phong\d*sg|lambert\d*sg|material\d*|n|diffuse|normal|properties)$",
            RegexOptions.IgnoreCase);
        static readonly Regex BlendSuffix = new Regex(@"_bs_.*$", RegexOptions.IgnoreCase);

        static string FileStem(string file) {
            if (String.IsNullOrEmpty(file) || file.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            string stem = MapSuffix.Replace(Path.GetFileNameWithoutExtension(file), "");
            return stem.Length > 0 && !Generic.IsMatch(stem) ? stem : null;
        }
        static string FindExact(Catalog catalog, string mesh, string reference, string source) {
            if (String.IsNullOrWhiteSpace(reference) || reference.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            string found = catalog.Texture(mesh, reference, source);
            if (found != null) return found;
            // DCC exporters sometimes embed absolute paths from the artist's workstation.
            if (Path.IsPathRooted(reference) && FileStem(reference) != null)
                return catalog.Texture(mesh, Path.GetFileName(reference), source);
            return null;
        }
        public static MaterialInfo Resolve(Catalog catalog, string mesh, bool singleSection, PdxBlock binary,
                AssetDefinition asset, List<AssetEntry> section) {
            var material = new MaterialInfo {
                Shader = asset?.Value(section, "shader") ?? binary?.Get<string>("shader") ?? "standard",
                References = new string[3], Sources = new TextureSource[3], Automatic = new string[3]
            };
            var preferred = Fields.Select(f => asset?.Value(section, f)).ToArray();
            var embedded = BinaryFields.Select(f => binary?.Get<string>(f)).ToArray();
            var maps = new string[3];
            for (int i = 0; i < maps.Length; i++) {
                material.References[i] = Reference(preferred[i]) ?? Reference(embedded[i]);
                maps[i] = FindExact(catalog, mesh, preferred[i], asset?.Path);
                if (maps[i] != null) {
                    material.Sources[i] = asset.Inherits ? TextureSource.ParentAsset : TextureSource.Asset;
                } else {
                    maps[i] = FindExact(catalog, mesh, embedded[i], null);
                    if (maps[i] != null) material.Sources[i] = TextureSource.Mesh;
                }
            }
            if (!String.Equals(material.Shader, "Collision", StringComparison.OrdinalIgnoreCase)) {
                // Some inventory models reuse a portrait's texture set under the short mesh name.
                if (singleSection && maps.All(path => path == null) && material.References.All(reference => reference != null)) {
                    string name = BlendSuffix.Replace(Path.GetFileNameWithoutExtension(mesh), "");
                    string color = TrySet(catalog, mesh, null, name, 0, false, false);
                    if (color != null) {
                        string normal = TrySet(catalog, color, null, name, 1, false, true);
                        string properties = TrySet(catalog, color, null, name, 2, false, true);
                        if (normal != null && properties != null &&
                                String.Equals(Path.GetDirectoryName(color), Path.GetDirectoryName(normal), StringComparison.OrdinalIgnoreCase) &&
                                String.Equals(Path.GetDirectoryName(color), Path.GetDirectoryName(properties), StringComparison.OrdinalIgnoreCase)) {
                            maps = new[] {color, normal, properties};
                            for (int i = 0; i < maps.Length; i++) material.Sources[i] = TextureSource.ModelName;
                        }
                    }
                }
                for (int i = 0; i < maps.Length; i++) {
                    if (maps[i] != null) continue;
                    // First recover renamed maps without crossing to another texture family.
                    foreach (var reference in new[] { preferred[i], embedded[i] }) {
                        string stem = FileStem(reference);
                        if (stem == null) continue;
                        maps[i] = TrySet(catalog, mesh, asset?.Path, stem, i, String.Equals(stem,
                            Path.GetFileNameWithoutExtension(reference), StringComparison.OrdinalIgnoreCase), false);
                        if (maps[i] != null) break;
                    }
                    // An already resolved map provides both the expected stem and its real folder.
                    var related = maps.Where(path => path != null && FileStem(path) != null)
                        .GroupBy(path => Path.Combine(Path.GetDirectoryName(path), FileStem(path)), StringComparer.OrdinalIgnoreCase)
                        .Take(2).ToArray();
                    if (maps[i] == null && related.Length == 1 && (material.References[i] != null || i == 0)) {
                        string file = related[0].First();
                        maps[i] = TrySet(catalog, file, null, FileStem(file), i, false, true);
                    }
                    // Try the mesh's exact name only for single-material meshes, within its own folders.
                    if (maps[i] == null && singleSection && (i == 0 || material.References[i] != null) &&
                        (related.Length == 0 || FileStem(material.References[i]) == null)) {
                        string name = BlendSuffix.Replace(Path.GetFileNameWithoutExtension(mesh), "");
                        maps[i] = TrySet(catalog, mesh, asset?.Path, name, i, false, true);
                    }
                    if (maps[i] != null) material.Sources[i] = TextureSource.TextureSet;
                }
            }
            for (int i = 0; i < maps.Length; i++) {
                material.Automatic[i] = maps[i];
                material.SetMap(i, maps[i]);
            }
            return material;
        }

        static string Reference(string value) { return String.IsNullOrWhiteSpace(value) ? null : value; }
        static string TrySet(Catalog catalog, string mesh, string asset, string stem, int role, bool exactStem, bool local) {
            foreach (string suffix in exactStem ? new[] {""}.Concat(Suffixes[role]) : Suffixes[role]) {
                foreach (string extension in new[] {".dds", ".png", ".tif", ".tiff", ".jpg"}) {
                    string found = catalog.Texture(mesh, stem + suffix + extension, asset, local);
                    if (found != null) return found;
                }
            }
            return null;
        }
    }
}
