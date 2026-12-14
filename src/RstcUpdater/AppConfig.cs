using System;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace RstcUpdater
{
    /// <summary>V1 配置：%APPDATA%\RSTC-Updater\config.json</summary>
    internal sealed class AppConfig
    {
        public string LastGameDir;
        public string LastInstance;
        public int BackupRetention = 3;

        /// <summary>代理：null = 跟随系统代理；空字符串 = 强制直连；其它 = 指定代理。菜单里设置后持久化。</summary>
        public string ProxyUrl;

        /// <summary>下载源：-1 = 自动测速；>=0 = Mirrors 下标；-2 = 自定义镜像。</summary>
        public int MirrorIndex = -1;

        /// <summary>自定义镜像地址（MirrorIndex == -2 时生效）。</summary>
        public string CustomMirror;

        /// <summary>上次迁移使用的旧实例目录（外部来源时便于再次选择）。</summary>
        public string LastMigrateSource;

        public static string ConfigDir
        {
            get
            {
                // 测试/便携模式：可用 RSTC_CONFIG_DIR 覆盖配置目录
                string overrideDir = Environment.GetEnvironmentVariable("RSTC_CONFIG_DIR");
                if (!string.IsNullOrEmpty(overrideDir))
                {
                    return overrideDir;
                }

                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(appData, "RSTC-Updater");
            }
        }

        public static string ConfigPath
        {
            get { return Path.Combine(ConfigDir, "config.json"); }
        }

        public static AppConfig Load()
        {
            var config = new AppConfig();
            try
            {
                if (!File.Exists(ConfigPath))
                {
                    return config;
                }

                var root = JsonNode.Parse(File.ReadAllText(ConfigPath, Encoding.UTF8)) as JsonObject;
                if (root == null)
                {
                    return config;
                }

                config.LastGameDir = GetString(root, "lastGameDir");
                config.LastInstance = GetString(root, "lastInstance");
                config.BackupRetention = GetInt(root, "backupRetention", 3);
                if (root["proxyUrl"] != null)
                {
                    config.ProxyUrl = root["proxyUrl"].GetValue<string>();
                }

                config.MirrorIndex = GetInt(root, "mirrorIndex", -1);
                config.CustomMirror = GetString(root, "customMirror");
                config.LastMigrateSource = GetString(root, "lastMigrateSource");
            }
            catch (Exception)
            {
                // 配置损坏时用默认值，不阻断
            }

            return config;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                var root = new JsonObject
                {
                    ["lastGameDir"] = LastGameDir,
                    ["lastInstance"] = LastInstance,
                    ["backupRetention"] = BackupRetention,
                    ["proxyUrl"] = ProxyUrl,
                    ["mirrorIndex"] = MirrorIndex,
                    ["customMirror"] = CustomMirror,
                    ["lastMigrateSource"] = LastMigrateSource,
                    ["savedAt"] = DateTime.Now.ToString("o")
                };
                File.WriteAllText(ConfigPath, root.ToJsonString(), new UTF8Encoding(false));
            }
            catch (Exception)
            {
            }
        }

        private static string GetString(JsonObject root, string key)
        {
            return root[key] == null ? null : root[key].GetValue<string>();
        }

        private static int GetInt(JsonObject root, string key, int fallback)
        {
            try
            {
                return root[key] == null ? fallback : root[key].GetValue<int>();
            }
            catch (Exception)
            {
                return fallback;
            }
        }
    }
}
