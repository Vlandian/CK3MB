using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

using static CK3Browser.UiText;

namespace CK3Browser {
    internal sealed class LibraryMod {
        public string Name { get; private set; }
        public string Root { get; private set; }
        public string[] Dependencies { get; private set; }
        public override string ToString() { return Name; }
        public static LibraryMod FromPath(string selection, string game = null) {
            string fullPath = Path.GetFullPath(selection);
            List<AssetEntry> launcher = null;
            if (File.Exists(fullPath)) {
                if (!String.Equals(Path.GetExtension(fullPath), ".mod", StringComparison.OrdinalIgnoreCase))
                    throw new IOException(T("Выберите папку мода или файл .mod.", "Choose a mod folder or a .mod file."));
                launcher = Descriptor(fullPath);
                string path = AssetEntry.Field(launcher, "path");
                if (!String.IsNullOrWhiteSpace(path)) {
                    string folder = Path.GetDirectoryName(fullPath);
                    var candidates = new[] { Path.Combine(folder, path), Path.Combine(Path.GetDirectoryName(folder) ?? folder, path) };
                    fullPath = candidates.FirstOrDefault(Directory.Exists);
                } else if (String.Equals(Path.GetFileName(fullPath), "descriptor.mod", StringComparison.OrdinalIgnoreCase)) {
                    fullPath = Path.GetDirectoryName(fullPath);
                } else {
                    if (AssetEntry.Field(launcher, "archive") != null)
                        throw new IOException(T("Этот мод хранится в архиве. Распакуйте его и добавьте папку с descriptor.mod или gfx.", "This mod is archived. Extract it and add the folder containing descriptor.mod or gfx."));
                    string workshop = Workshop(game);
                    long id;
                    fullPath = Int64.TryParse(AssetEntry.Field(launcher, "remote_file_id"), out id) && id > 0 && workshop != null
                        ? Path.Combine(workshop, id.ToString()) : null;
                }
            }
            if (fullPath == null || !Directory.Exists(fullPath))
                throw new DirectoryNotFoundException(T("Папка мода не найдена: ", "Mod folder not found: ") + selection);
            fullPath = Path.GetFullPath(fullPath).TrimEnd(Path.DirectorySeparatorChar);
            string file = Path.Combine(fullPath, "descriptor.mod");
            var descriptor = File.Exists(file) ? Descriptor(file) : launcher;
            if (!Directory.Exists(Path.Combine(fullPath, "gfx")) && descriptor == null)
                throw new IOException(T("Выберите папку одного мода с descriptor.mod или gfx.", "Choose a single mod folder with descriptor.mod or gfx."));
            string name = descriptor == null ? null : AssetEntry.Field(descriptor, "name");
            var dependencies = descriptor?.LastOrDefault(e => e.Name == "dependencies")?.Entries;
            return new LibraryMod {
                Root = fullPath, Name = String.IsNullOrWhiteSpace(name) ? Path.GetFileName(fullPath) : name,
                Dependencies = dependencies?.Where(e => e.Name == "" && !String.IsNullOrWhiteSpace(e.Value))
                    .Select(e => e.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? new string[0]
            };
        }
        static List<AssetEntry> Descriptor(string path) { return AssetEntry.Parse(File.ReadAllText(path)); }

        public static string Workshop(string game) {
            if (String.IsNullOrWhiteSpace(game)) return null;
            for (string dir = game; dir != null; dir = Path.GetDirectoryName(dir)) {
                if (!String.Equals(Path.GetFileName(dir), "steamapps", StringComparison.OrdinalIgnoreCase)) continue;
                string path = Path.Combine(dir, "workshop", "content", "1158310");
                if (Directory.Exists(path)) return path;
            }
            return null;
        }
    }

    internal sealed class SavedMod : INotifyPropertyChanged {
        string name;
        public string Name {
            get { return name; }
            set {
                if (name == value) return;
                name = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;
        public string Root { get; set; }
        public override string ToString() { return Name; }
    }

    internal static class ModList {
        public static List<SavedMod> Read(string file) {
            var rows = new JavaScriptSerializer().Deserialize<List<SavedMod>>(File.ReadAllText(file));
            if (rows == null || rows.Any(m => m == null || String.IsNullOrWhiteSpace(m.Root) || !Path.IsPathRooted(m.Root)))
                throw new InvalidDataException(T("Ожидается сохранённый список модов CK3 Model Browser.", "Choose a mod list saved by CK3 Model Browser."));
            return rows.GroupBy(m => Path.GetFullPath(m.Root).TrimEnd(Path.DirectorySeparatorChar), StringComparer.OrdinalIgnoreCase)
                .Select(group => new SavedMod { Root = group.Key, Name = String.IsNullOrWhiteSpace(group.First().Name)
                    ? Path.GetFileName(group.Key) : group.First().Name }).ToList();
        }
        public static void Save(string file, IEnumerable<SavedMod> mods) {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string staging = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(staging, new JavaScriptSerializer().Serialize(mods.ToList()));
                if (File.Exists(file)) File.Replace(staging, file, null);
                else File.Move(staging, file);
            } finally {
                if (File.Exists(staging)) File.Delete(staging);
            }
        }
    }
}
