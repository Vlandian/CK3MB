using System;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace CK3Browser {
    internal static class UiText {
        static volatile string language = "en";
        public static string Language { get { return language; } set { language = value == "ru" ? "ru" : "en"; } }
        public static string T(string russian, string english) { return language == "ru" ? russian : english; }
    }

    internal sealed class AppSettings {
        public static readonly string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CK3ModelBrowser", "settings.json");

        public string Language { get; set; } = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en";
        public string ExportFolder { get; set; }
        internal string AvailableExportFolder { get { return Directory.Exists(ExportFolder) ? ExportFolder : null; } }

        public static AppSettings Load(string file) {
            try {
                if (File.Exists(file)) {
                    var settings = new JavaScriptSerializer().Deserialize<AppSettings>(File.ReadAllText(file));
                    if (settings != null && (settings.Language == "ru" || settings.Language == "en")) {
                        if (!String.IsNullOrWhiteSpace(settings.ExportFolder) && !Path.IsPathRooted(settings.ExportFolder))
                            settings.ExportFolder = null;
                        return settings;
                    }
                }
            } catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                    error is ArgumentException || error is InvalidOperationException) { }
            return new AppSettings();
        }

        public void Save(string file) {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string staging = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(staging, new JavaScriptSerializer().Serialize(this));
                if (File.Exists(file)) File.Replace(staging, file, null);
                else File.Move(staging, file);
            } finally {
                if (File.Exists(staging)) File.Delete(staging);
            }
        }
    }
}
