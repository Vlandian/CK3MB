using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Forms = System.Windows.Forms;

namespace CK3Browser {
    internal sealed class CatalogRow {
        public readonly string Path;
        public string Relative { get; private set; }
        public string Name { get; private set; }
        public string Folder { get; private set; }
        public CatalogRow(string path, string relative) {
            Path = path; Relative = relative;
            Name = System.IO.Path.GetFileNameWithoutExtension(path);
            Folder = System.IO.Path.GetDirectoryName(relative);
        }
    }
    internal sealed class Browser {
        static readonly string Config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CK3ModelBrowser", "game.txt");
        static readonly string ModConfig = Path.Combine(Path.GetDirectoryName(Config), "mods.json");
        readonly TextureOverrides textureOverrides = new TextureOverrides(Path.Combine(Path.GetDirectoryName(Config), "textures.json"));

        readonly Window window;
        readonly TreeView categories;
        readonly ListBox models;
        readonly TextBox search;
        readonly ComboBox lod, format, sourcePicker;
        readonly Button gameButton, exportButton, ddsButton, modsButton;
        readonly TextBlock status, count, title, path, stats, stageText;
        readonly StackPanel materialList;
        readonly Expander materialPanel;
        readonly Grid stage;
        readonly Viewport3D viewport;
        readonly PerspectiveCamera camera = new PerspectiveCamera { FieldOfView = 43 };
        readonly ModelVisual3D body = new ModelVisual3D();
        Catalog catalog;
        List<SavedMod> mods = new List<SavedMod>();
        List<CatalogRow> entries = new List<CatalogRow>();
        Model model;
        Dictionary<string, BitmapSource> previewTextures;
        int scanVersion, modelVersion;
        bool busy;
        Point3D center, target;
        double radius, distance, yaw, pitch;
        Point previous;
        MouseButton? drag;

        T Control<T>(string name) where T : class { return (T)window.FindName(name); }

        public Browser() {
            using (var xaml = ReleaseFiles.OpenVerified("Main.xaml", ReleaseHashes.Interface)) window = (Window)XamlReader.Load(xaml);
            using (var icon = File.OpenRead(ReleaseFiles.PathFor("AppIcon.ico")))
                window.Icon = BitmapFrame.Create(icon, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            categories = Control<TreeView>("Categories"); models = Control<ListBox>("Models"); search = Control<TextBox>("Search");
            lod = Control<ComboBox>("Lod"); format = Control<ComboBox>("Format");
            sourcePicker = Control<ComboBox>("Source"); modsButton = Control<Button>("ModsButton");
            gameButton = Control<Button>("GameButton"); exportButton = Control<Button>("ExportButton"); ddsButton = Control<Button>("DdsButton");
            status = Control<TextBlock>("Status"); count = Control<TextBlock>("Count"); title = Control<TextBlock>("ModelTitle");
            path = Control<TextBlock>("GamePath"); stats = Control<TextBlock>("ModelStats"); stageText = Control<TextBlock>("StageText");
            materialList = Control<StackPanel>("MaterialList"); materialPanel = Control<Expander>("MaterialPanel");
            stage = Control<Grid>("Stage"); viewport = Control<Viewport3D>("Viewport");
            format.ItemsSource = new[] {"GLB", "FBX", "OBJ", "PLY"}
                .Concat(ImageFormats.Extensions.Select(ext => ext == "jpg" ? "JPEG" : ext.ToUpperInvariant())).ToArray();
            format.SelectedIndex = 0;
            viewport.Camera = camera;
            var lights = new Model3DGroup();
            lights.Children.Add(new AmbientLight(Color.FromRgb(136, 136, 136)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(200, 200, 191), new Vector3D(-1, -1, -2)));
            lights.Children.Add(new DirectionalLight(Color.FromRgb(94, 112, 126), new Vector3D(1, 0.5, 1)));
            viewport.Children.Add(new ModelVisual3D { Content = lights }); viewport.Children.Add(body);
            gameButton.Click += (s, e) => PickGame();
            modsButton.Click += async (s, e) => await ManageMods();
            sourcePicker.SelectionChanged += (s, e) => ShowSource();
            ddsButton.Click += async (s, e) => await ConvertDds();
            exportButton.Click += async (s, e) => await ExportSelected();
            categories.SelectedItemChanged += (s, e) => Filter();
            search.TextChanged += (s, e) => Filter();
            models.SelectionChanged += async (s, e) => await ShowModel(models.SelectedItem as CatalogRow);
            lod.SelectionChanged += (s, e) => Draw(true);
            Control<Button>("Fit").Click += (s, e) => SetView(0.6, 0.28);
            Control<Button>("Front").Click += (s, e) => SetView(0, 0);
            Control<Button>("Side").Click += (s, e) => SetView(Math.PI / 2, 0);
            Control<Button>("Top").Click += (s, e) => SetView(0, Math.PI / 2 - 0.001);
            stage.MouseDown += (s, e) => {
                if (model == null || e.ChangedButton == MouseButton.Middle) return;
                previous = e.GetPosition(stage); drag = e.ChangedButton; stage.CaptureMouse();
            };
            stage.MouseUp += (s, e) => { drag = null; stage.ReleaseMouseCapture(); };
            stage.LostMouseCapture += (s, e) => drag = null;
            stage.MouseMove += (s, e) => {
                if (model == null || drag == null) return;
                Point p = e.GetPosition(stage); Vector delta = p - previous; previous = p;
                if (drag == MouseButton.Left) {
                    yaw -= delta.X * 0.009;
                    pitch = Math.Max(-1.569, Math.Min(1.569, pitch + delta.Y * 0.009));
                } else {
                    Vector3D forward = camera.LookDirection; forward.Normalize();
                    Vector3D right = Vector3D.CrossProduct(forward, camera.UpDirection); right.Normalize();
                    Vector3D up = Vector3D.CrossProduct(right, forward);
                    double scale = distance / Math.Max(50, stage.ActualHeight);
                    target += (-delta.X * right + delta.Y * up) * scale;
                }
                UpdateCamera();
            };
            stage.MouseWheel += (s, e) => {
                if (model == null) return;
                distance = Math.Max(radius * 0.04, Math.Min(radius * 130, distance * Math.Pow(0.84, e.Delta / 120.0)));
                UpdateCamera();
            };
            window.Loaded += async (s, e) => {
                string error = null;
                try { if (File.Exists(ModConfig)) mods = ModList.Read(ModConfig); }
                catch (Exception ex) { error = ex.Message; }
                await OpenGame(FindGame());
                if (error != null) status.Text = "Не удалось открыть список модов · " + error;
            };
            Buttons();
        }
        public void Run() { new Application().Run(window); }
        static string FindGame() {
            try {
                if (File.Exists(Config)) {
                    string saved = File.ReadAllText(Config).Trim();
                    if (Directory.Exists(saved)) return saved;
                }
            } catch (IOException) { }
            var libraries = new List<string>();
            foreach (var key in new[] {@"HKEY_CURRENT_USER\Software\Valve\Steam", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam"}) {
                var root = Registry.GetValue(key, "SteamPath", null) as string ?? Registry.GetValue(key, "InstallPath", null) as string;
                if (!String.IsNullOrEmpty(root)) libraries.Add(root);
            }
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed)) {
                libraries.Add(Path.Combine(drive.Name, "Steam"));
                libraries.Add(Path.Combine(drive.Name, "SteamLibrary"));
                libraries.Add(Path.Combine(drive.Name, "Program Files (x86)", "Steam"));
            }
            foreach (var library in libraries.ToArray()) {
                string path = Path.Combine(library, "steamapps", "libraryfolders.vdf");
                try {
                    if (File.Exists(path)) foreach (Match match in Regex.Matches(File.ReadAllText(path), @"""path""\s*""([^""]+)"""))
                        libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));
                } catch (IOException) { }
            }
            return libraries.Select(lib => Path.Combine(lib, "steamapps", "common", "Crusader Kings III", "game"))
                .FirstOrDefault(dir => Directory.Exists(Path.Combine(dir, "gfx")));
        }
        async void PickGame() {
            using (var folder = new Forms.FolderBrowserDialog { Description = "Папка Crusader Kings III или game", ShowNewFolderButton = false }) {
                if (catalog != null) folder.SelectedPath = catalog.Root;
                if (folder.ShowDialog() == Forms.DialogResult.OK) await OpenGame(folder.SelectedPath);
            }
        }
        async Task ManageMods() {
            var manager = new ModLibraryWindow(window, catalog?.Root, mods);
            if (!manager.Show()) return;
            try {
                ModList.Save(ModConfig, manager.Mods);
                mods = manager.Mods.ToList();
                await OpenGame(catalog?.Root, manager.SelectedRoot);
            } catch (Exception error) { Report(error, true); }
        }
        async Task OpenGame(string folder, string selectedMod = null) {
            int version = ++scanVersion;
            string preferred = selectedMod ?? (sourcePicker.SelectedItem as SavedMod)?.Root;
            var saved = mods.ToArray();
            status.Text = "Сканирование игры и модов…";
            modsButton.IsEnabled = false;
            gameButton.IsEnabled = false;
            try {
                var found = await Task.Run(() => {
                    var available = new List<LibraryMod>();
                    foreach (var entry in saved) {
                        if (!Directory.Exists(entry.Root)) continue;
                        try {
                            var mod = LibraryMod.FromPath(entry.Root, folder);
                            if (!String.Equals(folder, mod.Root, StringComparison.OrdinalIgnoreCase)) available.Add(mod);
                        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { }
                    }
                    return new Catalog(folder, available);
                });
                if (version != scanVersion) return;
                catalog = found;
                sourcePicker.ItemsSource = new[] { new SavedMod { Name = "Базовая CK3" } }.Concat(saved).ToList();
                sourcePicker.SelectedItem = ((List<SavedMod>)sourcePicker.ItemsSource).FirstOrDefault(m =>
                    String.Equals(m.Root, preferred, StringComparison.OrdinalIgnoreCase));
                if (sourcePicker.SelectedIndex < 0) sourcePicker.SelectedIndex = 0;
                try {
                    if (found.Root != null) {
                        Directory.CreateDirectory(Path.GetDirectoryName(Config));
                        File.WriteAllText(Config, found.Root);
                    }
                } catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            } catch (Exception error) {
                if (version == scanVersion) Report(error);
            } finally {
                if (version == scanVersion) { modsButton.IsEnabled = true; gameButton.IsEnabled = true; }
            }
        }
        void ShowSource() {
            var source = sourcePicker.SelectedItem as SavedMod;
            if (catalog == null || source == null) return;
            var mod = catalog.Mods.FirstOrDefault(m => String.Equals(m.Root, source.Root, StringComparison.OrdinalIgnoreCase));
            bool unavailable = source.Root != null && mod == null;
            entries = unavailable ? new List<CatalogRow>() :
                catalog.VisibleFiles(mod).Select(f => new CatalogRow(f, catalog.Relative(f))).ToList();
            path.Text = source.Root ?? catalog.Root ?? "Выберите папку Crusader Kings III";
            path.ToolTip = path.Text;
            BuildCategories();
            status.Text = unavailable ? "Папка мода недоступна"
                : entries.Count == 0 ? "В выбранном источнике нет файлов .mesh"
                : source.Name + " · " + entries.Count.ToString("N0") + " файлов .mesh";
        }
        void BuildCategories() {
            categories.Items.Clear();
            var all = new TreeViewItem { Header = "Все модели", Tag = "" };
            categories.Items.Add(all);
            var branches = new Dictionary<string, TreeViewItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in entries) {
                string[] dirs = row.Folder.Split(Path.DirectorySeparatorChar);
                int start = dirs.Length > 2 && dirs[0] == "gfx" && dirs[1] == "models" ? 2 : 0;
                ItemsControl parent = categories;
                string prefix = start == 2 ? @"gfx\models\" : "";
                for (int i = start; i < Math.Min(start + 3, dirs.Length); i++) {
                    prefix += dirs[i] + Path.DirectorySeparatorChar;
                    TreeViewItem node;
                    if (!branches.TryGetValue(prefix, out node)) {
                        node = new TreeViewItem { Header = dirs[i], Tag = prefix, ToolTip = prefix };
                        parent.Items.Add(node); branches.Add(prefix, node);
                    }
                    parent = node;
                }
            }
            all.IsSelected = true;
            Filter();
        }
        void Filter() {
            string prefix = (categories.SelectedItem as TreeViewItem)?.Tag as string ?? "";
            string term = search.Text.Trim();
            var results = entries.Where(e => e.Relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                e.Relative.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            models.ItemsSource = results;
            count.Text = "Модели · " + results.Count.ToString("N0");
        }

        async Task ShowModel(CatalogRow row) {
            int version = ++modelVersion;
            model = null; body.Content = null; lod.ItemsSource = null; materialList.Children.Clear();
            materialPanel.Header = "Материалы";
            title.Text = row?.Name ?? "3D-просмотр"; title.ToolTip = row?.Relative;
            stats.Text = row?.Folder ?? "Выберите модель в каталоге";
            stageText.Visibility = Visibility.Visible;
            stageText.Text = row == null ? "Выберите модель" : "Загрузка геометрии и текстур…";
            Buttons();
            if (row == null) return;
            var source = catalog;
            var overrides = textureOverrides.Snapshot();
            try {
                var result = await Task.Run(() => {
                    var asset = Model.Read(source, row.Path);
                    TextureOverrides.Apply(asset, overrides);
                    var images = new Dictionary<string, BitmapSource>();
                    foreach (var p in asset.Parts) {
                        string file = p.Material.Diffuse;
                        if (file == null) continue;
                        string key = file + p.Material.Alpha;
                        if (images.ContainsKey(key)) continue;
                        try { images.Add(key, ImageData.Read(file).Bitmap(!p.Material.Alpha)); }
                        catch (Exception e) when (e is IOException || e is NotSupportedException || e is FormatException) { images[key] = null; }
                    }
                    return Tuple.Create(asset, images);
                });
                if (version != modelVersion) return;
                model = result.Item1; previewTextures = result.Item2;
                var levels = model.Parts.Where(p => p.Lod >= 0).Select(p => p.Lod).Distinct().OrderBy(n => n).ToList();
                levels.Add(-1);
                lod.ItemsSource = levels.Select(n => new ComboBoxItem { Tag = n, Content = n < 0 ? "Все LOD" : "LOD " + n }).ToList();
                lod.SelectedIndex = 0;
                Buttons();
            } catch (Exception error) {
                if (version != modelVersion) return;
                stageText.Text = "Не удалось открыть модель";
                Report(error);
            }
        }
        int Level { get { return (lod.SelectedItem as ComboBoxItem)?.Tag is int n ? n : -1; } }

        internal static MeshGeometry3D Geometry(ModelPart part) {
            var geo = new MeshGeometry3D { TriangleIndices = new Int32Collection(part.Triangles) };
            for (int i = 0; i < part.Positions.Length; i += 3) {
                geo.Positions.Add(new Point3D(part.Positions[i], part.Positions[i+1], part.Positions[i+2]));
                if (part.Normals != null) geo.Normals.Add(new Vector3D(part.Normals[i], part.Normals[i+1], part.Normals[i+2]));
            }
            if (part.UV[0] != null) for (int i = 0; i < part.UV[0].Length; i += 2)
                geo.TextureCoordinates.Add(new Point(part.UV[0][i], part.UV[0][i+1]));
            geo.Freeze();
            return geo;
        }
        void Draw(bool reset) {
            if (model == null || lod.SelectedItem == null) return;
            var group = new Model3DGroup();
            var parts = model.AtLod(Level).ToList();
            materialList.Children.Clear();
            foreach (var part in parts) {
                var p = part.Material;
                BitmapSource texture;
                bool textured = p.Diffuse != null && previewTextures.TryGetValue(p.Diffuse + p.Alpha, out texture) && texture != null && part.UV[0] != null;
                Brush color = textured ? (Brush)new ImageBrush(previewTextures[p.Diffuse + p.Alpha]) {
                    TileMode = TileMode.Tile, Stretch = Stretch.Fill,
                    ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1)
                } : new SolidColorBrush(Color.FromRgb(171, 181, 172));
                var material = new MaterialGroup();
                material.Children.Add(new DiffuseMaterial(color));
                if (!p.Alpha) material.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(38, 38, 38)), 26));
                group.Children.Add(new GeometryModel3D(Geometry(part), material) { BackMaterial = material });
                var line = new StackPanel { Margin = new Thickness(0, 1, 0, 8) };
                line.Children.Add(new TextBlock { Text = part.Name + " / " + p.Shader, Foreground = Brushes.Gainsboro });
                var maps = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
                AddMap(maps, "Цвет", part, 0);
                AddMap(maps, "Нормали", part, 1);
                AddMap(maps, "Свойства", part, 2);
                line.Children.Add(maps);
                if (p.Diffuse != null && !textured && part.UV[0] != null)
                    line.Children.Add(new TextBlock { Text = "Не удалось открыть " + Path.GetFileName(p.Diffuse), Foreground = Brushes.Goldenrod });
                materialList.Children.Add(line);
            }
            group.Freeze(); body.Content = group;
            materialPanel.Header = "Материалы · " + parts.Count;
            stageText.Visibility = Visibility.Collapsed;
            stats.Text = parts.Sum(p => p.Triangles.Length / 3).ToString("N0") + " треугольников   /   " +
                parts.Count + " секций   /   " + parts.Sum(p => p.Material.Missing.Length) + " отсутствующих карт";
            if (reset && !group.Bounds.IsEmpty) {
                var box = group.Bounds;
                center = new Point3D(box.X + box.SizeX/2, box.Y + box.SizeY/2, box.Z + box.SizeZ/2);
                radius = Math.Max(1e-5, new Vector3D(box.SizeX, box.SizeY, box.SizeZ).Length / 2);
                SetView(0.6, 0.28);
            }
        }
        void AddMap(WrapPanel panel, string label, ModelPart part, int slot) {
            var material = part.Material;
            string file = material.GetMap(slot);
            bool overridden = !String.Equals(file, material.Automatic[slot], StringComparison.OrdinalIgnoreCase);
            string hint = file == null
                ? material.References[slot] == null ? "Карта не задана" : "Не найдено: " + material.References[slot]
                : (overridden ? "Выбрано вручную" : material.Sources[slot]) + "\n" + file;
            var button = new Button {
                Content = label + " ▾", ToolTip = hint, Margin = new Thickness(0, 0, 5, 2),
                Foreground = file == null && material.References[slot] != null ? Brushes.Goldenrod : Brushes.Gainsboro
            };
            panel.Children.Add(button);
            Model owner = model;
            button.Click += (s, e) => {
                var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                if (file != null) {
                    var view = new MenuItem { Header = "Открыть " + Path.GetFileName(file) };
                    view.Click += async (sender, args) => await OpenMap(file, slot != 0 || !material.Alpha);
                    menu.Items.Add(view);
                }
                var replace = new MenuItem { Header = "Заменить файл…", IsEnabled = !busy };
                replace.Click += async (sender, args) => {
                    var picker = new OpenFileDialog {
                        Title = label + " · " + part.Name, InitialDirectory = Path.GetDirectoryName(file ?? owner.Path),
                        Filter = "Текстуры|*.dds;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp"
                    };
                    if (picker.ShowDialog(window) == true) await SetMap(owner, part, slot, picker.FileName);
                };
                menu.Items.Add(replace);
                if (overridden) {
                    var reset = new MenuItem { Header = "Вернуть автоподбор", IsEnabled = !busy };
                    reset.Click += async (sender, args) => await SetMap(owner, part, slot, null);
                    menu.Items.Add(reset);
                }
                menu.IsOpen = true;
            };
        }
        async Task SetMap(Model owner, ModelPart part, int slot, string replacement) {
            if (model != owner || busy) return;
            busy = true; Buttons();
            try {
                string file = replacement ?? part.Material.Automatic[slot];
                BitmapSource bitmap = null;
                if (file != null && (replacement != null || slot == 0)) {
                    try { bitmap = await Task.Run(() => ImageData.Read(file).Bitmap(!part.Material.Alpha)); }
                    catch (Exception) when (replacement == null) { }
                }
                textureOverrides.Save(owner.Path, part, slot, replacement);
                part.Material.SetMap(slot, file);
                if (model != owner) return;
                if (slot == 0 && file != null) previewTextures[file + part.Material.Alpha] = bitmap;
                Draw(false);
                status.Text = replacement == null ? "Восстановлен автоподбор" : "Текстура сохранена · " + Path.GetFileName(replacement);
            } catch (Exception error) { Report(error, true); }
            finally { busy = false; Buttons(); }
        }
        async Task OpenMap(string file, bool opaque) {
            try {
                var bitmap = await Task.Run(() => ImageData.Read(file).Bitmap(opaque));
                var image = new Image { Source = bitmap, Stretch = Stretch.Uniform, Margin = new Thickness(10) };
                new Window { Owner = window, Title = Path.GetFileName(file) + " · " + bitmap.PixelWidth + " × " + bitmap.PixelHeight,
                    Content = image, Background = new SolidColorBrush(Color.FromRgb(19, 23, 25)), Width = 690, Height = 690,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner }.Show();
            } catch (Exception error) { Report(error, true); }
        }
        void SetView(double angle, double elevation) {
            if (model == null) return;
            yaw = angle; pitch = elevation; target = center;
            distance = radius * Math.Max(2.9, 2.7 * stage.ActualWidth / Math.Max(100, stage.ActualHeight));
            UpdateCamera();
        }
        void UpdateCamera() {
            var vector = new Vector3D(Math.Sin(yaw)*Math.Cos(pitch), Math.Sin(pitch), Math.Cos(yaw)*Math.Cos(pitch));
            camera.Position = target + vector * distance; camera.LookDirection = -vector;
            camera.UpDirection = new Vector3D(0, 1, 0);
            camera.NearPlaneDistance = Math.Max(0.0000001, radius * 0.001);
            camera.FarPlaneDistance = distance + radius * 150;
        }
        void Buttons() { exportButton.IsEnabled = model != null && !busy; ddsButton.IsEnabled = !busy; }
        async Task ExportSelected() {
            Model asset = model;
            if (asset == null || busy) return;
            string type = ImageFormats.Normalize(format.SelectedItem.ToString());
            int level = Level;
            using (var folder = new Forms.FolderBrowserDialog { Description = "Выберите папку для экспорта " + type.ToUpperInvariant() }) {
                if (folder.ShowDialog() != Forms.DialogResult.OK) return;
                string baseName = Path.GetFileNameWithoutExtension(asset.Path) + "_" + type;
                busy = true; Buttons(); status.Text = "Экспорт…";
                try {
                    string directory = folder.SelectedPath;
                    var result = await Task.Run(() => {
                        string staging = Path.Combine(directory, ".ck3-export-" + Guid.NewGuid().ToString("N"));
                        try {
                            string warnings = Export.Run(asset, level, staging, type);
                            string destination = Path.Combine(directory, baseName);
                            for (int i = 2; Directory.Exists(destination) || File.Exists(destination); i++)
                                destination = Path.Combine(directory, baseName + "_" + i);
                            Directory.Move(staging, destination);
                            return Tuple.Create(destination, warnings);
                        } finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
                    });
                    status.Text = "Готово · " + result.Item1;
                    MessageBox.Show(window, result.Item1 + (result.Item2.Length > 0 ? "\n\n" + result.Item2 : ""),
                        "Экспорт " + type.ToUpperInvariant(), MessageBoxButton.OK, MessageBoxImage.Information);
                } catch (Exception error) { Report(error, true); }
                finally { busy = false; Buttons(); }
            }
        }
        async Task ConvertDds() {
            if (busy) return;
            var open = new OpenFileDialog { Filter = "Текстуры DDS|*.dds", Title = "Выберите DDS" };
            if (open.ShowDialog(window) != true) return;
            var save = new SaveFileDialog { Filter = ImageFormats.SaveFilter, AddExtension = true,
                FileName = Path.GetFileNameWithoutExtension(open.FileName), Title = "Сохранить текстуру" };
            if (save.ShowDialog(window) != true) return;
            busy = true; Buttons(); status.Text = "Конвертация DDS…";
            try {
                string extension = ImageFormats.Normalize(Path.GetExtension(save.FileName));
                var image = await Task.Run(() => ImageData.Read(open.FileName).Encode(extension));
                File.WriteAllBytes(save.FileName, image);
                status.Text = extension.ToUpperInvariant() + " сохранён · " + save.FileName;
            } catch (Exception error) { Report(error, true); }
            finally { busy = false; Buttons(); }
        }

        void Report(Exception error, bool dialog = false) {
            status.Text = error.Message;
            status.ToolTip = error.Message;
            if (dialog) MessageBox.Show(window, error.Message, "CK3 Model Browser", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
    internal static class Program {
        [STAThread] static int Main(string[] args) {
            try {
                if (args.Length == 0) { new Browser().Run(); return 0; }
                if (args[0] == "--dds" && args.Length == 3) {
                    File.WriteAllBytes(args[2], ImageData.Read(args[1]).Encode(Path.GetExtension(args[2]))); return 0;
                }
                if (args[0] == "--export" && args.Length == 5) {
                    var catalog = new Catalog(args[1]);
                    var model = Model.Read(catalog, args[2]);
                    foreach (var part in model.Parts) Browser.Geometry(part);
                    File.WriteAllText(Path.Combine(args[3], "result.txt"), Export.Run(model, -1, args[3], args[4]));
                    return 0;
                }
                return 2;
            } catch (Exception e) {
                if (args.Length == 0) MessageBox.Show(e.Message + "\n\nРаспакуйте все файлы CK3MB в одну папку.",
                    "CK3 Model Browser", MessageBoxButton.OK, MessageBoxImage.Error);
                else File.WriteAllText(Path.Combine(Path.GetTempPath(), "ck3-browser-error.txt"), e.ToString());
                return 1;
            }
        }
    }
}
