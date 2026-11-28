using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace YTranslate
{
    internal sealed class Settings : TranslationOptions
    {
        public int Hotkey = 0x60054; // Ctrl+Alt+T
        public bool MinimizeOnClose = true;

        private static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ??
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "YTranslate", "settings.json");
            }
        }

        public static Settings Load()
        {
            if (!File.Exists(FilePath)) return new Settings();
            var stored = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath));
            if (stored == null) throw new InvalidDataException();
            if (!string.IsNullOrEmpty(stored.ApiKey))
                stored.ApiKey = Encoding.UTF8.GetString(ProtectedData.Unprotect(
                    Convert.FromBase64String(stored.ApiKey), null, DataProtectionScope.CurrentUser));
            return stored;
        }

        public void Save()
        {
            Endpoint("chat/completions");
            if (string.IsNullOrWhiteSpace(Model)) throw new ArgumentException("请填写模型名称。");
            var stored = new Settings {
                BaseUrl = BaseUrl, Model = Model, Hotkey = Hotkey, Thinking = Thinking, Polish = Polish,
                MinimizeOnClose = MinimizeOnClose,
                ApiKey = ApiKey.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(ApiKey), null, DataProtectionScope.CurrentUser))
            };
            var path = FilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var pending = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(pending, new JavaScriptSerializer().Serialize(stored));
                if (File.Exists(path)) File.Replace(pending, path, null);
                else File.Move(pending, path);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }
    }
}
