using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace CK3Browser {
    internal sealed class ModLibraryWindow {
        readonly Window dialog;
        readonly string game;
        readonly List<SavedMod> mods;
        readonly ListBox list;
        readonly TextBlock details;
        public IReadOnlyList<SavedMod> Mods { get { return mods; } }
        public string SelectedRoot { get { return (list.SelectedItem as SavedMod)?.Root; } }
        public ModLibraryWindow(Window owner, string game, IEnumerable<SavedMod> entries) {
            this.game = game;
            mods = entries.ToList();
            dialog = new Window {
                Title = "Библиотека модов CK3", Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = 765, Height = 510, MinWidth = 630, MinHeight = 410, Background = owner.Background,
                Foreground = owner.Foreground, FontFamily = owner.FontFamily, FontSize = owner.FontSize
            };
            var layout = new DockPanel { Margin = new Thickness(20) };
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,0,0,12) };
            DockPanel.SetDock(top, Dock.Top);
            layout.Children.Add(top);
            top.Children.Add(Button("Установленные…", Discover));
            top.Children.Add(Button("Добавить папку…", PickFolder));
            top.Children.Add(Button("Добавить .mod…", PickDescriptor));
            var bottom = new StackPanel();
            DockPanel.SetDock(bottom, Dock.Bottom);
            layout.Children.Add(bottom);
            details = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,8), Foreground = Brushes.LightGray };
            bottom.Children.Add(details);
            var actions = new DockPanel { LastChildFill = false };
            bottom.Children.Add(actions);
            var save = Button("Сохранить", () => dialog.DialogResult = true);
            save.IsDefault = true;
            save.Background = new SolidColorBrush(Color.FromRgb(188,231,158));
            save.Foreground = new SolidColorBrush(Color.FromRgb(28,43,32));
            DockPanel.SetDock(save, Dock.Right); actions.Children.Add(save);
            var cancel = Button("Отмена", () => dialog.DialogResult = false);
            cancel.IsCancel = true;
            DockPanel.SetDock(cancel, Dock.Right); actions.Children.Add(cancel);
            actions.Children.Add(Button("Импорт списка…", Import));
            actions.Children.Add(Button("Экспорт списка…", Export));
            var remove = Button("Убрать", () => {
                var index = list.SelectedIndex;
                if (index < 0) return;
                mods.RemoveAt(index);
                Refresh(null);
                list.SelectedIndex = Math.Min(index, mods.Count - 1);
            });
            actions.Children.Add(remove);
            list = new ListBox {
                Background = new SolidColorBrush(Color.FromRgb(29,37,39)), BorderThickness = new Thickness(0),
                Foreground = owner.Foreground, ItemContainerStyle = owner.TryFindResource(typeof(ListBoxItem)) as Style
            };
            layout.Children.Add(list);
            list.SelectionChanged += (s,e) => {
                var item = list.SelectedItem as SavedMod;
                remove.IsEnabled = item != null;
                details.Text = item == null ? "Добавьте установленный мод, папку или файл .mod."
                    : (Directory.Exists(item.Root) ? item.Root : "Папка недоступна · " + item.Root);
            };
            dialog.Content = layout;
            Refresh(null);
            remove.IsEnabled = list.SelectedItem != null;
        }
        Button Button(string label, Action act) {
            var button = new Button { Content = label, Margin = new Thickness(0,0,7,0),
                Style = dialog.Owner.TryFindResource(typeof(Button)) as Style };
            button.Click += (s,e) => {
                try { act(); }
                catch (Exception ex) {
                    MessageBox.Show(dialog, ex.Message, "Моды CK3", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };
            return button;
        }
        public bool Show() { return dialog.ShowDialog() == true; }
        void Refresh(string select) {
            list.ItemsSource = mods.ToArray();
            list.SelectedItem = mods.FirstOrDefault(m => String.Equals(m.Root, select, StringComparison.OrdinalIgnoreCase)) ?? mods.FirstOrDefault();
            if (mods.Count == 0) details.Text = "Добавьте установленный мод, папку или файл .mod.";
        }
        void Add(LibraryMod mod) {
            if (mods.All(m => !String.Equals(m.Root, mod.Root, StringComparison.OrdinalIgnoreCase)))
                mods.Add(new SavedMod { Root = mod.Root, Name = mod.Name });
        }
        void PickFolder() {
            using (var folder = new Forms.FolderBrowserDialog { Description = "Выберите папку одного мода CK3", ShowNewFolderButton = false }) {
                folder.SelectedPath = LibraryMod.Workshop(game) ?? "";
                if (folder.ShowDialog() != Forms.DialogResult.OK) return;
                var mod = LibraryMod.FromPath(folder.SelectedPath, game);
                Add(mod);
                Refresh(mod.Root);
            }
        }
        static string LocalMods { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Paradox Interactive", "Crusader Kings III", "mod"); } }
        void PickDescriptor() {
            var pick = new OpenFileDialog { Title = "Подключить моды CK3", Filter = "Описание мода CK3|*.mod",
                Multiselect = true, InitialDirectory = LocalMods };
            if (pick.ShowDialog(dialog) != true) return;
            var errors = new List<string>();
            string last = null;
            foreach (string file in pick.FileNames) {
                try { var mod = LibraryMod.FromPath(file, game); Add(mod); last = mod.Root; }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException) {
                    errors.Add(Path.GetFileName(file) + " · " + error.Message);
                }
            }
            Refresh(last);
            if (errors.Count > 0) MessageBox.Show(dialog, String.Join("\n", errors), "Описание модов CK3", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        void Discover() {
            string workshop = LibraryMod.Workshop(game);
            var paths = new List<string>();
            if (workshop != null) paths.AddRange(Directory.EnumerateDirectories(workshop));
            if (Directory.Exists(LocalMods)) {
                paths.AddRange(Directory.EnumerateDirectories(LocalMods));
                paths.AddRange(Directory.EnumerateFiles(LocalMods, "*.mod"));
            }
            var installed = new List<LibraryMod>();
            foreach (string path in paths) {
                try {
                    var mod = LibraryMod.FromPath(path, game);
                    if (installed.All(m => !String.Equals(m.Root, mod.Root, StringComparison.OrdinalIgnoreCase)) &&
                            mods.All(m => !String.Equals(m.Root, mod.Root, StringComparison.OrdinalIgnoreCase))) installed.Add(mod);
                } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
            }
            if (installed.Count == 0) {
                MessageBox.Show(dialog, "Новые распакованные моды не найдены. Можно указать папку или .mod.",
                    "Установленные моды", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var pick = new Window { Owner = dialog, Title = "Установленные моды", Width = 560, Height = 420,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = dialog.Background, Foreground = dialog.Foreground };
            var group = new DockPanel { Margin = new Thickness(15) };
            pick.Content = group;
            var items = new ListBox { ItemsSource = installed.OrderBy(m => m.Name).ToArray(), SelectionMode = SelectionMode.Extended,
                Background = new SolidColorBrush(Color.FromRgb(29,37,39)), BorderThickness = new Thickness(0),
                ItemContainerStyle = dialog.Owner.TryFindResource(typeof(ListBoxItem)) as Style };
            var add = Button("Добавить выбранные", () => pick.DialogResult = true);
            add.IsEnabled = false;
            items.SelectionChanged += (s,e) => add.IsEnabled = items.SelectedItems.Count > 0;
            DockPanel.SetDock(add, Dock.Bottom); add.Margin = new Thickness(0,8,0,0);
            group.Children.Add(add); group.Children.Add(items);
            if (pick.ShowDialog() != true) return;
            var selected = items.SelectedItems.Cast<LibraryMod>().ToArray();
            foreach (var mod in selected) Add(mod);
            Refresh(selected.LastOrDefault()?.Root);
        }
        void Import() {
            var open = new OpenFileDialog { Title = "Импорт списка модов", Filter = "Список модов CK3|*.json" };
            if (open.ShowDialog(dialog) != true) return;
            var loaded = ModList.Read(open.FileName);
            foreach (var row in loaded)
                if (mods.All(m => !String.Equals(m.Root, row.Root, StringComparison.OrdinalIgnoreCase))) mods.Add(row);
            Refresh(loaded.LastOrDefault()?.Root);
        }
        void Export() {
            var save = new SaveFileDialog { Title = "Экспорт списка модов", Filter = "Список модов CK3|*.json",
                DefaultExt = ".json", AddExtension = true, FileName = "CK3-mods.json" };
            if (save.ShowDialog(dialog) == true) ModList.Save(save.FileName, mods);
        }
    }
}
