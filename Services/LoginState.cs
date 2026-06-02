using System;
using System.Configuration;
using System.IO;
using System.Text;

namespace CadPlugins.Services
{
    /// <summary>
    /// 登录选项持久化：记住账号、记住密码；下次打开仅回填账号和密码，需用户点击登录。
    /// </summary>
    public static class LoginState
    {
        private static string GetStatePath()
        {
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var dir = Path.Combine(baseDir, "WmsEquipmentPlugin");
            if (!Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            return Path.Combine(dir, "login_state.json");
        }

        private static string EncodePassword(string password)
        {
            if (string.IsNullOrEmpty(password)) return "";
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(password));
        }

        private static string DecodePassword(string encoded)
        {
            if (string.IsNullOrEmpty(encoded)) return "";
            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            }
            catch
            {
                return "";
            }
        }

        public static bool RememberUserID { get; set; }
        public static bool RememberPassword { get; set; }
        public static string SavedUserID { get; set; }
        public static string SavedPasswordEncoded { get; set; }
        public static string SavedMaterialApiBaseUrl { get; set; }

        /// <summary>
        /// 获取解密后的保存密码（仅当勾选记住密码时使用，用于回填）。
        /// </summary>
        public static string GetSavedPassword()
        {
            return DecodePassword(SavedPasswordEncoded ?? "");
        }

        public static void Load()
        {
            RememberUserID = false;
            RememberPassword = false;
            SavedUserID = "";
            SavedPasswordEncoded = "";
            SavedMaterialApiBaseUrl = "";
            var path = GetStatePath();
            if (!File.Exists(path)) return;
            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                var jo = Newtonsoft.Json.Linq.JObject.Parse(json);
                RememberUserID = jo["rememberUserID"]?.ToObject<bool>() ?? false;
                RememberPassword = jo["rememberPassword"]?.ToObject<bool>() ?? false;
                SavedUserID = jo["userID"]?.ToString() ?? "";
                SavedPasswordEncoded = jo["savedPasswordEncoded"]?.ToString() ?? "";
                SavedMaterialApiBaseUrl = jo["materialApiBaseUrl"]?.ToString() ?? "";
            }
            catch
            {
                // 忽略损坏或旧格式
            }
        }

        public static void Save(bool rememberUserID, bool rememberPassword, string userID, string password, string materialApiBaseUrl = null)
        {
            RememberUserID = rememberUserID;
            RememberPassword = rememberPassword;
            SavedUserID = rememberUserID ? (userID ?? "") : "";
            SavedPasswordEncoded = (rememberPassword && !string.IsNullOrEmpty(password)) ? EncodePassword(password) : "";
            if (materialApiBaseUrl != null)
                SavedMaterialApiBaseUrl = NormalizeMaterialApiBaseUrl(materialApiBaseUrl, appendApiSuffix: false);
            Persist();
        }

        public static void SaveMaterialApiBaseUrl(string materialApiBaseUrl)
        {
            SavedMaterialApiBaseUrl = NormalizeMaterialApiBaseUrl(materialApiBaseUrl, appendApiSuffix: false);
            Persist();
        }

        public static string GetConfiguredMaterialApiBaseUrl(bool appendApiSuffix)
        {
            var raw = !string.IsNullOrWhiteSpace(SavedMaterialApiBaseUrl)
                ? SavedMaterialApiBaseUrl
                : (ConfigurationManager.AppSettings["MaterialApiBaseUrl"] ?? "");
            return NormalizeMaterialApiBaseUrl(raw, appendApiSuffix);
        }

        public static string NormalizeMaterialApiBaseUrl(string raw, bool appendApiSuffix)
        {
            var value = (raw ?? "").Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(value))
                value = "http://localhost:5211";
            if (appendApiSuffix)
            {
                if (!value.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
                    value += "/api";
            }
            else if (value.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
            {
                value = value.Substring(0, value.Length - 4).TrimEnd('/');
            }
            return value;
        }

        private static void Persist()
        {
            var path = GetStatePath();
            try
            {
                var jo = new Newtonsoft.Json.Linq.JObject
                {
                    ["rememberUserID"] = RememberUserID,
                    ["rememberPassword"] = RememberPassword,
                    ["userID"] = SavedUserID,
                    ["savedPasswordEncoded"] = SavedPasswordEncoded,
                    ["materialApiBaseUrl"] = SavedMaterialApiBaseUrl ?? ""
                };
                File.WriteAllText(path, jo.ToString(), Encoding.UTF8);
            }
            catch
            {
                // 忽略写入失败
            }
        }
    }
}
