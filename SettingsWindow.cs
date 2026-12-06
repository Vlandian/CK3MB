using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static CK3Browser.UiText;
using Forms = System.Windows.Forms;

namespace CK3Browser {
    internal sealed class SettingsWindow {
        readonly Window window;
        readonly ComboBox languages;
        readonly TextBox folder;
        public AppSettings Result { get; private set; }

        public SettingsWindow(Window owner, AppSettings current) {
            window = new Window {
                Owner = owner, Title = T("Настройки", "Settings"), WindowStartupLocation = WindowStartupLocation.CenterOwner,
                SizeToContent = SizeToContent.Height, Width = 580, ResizeMode = ResizeMode.NoResize,
                Background = owner.Background, Foreground = owner.Foreground, FontFamily = owner.FontFamily, FontSize = owner.FontSize
            };
            var content = new StackPanel { Margin = new Thickness(22) };
            window.Content = content;
            content.Children.Add(new TextBlock { Text = T("Язык интерфейса", "Interface language"), FontWeight = FontWeights.SemiBold });
            languages = new ComboBox {
                ItemsSource = new[] {"English", "Русский"}, SelectedIndex = current.Language == "ru" ? 1 : 0,
                Width = 180, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,7,0,19)
            };
            content.Children.Add(languages);
            content.Children.Add(new TextBlock { Text = T("Папка экспорта по умолчанию", "Default export folder"), FontWeight = FontWeights.SemiBold });
            var row = new DockPanel { Margin = new Thickness(0,7,0,6) };
            content.Children.Add(row);
            var reset = Button(owner, T("Очистить", "Clear"), () => folder.Text = "");
            DockPanel.SetDock(reset, Dock.Right);
            row.Children.Add(reset);
            var browse = Button(owner, T("Выбрать…", "Browse…"), ChooseFolder);
            browse.Margin = new Thickness(6,0,6,0);
            DockPanel.SetDock(browse, Dock.Right);
            row.Children.Add(browse);
            folder = new TextBox {
                Text = current.ExportFolder ?? "", IsReadOnly = true, VerticalContentAlignment = VerticalAlignment.Center,
                Style = owner.TryFindResource(typeof(TextBox)) as Style
            };
            folder.ToolTip = folder.Text;
            folder.TextChanged += (s,e) => folder.ToolTip = folder.Text;
            row.Children.Add(folder);
            content.Children.Add(new TextBlock {
                Text = T("Если папка задана, модели и их текстуры экспортируются туда сразу. Для отдельного DDS окно сохранения откроется в этой папке.",
                    "Model and texture exports go directly to this folder. The save dialog for a single DDS file opens here."),
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.LightGray
            });
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,20,0,0) };
            content.Children.Add(actions);
            var cancel = Button(owner, T("Отмена", "Cancel"), () => window.DialogResult = false);
            cancel.IsCancel = true;
            actions.Children.Add(cancel);
            var save = Button(owner, T("Сохранить", "Save"), Save);
            save.IsDefault = true;
            save.Margin = new Thickness(8,0,0,0);
            save.Background = new SolidColorBrush(Color.FromRgb(188,231,158));
            save.Foreground = new SolidColorBrush(Color.FromRgb(28,43,32));
            actions.Children.Add(save);
        }
        static Button Button(Window owner, string label, Action action) {
            var button = new Button { Content = label, Style = owner.TryFindResource(typeof(Button)) as Style };
            button.Click += (s,e) => action();
            return button;
        }
        void ChooseFolder() {
            using (var pick = new Forms.FolderBrowserDialog { Description = T("Папка экспорта по умолчанию", "Default export folder") }) {
                if (Directory.Exists(folder.Text)) pick.SelectedPath = folder.Text;
                if (pick.ShowDialog() == Forms.DialogResult.OK) folder.Text = pick.SelectedPath;
            }
        }
        void Save() {
            Result = new AppSettings { Language = languages.SelectedIndex == 1 ? "ru" : "en",
                ExportFolder = String.IsNullOrWhiteSpace(folder.Text) ? null : folder.Text };
            window.DialogResult = true;
        }
        public bool Show() { return window.ShowDialog() == true; }
    }
}
