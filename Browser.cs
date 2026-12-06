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

using static CK3Browser.UiText;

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
        AppSettings settings;

        readonly Window window;
        readonly TreeView categories;
        readonly ListBox models;
        readonly TextBox search;
        readonly ComboBox lod, format, sourcePicker;
        readonly Button gameButton, exportButton, exportToButton, ddsButton, modsButton;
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
        bool busy, previewFailed;
        Point3D center, target;
        double radius, distance, yaw, pitch;
        Point previous;
        MouseButton? drag;

        T Control<T>(string name) where T : class { return (T)window.FindName(name); }

        public Browser() : this(AppSettings.Load(AppSettings.FilePath)) {}
        internal Browser(AppSettings settings) {
            this.settings = settings;
            Language = settings.Language;
            using (var xaml = ReleaseFiles.OpenVerified("Main.xaml", ReleaseHashes.Interface)) window = (Window)XamlReader.Load(xaml);
            using (var icon = File.OpenRead(ReleaseFiles.PathFor("AppIcon.ico")))
                window.Icon = BitmapFrame.Create(icon, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            categories = Control<TreeView>("Categories"); models = Control<ListBox>("Models"); search = Control<TextBox>("Search");
            lod = Control<ComboBox>("Lod"); format = Control<ComboBox>("Format");
            sourcePicker = Control<ComboBox>("Source"); modsButton = Control<Button>("ModsButton");
            gameButton = Control<Button>("GameButton"); exportButton = Control<Button>("ExportButton"); ddsButton = Control<Button>("DdsButton");
            exportToButton = Control<Button>("ExportToButton");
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
            exportToButton.Click += async (s, e) => await ExportSelected(chooseFolder: true);
            Control<Button>("SettingsButton").Click += (s,e) => EditSettings();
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
                if (error != null) status.Text = T("Не удалось открыть список модов · ", "Could not open the mod list · ") + error;
            };
            ApplyLanguage();
        }
        public void Run() { new Application().Run(window); }
        void EditSettings() {
            var dialog = new SettingsWindow(window, settings);
            if (!dialog.Show()) return;
            try {
                dialog.Result.Save(AppSettings.FilePath);
                settings = dialog.Result;
                ApplyLanguage();
            } catch (Exception error) { Report(error, true); }
        }
        void ApplyLanguage() {
            Language = settings.Language;
            var labels = window.Resources;
            labels["SourceTooltip"] = T("Игра или мод", "Game or mod");
            labels["ModsLabel"] = T("Моды…", "Mods…");
            labels["GameLabel"] = T("Папка игры", "Game folder");
            labels["DdsLabel"] = T("Конвертировать DDS…", "Convert DDS…");
            labels["SettingsLabel"] = T("Настройки…", "Settings…");
            labels["CategoriesLabel"] = T("Категории", "Categories");
            labels["SearchLabel"] = T("Поиск по имени и пути", "Search by name or path");
            labels["LodLabel"] = T("Уровень детализации", "Level of detail");
            labels["FormatLabel"] = T("Формат экспорта", "Export format");
            labels["ExportToLabel"] = T("Экспорт в другую папку…", "Export to another folder…");
            labels["ResetLabel"] = T("Сброс", "Reset");
            labels["FrontLabel"] = T("Спереди", "Front");
            labels["SideLabel"] = T("Сбоку", "Side");
            labels["TopLabel"] = T("Сверху", "Top");
            labels["ViewportHelp"] = T("ЛКМ — вращение    ПКМ — сдвиг    Колесо — масштаб",
                "Left drag to orbit    Right drag to pan    Scroll to zoom");
            if (sourcePicker.Items.Count > 0 && sourcePicker.Items[0] is SavedMod baseSource)
                baseSource.Name = T("Базовая CK3", "Base CK3");
            if (categories.Items.Count > 0 && categories.Items[0] is TreeViewItem all)
                all.Header = T("Все модели", "All models");
            foreach (var item in lod.Items.OfType<ComboBoxItem>())
                if (item.Tag is int value && value < 0) item.Content = T("Все LOD", "All LODs");
            RefreshSourceStatus();
            count.Text = T("Модели · ", "Models · ") + models.Items.Count.ToString("N0");
            if (model != null) Draw(false);
            else {
                stageText.Text = PreviewMessage(models.SelectedItem != null);
                materialPanel.Header = T("Материалы", "Materials");
                if (models.SelectedItem == null) {
                    title.Text = T("3D-просмотр", "3D preview");
                    stats.Text = T("Выберите модель в каталоге", "Select a model in the catalog");
                }
            }
            Buttons();
        }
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
            using (var folder = new Forms.FolderBrowserDialog { Description = T("Папка Crusader Kings III или game", "Crusader Kings III folder or its game subfolder"), ShowNewFolderButton = false }) {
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
            status.Text = T("Сканирование игры и модов…", "Scanning the game and mods…");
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
                sourcePicker.ItemsSource = new[] { new SavedMod { Name = T("Базовая CK3", "Base CK3") } }.Concat(saved).ToList();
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
            BuildCategories();
            RefreshSourceStatus();
        }
        void RefreshSourceStatus() {
            var source = sourcePicker.SelectedItem as SavedMod;
            path.Text = source?.Root ?? catalog?.Root ?? T("Выберите папку Crusader Kings III", "Choose the Crusader Kings III folder");
            path.ToolTip = path.Text;
            if (source == null || catalog == null) return;
            bool unavailable = source.Root != null && !catalog.Mods.Any(m => String.Equals(m.Root, source.Root, StringComparison.OrdinalIgnoreCase));
            status.Text = unavailable ? T("Папка мода недоступна", "Mod folder is unavailable")
                : entries.Count == 0 ? T("В выбранном источнике нет файлов .mesh", "No .mesh files in the selected source")
                : source.Name + " · " + entries.Count.ToString("N0") + T(" файлов .mesh", " .mesh files");
        }
        void BuildCategories() {
            categories.Items.Clear();
            var all = new TreeViewItem { Header = T("Все модели", "All models"), Tag = "" };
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
            count.Text = T("Модели · ", "Models · ") + results.Count.ToString("N0");
        }

        async Task ShowModel(CatalogRow row) {
            int version = ++modelVersion;
            previewFailed = false;
            model = null; body.Content = null; lod.ItemsSource = null; materialList.Children.Clear();
            materialPanel.Header = T("Материалы", "Materials");
            title.Text = row?.Name ?? T("3D-просмотр", "3D preview"); title.ToolTip = row?.Relative;
            stats.Text = row?.Folder ?? T("Выберите модель в каталоге", "Select a model in the catalog");
            stageText.Visibility = Visibility.Visible;
            stageText.Text = PreviewMessage(row != null);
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
                lod.ItemsSource = levels.Select(n => new ComboBoxItem { Tag = n, Content = n < 0 ? T("Все LOD", "All LODs") : "LOD " + n }).ToList();
                lod.SelectedIndex = 0;
                Buttons();
            } catch (Exception error) {
                if (version != modelVersion) return;
                previewFailed = true;
                stageText.Text = PreviewMessage(true);
                Report(error);
            }
        }
        string PreviewMessage(bool selected) {
            if (!selected) return T("Выберите модель", "Select a model");
            return previewFailed ? T("Не удалось открыть модель", "Could not open the model")
                : T("Загрузка геометрии и текстур…", "Loading geometry and textures…");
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
                AddMap(maps, T("Цвет", "Diffuse"), part, 0);
                AddMap(maps, T("Нормали", "Normals"), part, 1);
                AddMap(maps, T("Свойства", "Properties"), part, 2);
                line.Children.Add(maps);
                if (p.Diffuse != null && !textured && part.UV[0] != null)
                    line.Children.Add(new TextBlock { Text = T("Не удалось открыть ", "Could not open ") + Path.GetFileName(p.Diffuse), Foreground = Brushes.Goldenrod });
                materialList.Children.Add(line);
            }
            group.Freeze(); body.Content = group;
            materialPanel.Header = T("Материалы · ", "Materials · ") + parts.Count;
            stageText.Visibility = Visibility.Collapsed;
            stats.Text = parts.Sum(p => p.Triangles.Length / 3).ToString("N0") + T(" треугольников   /   ", " triangles   /   ") +
                parts.Count + T(" секций   /   ", " sections   /   ") + parts.Sum(p => p.Material.Missing.Length) + T(" отсутствующих карт", " missing maps");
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
                ? material.References[slot] == null ? T("Карта не задана", "No map assigned") : T("Не найдено: ", "Missing: ") + material.References[slot]
                : (overridden ? T("Выбрано вручную", "Manual override") : TextureMaps.Describe(material.Sources[slot])) + "\n" + file;
            var button = new Button {
                Content = label + " ▾", ToolTip = hint, Margin = new Thickness(0, 0, 5, 2),
                Foreground = file == null && material.References[slot] != null ? Brushes.Goldenrod : Brushes.Gainsboro
            };
            panel.Children.Add(button);
            Model owner = model;
            button.Click += (s, e) => {
                var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                if (file != null) {
                    var view = new MenuItem { Header = T("Открыть ", "Open ") + Path.GetFileName(file) };
                    view.Click += async (sender, args) => await OpenMap(file, slot != 0 || !material.Alpha);
                    menu.Items.Add(view);
                }
                var replace = new MenuItem { Header = T("Заменить файл…", "Replace file…"), IsEnabled = !busy };
                replace.Click += async (sender, args) => {
                    var picker = new OpenFileDialog {
                        Title = label + " · " + part.Name, InitialDirectory = Path.GetDirectoryName(file ?? owner.Path),
                        Filter = T("Текстуры|*.dds;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp", "Textures|*.dds;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp")
                    };
                    if (picker.ShowDialog(window) == true) await SetMap(owner, part, slot, picker.FileName);
                };
                menu.Items.Add(replace);
                if (overridden) {
                    var reset = new MenuItem { Header = T("Вернуть автоподбор", "Restore automatic selection"), IsEnabled = !busy };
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
                status.Text = replacement == null ? T("Восстановлен автоподбор", "Automatic texture selection restored") : T("Текстура сохранена · ", "Texture override saved · ") + Path.GetFileName(replacement);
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
        void Buttons() {
            string folder = settings.AvailableExportFolder;
            exportButton.Content = folder == null ? T("Экспорт…", "Export…") : T("Экспорт", "Export");
            exportButton.ToolTip = folder;
            exportButton.IsEnabled = model != null && !busy;
            exportToButton.IsEnabled = exportButton.IsEnabled;
            exportToButton.Visibility = folder == null ? Visibility.Collapsed : Visibility.Visible;
            ddsButton.IsEnabled = !busy;
        }
        async Task ExportSelected(bool chooseFolder = false) {
            Model asset = model;
            if (asset == null || busy) return;
            string type = ImageFormats.Normalize(format.SelectedItem.ToString());
            int level = Level;
            string directory = settings.AvailableExportFolder;
            if (chooseFolder || directory == null) {
                using (var folder = new Forms.FolderBrowserDialog {
                    Description = T("Выберите папку для экспорта ", "Choose a destination folder for ") + type.ToUpperInvariant()
                }) {
                    if (directory != null) folder.SelectedPath = directory;
                    if (folder.ShowDialog() != Forms.DialogResult.OK) return;
                    directory = folder.SelectedPath;
                }
            }
            busy = true; Buttons(); status.Text = T("Экспорт…", "Exporting…");
            try {
                var result = await Task.Run(() => Export.ToFolder(asset, level, directory, type));
                status.Text = T("Готово · ", "Done · ") + result.Item1;
                MessageBox.Show(window, result.Item1 + (result.Item2.Length > 0 ? "\n\n" + result.Item2 : ""),
                    T("Экспорт ", "Export ") + type.ToUpperInvariant(), MessageBoxButton.OK, MessageBoxImage.Information);
            } catch (Exception error) { Report(error, true); }
            finally { busy = false; Buttons(); }
        }
        async Task ConvertDds() {
            if (busy) return;
            var open = new OpenFileDialog { Filter = T("Текстуры DDS|*.dds", "DDS textures|*.dds"), Title = T("Выберите DDS", "Choose a DDS file") };
            if (open.ShowDialog(window) != true) return;
            var save = new SaveFileDialog { Filter = ImageFormats.SaveFilter, AddExtension = true,
                InitialDirectory = settings.AvailableExportFolder ?? "",
                FileName = Path.GetFileNameWithoutExtension(open.FileName), Title = T("Сохранить текстуру", "Save texture") };
            if (save.ShowDialog(window) != true) return;
            busy = true; Buttons(); status.Text = T("Конвертация DDS…", "Converting DDS…");
            try {
                string extension = ImageFormats.Normalize(Path.GetExtension(save.FileName));
                var image = await Task.Run(() => ImageData.Read(open.FileName).Encode(extension));
                File.WriteAllBytes(save.FileName, image);
                status.Text = extension.ToUpperInvariant() + T(" сохранён · ", " saved · ") + save.FileName;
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
                var settings = AppSettings.Load(AppSettings.FilePath);
                Language = settings.Language;
                if (args.Length == 0) { new Browser(settings).Run(); return 0; }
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
                if (args.Length == 0) MessageBox.Show(e.Message + T("\n\nРаспакуйте все файлы CK3MB в одну папку.", "\n\nExtract all CK3MB files to the same folder."),
                    "CK3 Model Browser", MessageBoxButton.OK, MessageBoxImage.Error);
                else File.WriteAllText(Path.Combine(Path.GetTempPath(), "ck3-browser-error.txt"), e.ToString());
                return 1;
            }
        }
    }
}
