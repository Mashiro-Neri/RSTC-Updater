using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Spectre.Console;

namespace RstcUpdater
{
    /// <summary>V1 交互主界面：状态面板 + 菜单。</summary>
    internal static class Menu
    {
        private const int RequiredJava = 25;

        private static ReleaseInfo _releaseCache;
        private static DateTime _releaseCacheAt = DateTime.MinValue;

        private static ReleaseInfo GetLatestCached(bool spinner)
        {
            if (_releaseCache != null && (DateTime.Now - _releaseCacheAt).TotalSeconds < 60)
            {
                return _releaseCache;
            }

            ReleaseInfo result = null;
            if (spinner)
            {
                AnsiConsole.Status().Spinner(Spinner.Known.Dots).Start("连接 GitHub …", ctx =>
                {
                    result = ReleaseClient.GetLatestAsync(ReleaseClient.PackRepo).GetAwaiter().GetResult();
                });
            }
            else
            {
                result = ReleaseClient.GetLatestAsync(ReleaseClient.PackRepo).GetAwaiter().GetResult();
            }

            _releaseCache = result;
            _releaseCacheAt = DateTime.Now;
            return result;
        }

        private static Queue<string> _script;

        private static bool ScriptMode
        {
            get { return _script != null; }
        }

        public static async Task<int> RunAsync(string scriptPath = null)
        {
            await Task.Yield();
            if (!string.IsNullOrEmpty(scriptPath))
            {
                // 仅 --menu-script 显式入口启用脚本模式（不影响正常双击）
                LoadScript(scriptPath);
            }

            Console.OutputEncoding = Encoding.UTF8;
            var config = AppConfig.Load();
            if (config.ProxyUrl != null)
            {
                // 菜单里设置过的代理优先于环境变量默认值（null = 跟随系统代理）。
                NetworkConfig.ProxyUrl = config.ProxyUrl;
            }

            ApplySavedMirror(config);

            string gameDir = ResolveGameDir(config);
            HandleUnfinishedJournals(gameDir);

            // 输入被重定向（< nul、管道）时 Console.KeyAvailable 会抛异常，退回顺序模式。
            bool interactive = !ScriptMode && !Console.IsOutputRedirected && !Console.IsInputRedirected;
            Tui.CancelRequested = false;
            bool tui = interactive && Tui.Enter();
            // 非 TUI（顺序模式/脚本）也接管 Ctrl+C：只置位，让迁移/安装有机会回滚，而不是直接杀进程。
            ConsoleCancelEventHandler plainCancel = null;
            if (!tui)
            {
                plainCancel = (sender, e) =>
                {
                    e.Cancel = true;
                    Tui.CancelRequested = true;
                };
                Console.CancelKeyPress += plainCancel;
            }
            var menuChoices = new[]
            {
                "安装到新目录",
                "更新现有实例",
                "从旧实例迁移",
                "检查关键文件",
                "回滚未完成更新",
                "检查更新器更新",
                "设置",
                "退出"
            };
            var menuDescriptions = new[]
            {
                "新装 26.3 + 整合包",
                "下载最新包并应用",
                "复制旧实例玩家数据",
                "检查实例完整性",
                "回滚中断的更新",
                "检查更新器自身更新",
                "目录 / 实例 / 下载源 / 代理",
                "退出程序"
            };

            try
            {
                if (!tui)
                {
                    if (interactive && Ui.SafeWidth() < Ui.W)
                    {
                        AnsiConsole.MarkupLine("[yellow]提示：当前窗口 " + Ui.SafeWidth() + " 列，小于 " + Ui.W + " 列，内容可能换行；建议拉宽窗口。[/]");
                        AnsiConsole.WriteLine();
                    }

                    Ui.Header();
                }

                while (true)
                {
                    string choice;
                    if (tui)
                    {
                        int index = Tui.Menu(menuChoices, menuDescriptions, BuildTuiStatus(gameDir, config),
                            "v" + SelfUpdater.CurrentVersion, ReleaseClient.BetaChannel ? "BETA" : "RELEASE");
                        if (index < 0)
                        {
                            return 0;
                        }

                        choice = menuChoices[index];
                    }
                    else
                    {
                        RenderStatus(gameDir, config, !ScriptMode);
                        Ui.Menu(menuChoices, menuDescriptions);
                        if (ScriptMode)
                        {
                            choice = SelectPrompt("[grey]请选择操作[/]", menuChoices);
                        }
                        else
                        {
                            while (true)
                            {
                                // 不用 Spectre TextPrompt：stdin 被重定向/无控制台时它会抛 InvalidOperationException。
                                Console.ForegroundColor = ConsoleColor.Red;
                                Console.Write("输入编号: ");
                                Console.ResetColor();
                                string input = ReadLineSafe();
                                if (input == null)
                                {
                                    return 0;
                                }

                                int number;
                                if (int.TryParse(input.Trim(), out number) && number >= 1 && number <= menuChoices.Length)
                                {
                                    choice = menuChoices[number - 1];
                                    break;
                                }

                                AnsiConsole.MarkupLine("[yellow]请输入 1-" + menuChoices.Length + " 之间的编号[/]");
                            }
                        }
                    }
                try
                {
                    switch (choice)
                    {
                        case "安装到新目录":
                            gameDir = await InstallActionAsync(gameDir);
                            break;
                        case "更新现有实例":
                            await UpdateActionAsync(gameDir);
                            break;
                        case "从旧实例迁移":
                            MigrateAction(gameDir);
                            break;
                        case "检查更新器更新":
                            await SelfUpdateActionAsync();
                            break;
                        case "检查关键文件":
                            CheckKeyFiles(gameDir);
                            break;
                        case "回滚未完成更新":
                            RollbackAction(gameDir);
                            break;
                        case "设置":
                            gameDir = Settings(config, gameDir);
                            break;
                        case "退出":
                            {
                                // 各流程会自行 Load/Save 配置（LastMigrateSource、代理、镜像等）：
                                // 这里重新读最新文件再只改 LastGameDir，避免用开头加载的旧快照覆盖掉它们。
                                AppConfig latest = AppConfig.Load();
                                latest.LastGameDir = gameDir;
                                latest.Save();
                            }
                            return 0;
                    }
                }
                catch (FlowFailureException)
                {
                    // 脚本输入错误/耗尽：中止菜单并让调用方以对应退出码结束
                    throw;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("操作失败: " + ex.GetType().Name + ": " + ex.Message);
                }

                // Ctrl+C 已经中断了当前操作：直接退出菜单，不再要求多按一次键。
                if (Tui.CancelRequested)
                {
                    return 0;
                }

                AnsiConsole.WriteLine();
                AnsiConsole.MarkupLine("[grey]  按任意键返回菜单…[/]");
                if (!ScriptMode)
                {
                    try
                    {
                        Console.ReadKey(true);
                    }
                    catch (InvalidOperationException)
                    {
                        // 非交互环境（重定向）直接继续
                    }
                }
            }
            }
            finally
            {
                if (plainCancel != null)
                {
                    Console.CancelKeyPress -= plainCancel;
                }

                Tui.CancelRequested = false;
                if (tui)
                {
                    Tui.Leave();
                }
            }
        }

        private static List<(string Label, ConsoleColor Dot, string Value)> BuildTuiStatus(string gameDir, AppConfig config)
        {
            var rows = new List<(string Label, ConsoleColor Dot, string Value)>();
            string instance = FindCurrentInstance(gameDir, config);
            rows.Add(("游戏目录", string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir) ? ConsoleColor.Yellow : ConsoleColor.Green, string.IsNullOrEmpty(gameDir) ? "未定位" : gameDir));
            rows.Add(("当前实例", string.IsNullOrEmpty(instance) ? ConsoleColor.Yellow : ConsoleColor.Green,
                string.IsNullOrEmpty(instance) ? "未安装" : instance));

            string pack = "未安装";
            if (!string.IsNullOrEmpty(gameDir) && !string.IsNullOrEmpty(instance))
            {
                try
                {
                    string index = Path.Combine(gameDir, "versions", instance, "modrinth.index.json");
                    string tag = Path.Combine(gameDir, "versions", instance, "RSTC_version.txt");
                    if (File.Exists(index))
                    {
                        var root = JsonNode.Parse(File.ReadAllText(index, Encoding.UTF8)) as JsonObject;
                        string packVer = root?["versionId"]?.GetValue<string>();
                        string mc = root?["dependencies"]?["minecraft"]?.GetValue<string>();
                        if (!string.IsNullOrEmpty(packVer))
                        {
                            pack = packVer + (string.IsNullOrEmpty(mc) ? "" : " / MC " + mc);
                        }
                    }
                    else if (File.Exists(tag))
                    {
                        pack = File.ReadAllText(tag, Encoding.UTF8).Trim();
                    }
                }
                catch (Exception)
                {
                }
            }

            rows.Add(("整合包", pack == "未安装" ? ConsoleColor.Yellow : ConsoleColor.Green, pack));

            string remote = "未查询（更新时获取）";
            ConsoleColor remoteColor = ConsoleColor.Yellow;
            var release = ReleaseClient.TryGetCached(ReleaseClient.PackRepo);
            if (release != null)
            {
                var asset = ReleaseClient.FindPackAsset(release);
                string ver = ReleaseClient.VersionFromAssetName(asset?.Name) ?? "未知";
                remote = (ReleaseClient.BetaChannel ? "beta " : "stable ") + ver + (release.IsPrerelease ? "（Pre-release）" : "");
                remoteColor = release.IsPrerelease ? ConsoleColor.Yellow : ConsoleColor.Green;
            }

            rows.Add(("远端", remoteColor, remote));

            var javas = JavaDetector.Detect(gameDir);
            bool javaOk = javas.Any(j => j.MajorVersion >= RequiredJava);
            rows.Add(("运行时", javaOk ? ConsoleColor.Green : ConsoleColor.Yellow,
                javaOk ? "Java " + RequiredJava + " 就绪" : (javas.Count == 0 ? "未检测到 Java" : "需要 " + RequiredJava + "，当前最高 " + javas[0].MajorVersion)));

            string isolation = "未检测到启动器配置";
            ConsoleColor isoColor = ConsoleColor.Yellow;
            if (!string.IsNullOrEmpty(gameDir) && !string.IsNullOrEmpty(instance))
            {
                string instDir = Path.Combine(gameDir, "versions", instance);
                bool pcl = File.Exists(Path.Combine(instDir, "PCL", "Setup.ini"));
                bool hmcl = File.Exists(Path.Combine(instDir, "hmclversion.cfg"));
                if (pcl || hmcl)
                {
                    isolation = pcl && hmcl ? "PCL2 + HMCL" : (pcl ? "PCL2" : "HMCL");
                    isoColor = ConsoleColor.Green;
                }
            }

            rows.Add(("启动器隔离", isoColor, isolation));
            return rows;
        }

        /// <summary>非交互状态输出（供测试/证据使用）。</summary>
        public static int PrintStatus(string gameDir)
        {
            Console.OutputEncoding = Encoding.UTF8;
            var config = AppConfig.Load();
            string resolved = gameDir;
            if (string.IsNullOrEmpty(resolved))
            {
                if (!string.IsNullOrEmpty(config.LastGameDir) && GameDirDetector.LooksLikeMinecraftDir(config.LastGameDir))
                {
                    resolved = config.LastGameDir;
                }
                else
                {
                    resolved = GameDirDetector.FindCandidates(config.LastGameDir).FirstOrDefault();
                }
            }

            Ui.Header();
            RenderStatus(resolved, config);
            CheckKeyFiles(resolved);
            return 0;
        }

        /// <summary>读一行；stdin 被重定向/关闭时返回 null（调用方按取消处理），不抛异常。</summary>
        private static string ReadLineSafe()
        {
            try
            {
                return Console.ReadLine();
            }
            catch (InvalidOperationException)
            {
                return null;
            }
            catch (System.IO.IOException)
            {
                return null;
            }
        }

        private static string ResolveGameDir(AppConfig config)
        {
            if (!string.IsNullOrEmpty(config.LastGameDir) && GameDirDetector.LooksLikeMinecraftDir(config.LastGameDir))
            {
                return config.LastGameDir;
            }

            var candidates = GameDirDetector.FindCandidates(config.LastGameDir);
            if (candidates.Count == 1)
            {
                return candidates[0];
            }

            if (candidates.Count > 1)
            {
                return SelectPrompt("[grey]检测到多个游戏目录，请选择[/]", candidates);
            }

            string input = TextPromptInput("请输入 .minecraft 游戏目录路径（可留空跳过）:", "", true);
            if (string.IsNullOrWhiteSpace(input))
            {
                return null;
            }

            string full = Path.GetFullPath(input.Trim().Trim('"'));
            if (!GameDirDetector.LooksLikeMinecraftDir(full))
            {
                AnsiConsole.MarkupLine("[yellow]该目录缺少 versions/ 等特征，仍按手动选择使用。[/]");
            }

            return full;
        }

        private static void RenderStatus(string gameDir, AppConfig config, bool compact = false)
        {
            string instance = FindCurrentInstance(gameDir, config);
            var allInstances = FindInstances(gameDir);
            string instanceText = string.IsNullOrEmpty(instance) ? "[yellow]未安装[/]" : Markup.Escape(instance);
            if (allInstances.Count > 1)
            {
                instanceText += "[grey]（共 " + allInstances.Count + " 个实例）[/]";
            }

            string packVersion = "未安装";
            string mcVersion = "未知";
            if (!string.IsNullOrEmpty(gameDir) && !string.IsNullOrEmpty(instance))
            {
                string index = Path.Combine(gameDir, "versions", instance, "modrinth.index.json");
                string tagFile = Path.Combine(gameDir, "versions", instance, "RSTC_version.txt");
                if (File.Exists(index))
                {
                    try
                    {
                        var root = JsonNode.Parse(File.ReadAllText(index, Encoding.UTF8)) as JsonObject;
                        packVersion = root?["versionId"]?.GetValue<string>() ?? packVersion;
                        mcVersion = root?["dependencies"]?["minecraft"]?.GetValue<string>() ?? mcVersion;
                    }
                    catch (Exception)
                    {
                    }
                }

                if (packVersion == "未安装" && File.Exists(tagFile))
                {
                    packVersion = File.ReadAllText(tagFile, Encoding.UTF8).Trim();
                }
            }

            string latest = "[grey]未查询（更新时获取）[/]";
            try
            {
                var release = ReleaseClient.TryGetCached(ReleaseClient.PackRepo);
                if (release != null)
                {
                    var asset = ReleaseClient.FindPackAsset(release);
                    string ver = ReleaseClient.VersionFromAssetName(asset?.Name);
                    latest = Markup.Escape(ver ?? "未知") + (release.IsPrerelease ? "[yellow]（Pre-release）[/]" : "") +
                             "[grey]（缓存）[/]";
                }
            }
            catch (Exception)
            {
            }

            var javas = JavaDetector.Detect(gameDir);
            string javaText;
            if (javas.Count == 0)
            {
                javaText = "[yellow]未检测到任何 Java[/]";
            }
            else if (javas.Any(j => j.MajorVersion >= RequiredJava))
            {
                javaText = "[green]Java " + RequiredJava + " 就绪[/]";
            }
            else
            {
                javaText = "[yellow]需要 " + RequiredJava + "，当前最高 " + javas[0].MajorVersion + "[/]";
            }

            string isolation = "未检测到启动器配置";
            if (!string.IsNullOrEmpty(gameDir) && !string.IsNullOrEmpty(instance))
            {
                string instDir = Path.Combine(gameDir, "versions", instance);
                string pclIni = Path.Combine(instDir, "PCL", "Setup.ini");
                string hmclCfg = Path.Combine(instDir, "hmclversion.cfg");
                bool pclIsolated = false;
                if (File.Exists(pclIni))
                {
                    try
                    {
                        string iniText = File.ReadAllText(pclIni, Encoding.UTF8);
                        pclIsolated = Regex.IsMatch(iniText, @"(?im)^\s*VersionArgumentIndieV2\s*:\s*True\s*$") ||
                                      (!Regex.IsMatch(iniText, @"(?im)^\s*VersionArgumentIndieV2\s*:") &&
                                       Regex.IsMatch(iniText, @"(?im)^\s*VersionArgumentIndie\s*:\s*1\s*$"));
                    }
                    catch (Exception)
                    {
                    }
                }

                bool hmclIsolated = false;
                if (File.Exists(hmclCfg))
                {
                    try
                    {
                        var cfg = JsonNode.Parse(File.ReadAllText(hmclCfg, Encoding.UTF8)) as JsonObject;
                        hmclIsolated = cfg?["gameDirType"]?.GetValue<int>() == 1;
                    }
                    catch (Exception)
                    {
                    }
                }

                bool pclInstalled = File.Exists(pclIni);
                bool hmclInstalled = File.Exists(hmclCfg);
                if (pclInstalled || hmclInstalled)
                {
                    isolation = (pclInstalled ? (pclIsolated ? "[green]PCL2 已启用隔离[/]" : "[yellow]PCL2 配置存在但未启用隔离[/]") : "") +
                                (pclInstalled && hmclInstalled ? " / " : "") +
                                (hmclInstalled ? (hmclIsolated ? "[green]HMCL 已启用隔离[/]" : "[yellow]HMCL 配置存在但未启用隔离[/]") : "");
                }
            }

            string instanceChip = string.IsNullOrEmpty(instance) ? "[yellow]●[/] 未安装" : "[green]●[/] " + instanceText;
            string packChip = packVersion == "未安装"
                ? "[yellow]未安装[/]"
                : "[white]" + Markup.Escape(packVersion) + "[/][grey] / MC " + Markup.Escape(mcVersion) + "[/]";
            string remoteChip = (latest.Contains("未查询") || latest.Contains("Pre-release") ? "[yellow]●[/]" : "[green]●[/]") +
                                " " + (ReleaseClient.BetaChannel ? "beta" : "stable") + " " + latest;
            string javaChip = (javaText.Contains("就绪") ? "[green]●[/]" : "[yellow]●[/]") + " " + javaText;
            string isoChip = (isolation.Contains("已启用隔离") && !isolation.Contains("未启用隔离") ? "[green]●[/]" : "[yellow]●[/]") + " " + isolation;

            Ui.StatusBlock(new[]
            {
                ("游戏目录", string.IsNullOrEmpty(gameDir) ? "[yellow]未定位[/]" : Markup.Escape(Ui.Fit(gameDir, Ui.W - 14))),
                ("当前实例", instanceChip),
                ("整合包", packChip),
                ("远端", remoteChip),
                ("运行时", javaChip),
                ("启动器隔离", isoChip)
            });
        }
        private static void CheckKeyFiles(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
            {
                AnsiConsole.MarkupLine("[yellow]未定位游戏目录[/]");
                return;
            }

            var config = AppConfig.Load();
            string instance = FindCurrentInstance(gameDir, config);
            if (string.IsNullOrEmpty(instance))
            {
                AnsiConsole.MarkupLine("[yellow]未找到实例（versions/ 下无 modrinth.index.json / RSTC_version.txt）[/]");
                return;
            }

            string instDir = Path.Combine(gameDir, "versions", instance);
            var all = FindInstances(gameDir);
            string title = "关键文件检查: " + instance;
            if (all.Count > 1)
            {
                title += "（共 " + all.Count + " 个实例）";
            }

            AnsiConsole.WriteLine();
            Ui.Section(title);
            var rows = new List<(string Label, string ValueMarkup)>();
            void Check(string name, bool exists)
            {
                rows.Add((name, exists ? "[green]OK[/]" : "[red]缺失[/]"));
            }

            Check("实例目录", Directory.Exists(instDir));
            Check("modrinth.index.json", File.Exists(Path.Combine(instDir, "modrinth.index.json")));
            Check("RSTC_version.txt", File.Exists(Path.Combine(instDir, "RSTC_version.txt")));
            Check("mods/", Directory.Exists(Path.Combine(instDir, "mods")));
            Check("config/", Directory.Exists(Path.Combine(instDir, "config")));
            Check("options.txt", File.Exists(Path.Combine(instDir, "options.txt")));
            Check("versions/26.3/26.3.json", File.Exists(Path.Combine(gameDir, "versions", "26.3", "26.3.json")));
            Check("versions/26.3/26.3.jar", File.Exists(Path.Combine(gameDir, "versions", "26.3", "26.3.jar")));
            Check("assets/indexes/34.json", File.Exists(Path.Combine(gameDir, "assets", "indexes", "34.json")));
            Check("libraries/", Directory.Exists(Path.Combine(gameDir, "libraries")));

            int mods = Directory.Exists(Path.Combine(instDir, "mods"))
                ? Directory.EnumerateFiles(Path.Combine(instDir, "mods"), "*.jar").Count()
                : 0;
            rows.Add(("mods/*.jar", mods.ToString()));
            Ui.Rows(rows, 24);
        }

        // ==================== 可脚本化输入（测试钩子） ====================

        private static void LoadScript(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                throw new FlowFailureException(2, "菜单脚本不存在: " + path);
            }

            var lines = File.ReadAllLines(path, Encoding.UTF8)
                .Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith("#"))
                .Select(l => l.Trim())
                .ToList();
            if (lines.Count == 0)
            {
                throw new FlowFailureException(2, "菜单脚本为空: " + path);
            }

            _script = new Queue<string>(lines);
        }

        private static string NextScript(string what)
        {
            if (_script.Count == 0)
            {
                throw new FlowFailureException(2, "菜单脚本输入用尽，仍需要: " + what);
            }

            return _script.Dequeue();
        }

        private static string SelectPrompt(string title, IReadOnlyList<string> choices)
        {
            if (!ScriptMode)
            {
                if (Console.IsInputRedirected)
                {
                    // 无交互终端（管道/重定向）：退化成“输入编号”，读不到行就按返回处理。
                    Ui.Card(title, choices.Select((c, i) => ((i + 1).ToString(), c)).ToList());
                    while (true)
                    {
                        Console.Write("  输入编号（直接回车返回）: ");
                        string line = ReadLineSafe();
                        if (line == null || line.Trim().Length == 0)
                        {
                            return null;
                        }

                        int number;
                        if (int.TryParse(line.Trim(), out number) && number >= 1 && number <= choices.Count)
                        {
                            return choices[number - 1];
                        }

                        Console.WriteLine("  请输入 1-" + choices.Count + " 的编号");
                    }
                }

                if (choices.Count == 0)
                {
                    return null;
                }

                if (choices.Count == 1)
                {
                    return choices[0];
                }

                int selected = 0;
                int top;
                try
                {
                    top = Console.CursorTop;
                }
                catch (Exception)
                {
                    return choices[0];
                }

                Console.ForegroundColor = ConsoleColor.Red;
                Console.Write("▌ ");
                Console.ResetColor();
                Console.ForegroundColor = ConsoleColor.Gray;
                Console.WriteLine(title);
                Console.ResetColor();

                try
                {
                    while (true)
                    {
                        for (int i = 0; i < choices.Count; i++)
                        {
                            MenuSetCursor(0, top + i);
                            if (i == selected)
                            {
                                Console.BackgroundColor = ConsoleColor.Red;
                                Console.ForegroundColor = ConsoleColor.White;
                                Console.Write("  ▶ " + choices[i]);
                                Console.ResetColor();
                            }
                            else
                            {
                                Console.ForegroundColor = ConsoleColor.Gray;
                                Console.Write("    " + choices[i]);
                                Console.ResetColor();
                            }

                            Console.Write("\x1b[K");
                        }

                        MenuSetCursor(0, top + choices.Count);
                        Console.ForegroundColor = ConsoleColor.DarkGray;
                        Console.Write("  ↑↓ 移动  Enter 确认  Esc/B 返回");
                        Console.ResetColor();
                        Console.Write("\x1b[K");

                        ConsoleKeyInfo key = Console.ReadKey(true);
                        if (key.Key == ConsoleKey.UpArrow)
                        {
                            selected = (selected - 1 + choices.Count) % choices.Count;
                        }
                        else if (key.Key == ConsoleKey.DownArrow)
                        {
                            selected = (selected + 1) % choices.Count;
                        }
                        else if (key.Key == ConsoleKey.Enter)
                        {
                            Console.WriteLine();
                            return choices[selected];
                        }
                        else if (key.Key == ConsoleKey.Escape || key.KeyChar == 'b' || key.KeyChar == 'B')
                        {
                            Console.WriteLine();
                            return null;
                        }
                        else if (key.KeyChar >= '1' && key.KeyChar <= '9' && key.KeyChar - '1' < choices.Count)
                        {
                            Console.WriteLine();
                            return choices[key.KeyChar - '1'];
                        }
                    }
                }
                catch (InvalidOperationException)
                {
                    return choices[0];
                }
            }
            string answer = NextScript(title);
            string match = choices.FirstOrDefault(c => string.Equals(c, answer, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                var contains = choices.Where(c => c.IndexOf(answer, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (contains.Count == 1)
                {
                    match = contains[0];
                }
            }

            if (match == null)
            {
                throw new FlowFailureException(2, "菜单脚本选择不在选项内: " + answer + "（" + title + "）");
            }

            return match;
        }

        private static List<string> MultiPrompt(string title, IReadOnlyList<string> choices)
        {
            if (!ScriptMode)
            {
                return AnsiConsole.Prompt(new MultiSelectionPrompt<string>().Title(title).AddChoices(choices));
            }

            string answer = NextScript(title);
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(answer) || answer == "无")
            {
                return result;
            }

            foreach (string part in answer.Split(','))
            {
                string token = part.Trim();
                string match = choices.FirstOrDefault(c => string.Equals(c, token, StringComparison.OrdinalIgnoreCase));
                if (match == null)
                {
                    var contains = choices.Where(c => c.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                    match = contains.Count == 1 ? contains[0] : null;
                }

                if (match != null)
                {
                    result.Add(match);
                }
            }

            return result;
        }

        /// <summary>
        /// 可勾选列表（方向键移动、空格勾选、Enter 确认、Esc/B 取消）。
        /// 与 SelectPrompt 同一套配色；取消返回 null，已确认返回勾选项（可为空列表）。
        /// 脚本模式：一行逗号分隔的选项（空行/"无" = 一项都不勾）；"b"/"返回" = 取消。
        /// </summary>
        private static List<string> MultiSelectPrompt(string title, IReadOnlyList<string> choices, bool requireSelection = false)
        {
            if (ScriptMode)
            {
                string answer = NextScript(title).Trim();
                if (answer == "b" || answer == "返回")
                {
                    return null;
                }

                var picked = new List<string>();
                if (answer.Length == 0 || answer == "无")
                {
                    if (requireSelection)
                    {
                        throw new FlowFailureException(2, "菜单脚本必须至少勾选一项（" + title + "）");
                    }

                    return picked;
                }

                foreach (string part in answer.Split(','))
                {
                    string token = part.Trim();
                    if (token.Length == 0)
                    {
                        continue;
                    }

                    string match = choices.FirstOrDefault(c => string.Equals(c, token, StringComparison.OrdinalIgnoreCase));
                    if (match == null)
                    {
                        throw new FlowFailureException(2, "菜单脚本选择不在选项内: " + token + "（" + title + "）");
                    }

                    if (!picked.Contains(match))
                    {
                        picked.Add(match);
                    }
                }

                return picked;
            }

            if (Console.IsInputRedirected)
            {
                // 无交互终端：输入编号（逗号分隔），直接回车 = 一项都不勾，b = 取消。
                Ui.Card(title, choices.Select((c, i) => ((i + 1).ToString(), c)).ToList());
                while (true)
                {
                    Console.Write("  输入要勾选的编号（逗号分隔，直接回车 = 全不选，b = 取消）: ");
                    string line = ReadLineSafe();
                    if (line == null)
                    {
                        return null;
                    }

                    string trimmed = line.Trim();
                    if (trimmed == "b" || trimmed == "B" || trimmed == "返回")
                    {
                        return null;
                    }

                    if (trimmed.Length == 0)
                    {
                        if (requireSelection)
                        {
                            Console.WriteLine("  请至少勾选一项：输入编号后用逗号分隔。");
                            continue;
                        }

                        return new List<string>();
                    }

                    var picked = new List<string>();
                    bool bad = false;
                    foreach (string part in trimmed.Split(','))
                    {
                        int number;
                        if (!int.TryParse(part.Trim(), out number) || number < 1 || number > choices.Count)
                        {
                            bad = true;
                            break;
                        }

                        if (!picked.Contains(choices[number - 1]))
                        {
                            picked.Add(choices[number - 1]);
                        }
                    }

                    if (!bad)
                    {
                        return picked;
                    }

                    Console.WriteLine("  请输入 1-" + choices.Count + " 的编号，用逗号分隔");
                }
            }

            if (choices.Count == 0)
            {
                return new List<string>();
            }

            int selected = 0;
            var marked = new HashSet<int>();
            string notice = null;
            int top;
            try
            {
                top = Console.CursorTop;
            }
            catch (Exception)
            {
                return null;
            }

            Console.ForegroundColor = ConsoleColor.Red;
            Console.Write("▌ ");
            Console.ResetColor();
            Console.ForegroundColor = ConsoleColor.Gray;
            Console.WriteLine(title);
            Console.ResetColor();

            try
            {
                while (true)
                {
                    int viewport = Math.Min(choices.Count, 10);
                    int first = 0;
                    if (selected >= viewport)
                    {
                        first = selected - viewport + 1;
                    }

                    for (int row = 0; row < viewport; row++)
                    {
                        int i = first + row;
                        MenuSetCursor(0, top + 1 + row);
                        bool on = marked.Contains(i);
                        if (i == selected)
                        {
                            Console.BackgroundColor = ConsoleColor.Red;
                            Console.ForegroundColor = ConsoleColor.White;
                            Console.Write((on ? "  [x] " : "  [ ] ") + choices[i]);
                            Console.ResetColor();
                        }
                        else
                        {
                            Console.ForegroundColor = on ? ConsoleColor.White : ConsoleColor.Gray;
                            Console.Write((on ? "  [x] " : "  [ ] ") + choices[i]);
                            Console.ResetColor();
                        }

                        Console.Write("\x1b[K");
                    }

                    MenuSetCursor(0, top + 1 + viewport);
                    Console.ForegroundColor = notice != null ? ConsoleColor.Yellow : ConsoleColor.DarkGray;
                    Console.Write(notice ?? ("  ↑↓ 移动  空格 勾选  Enter 确认  Esc/B 取消（已选 " + marked.Count + " 项" +
                                  (choices.Count > viewport ? "，第 " + (first + 1) + "-" + (first + viewport) + " / " + choices.Count + " 项" : "") + "）"));
                    Console.ResetColor();
                    Console.Write("\x1b[K");

                    ConsoleKeyInfo key = Console.ReadKey(true);
                    if (Tui.CancelRequested || key.KeyChar == '\u0003')
                    {
                        Console.WriteLine();
                        return null;
                    }

                    if (key.Key == ConsoleKey.UpArrow)
                    {
                        selected = (selected - 1 + choices.Count) % choices.Count;
                    }
                    else if (key.Key == ConsoleKey.DownArrow)
                    {
                        selected = (selected + 1) % choices.Count;
                    }
                    else if (key.Key == ConsoleKey.Spacebar)
                    {
                        notice = null;
                        if (!marked.Remove(selected))
                        {
                            marked.Add(selected);
                        }
                    }
                    else if (key.Key == ConsoleKey.Enter)
                    {
                        if (requireSelection && marked.Count == 0)
                        {
                            notice = "  还没有勾选任何类别：↑↓ 移动，空格勾选，再按 Enter 确认；Esc 返回";
                            continue;
                        }

                        Console.WriteLine();
                        return marked.OrderBy(i => i).Select(i => choices[i]).ToList();
                    }
                    else if (key.Key == ConsoleKey.Escape || key.KeyChar == 'b' || key.KeyChar == 'B')
                    {
                        Console.WriteLine();
                        return null;
                    }
                }
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static bool ConfirmPrompt(string message, bool defaultValue)
        {
            if (!ScriptMode)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.Write("▌ ");
                Console.ResetColor();
                Console.Write(message + (defaultValue ? " [Y/n]" : " [y/N]") + "  (b 返回菜单): ");
                try
                {
                    while (true)
                    {
                        string line = Console.ReadLine();
                        if (line == null)
                        {
                            return false;
                        }

                        string answer = line.Trim().ToLowerInvariant();
                        if (answer == "b" || answer == "返回")
                        {
                            return false;
                        }

                        if (answer.Length == 0)
                        {
                            return defaultValue;
                        }

                        if (answer == "y" || answer == "yes" || answer == "是" || answer == "1")
                        {
                            return true;
                        }

                        if (answer == "n" || answer == "no" || answer == "否" || answer == "0")
                        {
                            return false;
                        }

                        Console.Write("请输入 y / n（b 返回菜单）: ");
                    }
                }
                catch (InvalidOperationException)
                {
                    return defaultValue;
                }
            }

            string scriptAnswer = NextScript(message).ToLowerInvariant();
            return scriptAnswer.StartsWith("y") || scriptAnswer == "是" || scriptAnswer == "1";
        }

        private static string TextPromptInput(string message, string defaultValue, bool allowEmpty)
        {
            if (!ScriptMode)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.Write("▌ ");
                Console.ResetColor();
                Console.Write(message);
                if (!string.IsNullOrEmpty(defaultValue))
                {
                    Console.ForegroundColor = ConsoleColor.DarkGray;
                    Console.Write("（默认 " + defaultValue + "）");
                    Console.ResetColor();
                }

                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.Write("  [b 返回菜单]");
                Console.ResetColor();
                Console.Write("\n  > ");
                try
                {
                    string line = Console.ReadLine();
                    if (line == null)
                    {
                        return null;
                    }

                    line = line.Trim();
                    if (line.Equals("b", StringComparison.OrdinalIgnoreCase) || line == "返回")
                    {
                        return null;
                    }

                    if (line.Length == 0)
                    {
                        return defaultValue ?? (allowEmpty ? "" : defaultValue);
                    }

                    return line.Trim('"');
                }
                catch (InvalidOperationException)
                {
                    return defaultValue;
                }
            }

            string answer = NextScript(message);
            return answer == "空" ? string.Empty : answer;
        }

        private static void MenuSetCursor(int left, int top)
        {
            try
            {
                Console.SetCursorPosition(Math.Max(0, left), Math.Max(0, top));
            }
            catch (Exception)
            {
            }
        }

        /// <summary>快速安装用：在 versions 下取一个不冲突的默认实例名。</summary>
        private static string NextInstanceName(string gameDir, string baseName)
        {
            string candidate = baseName;
            int suffix = 1;
            while (Directory.Exists(Path.Combine(gameDir, "versions", candidate)))
            {
                suffix++;
                candidate = baseName + "-" + suffix;
            }

            return candidate;
        }

        private static async Task<string> InstallActionAsync(string gameDir)
        {
            var config = AppConfig.Load();
            if (ScriptMode)
            {
                return await InstallScriptedAsync(gameDir, config).ConfigureAwait(false);
            }

            Ui.Phase("安装到新目录");
            string installMode = SelectPrompt("选择安装方式:", new[]
            {
                "快速安装（推荐）· 默认实例名 · 稳定版 · 用已保存下载源",
                "自定义安装 · 自己选实例名 / 来源 / 下载方式",
                "返回菜单"
            });
            if (installMode == null || installMode == "返回菜单")
            {
                return gameDir;
            }

            if (installMode.StartsWith("快速", StringComparison.Ordinal))
            {
                Ui.Step(1, 2, "游戏目录");
                Ui.Note("会下载原版 Minecraft 26.3（约 590 MiB）和整合包（约 580 MiB），无需预装 Minecraft。");
                string quickDir = ChooseInstallDir(gameDir);
                if (quickDir == null)
                {
                    return gameDir;
                }

                string quickName = NextInstanceName(quickDir, "红石镇客户端");
                ApplySavedMirror(config);
                Environment.SetEnvironmentVariable("RSTC_RELEASE_CHANNEL", "");
                var leftovers = FindIncompleteInstallations(quickDir);
                Ui.Step(2, 2, "确认安装");
                Ui.Card("快速安装", new[]
                {
                    ("游戏目录", Markup.Escape(quickDir)),
                    ("实例", Markup.Escape(quickName)),
                    ("整合包", "在线下载稳定版"),
                    ("下载源", Markup.Escape(DescribeMirror(config))),
                    ("说明", "要改实例名或来源，请用「自定义安装」")
                });
                if (leftovers.Count > 0)
                {
                    Ui.Note("发现上次未完成的安装目录：" + string.Join("、", leftovers) + "。快速安装不会动它们，会另用新名字 " + quickName + "；要清理旧目录请用「自定义安装」。");
                }

                if (!ConfirmPrompt("开始安装？", true))
                {
                    return gameDir;
                }

                return await RunInstallAsync(quickDir, quickName, null, false, config).ConfigureAwait(false);
            }

            Ui.Step(1, 4, "游戏目录");
            Ui.Note("会下载原版 Minecraft 26.3（约 590 MiB）和整合包（约 580 MiB），无需预装 Minecraft。");
            string dir = ChooseInstallDir(gameDir);
            if (dir == null)
            {
                return gameDir;
            }

            Ui.Step(2, 4, "实例名");
            string name;
            while (true)
            {
                name = TextPromptInput("实例名（b 返回菜单）:", "红石镇客户端", false);
                if (name == null)
                {
                    return gameDir;
                }

                name = name.Trim();
                if (!PackApplier.IsSafeInstanceName(name))
                {
                    Ui.Note("实例名不合法（不能含路径分隔符、盘符或保留名）", true);
                    continue;
                }

                if (Directory.Exists(Path.Combine(dir, "versions", name)))
                {
                    if (!Installer.IsIncompleteInstallation(dir, name))
                    {
                        Ui.Note("同名实例已存在，请换一个名字，或使用「更新现有实例」", true);
                        continue;
                    }

                    string leftoverDir = Path.Combine(dir, "versions", name);
                    Ui.Note("检测到上次未完成的安装：" + name + "（实例目录里有安装中标记 " + Installer.IncompleteMarker + "，可能是上次安装中断或失败留下的）");
                    string howToFix = SelectPrompt("如何处理这个未完成的实例目录？", new[]
                    {
                        "删除这个未完成的目录，继续用这个实例名安装",
                        "保留它，换个实例名",
                        "返回菜单"
                    });
                    if (howToFix == null || howToFix == "返回菜单")
                    {
                        return gameDir;
                    }

                    if (howToFix.StartsWith("删除", StringComparison.Ordinal))
                    {
                        Ui.Card("清理未完成的实例", new[]
                        {
                            ("目录", Markup.Escape(leftoverDir)),
                            ("提醒", "只用于这个未装完的实例；目录内所有文件都会永久删除，不进备份")
                        });
                        if (ConfirmPrompt("确认删除这个未完成的目录？", false))
                        {
                            string deleteError = Installer.DeleteIncompleteInstallation(dir, name);
                            if (deleteError != null)
                            {
                                Ui.Note("删除失败：" + deleteError + "。请关闭占用该目录的程序后重试，或换个实例名。", true);
                                continue;
                            }

                            Ui.Note("已删除未完成的实例目录 " + name + "，继续安装。");
                            break;
                        }
                    }

                    continue;
                }

                break;
            }

            Ui.Step(3, 4, "整合包来源");
            string localZip = null;
            string source = SelectPrompt("请选择整合包来源:", new[]
            {
                "在线下载最新整合包（稳定版）",
                "在线下载 Beta 版（内测）",
                "使用本地 zip 文件",
                "返回菜单"
            });
            if (source == null || source == "返回菜单")
            {
                return gameDir;
            }

            bool betaChannel = source == "在线下载 Beta 版（内测）";
            if (source.StartsWith("在线下载", StringComparison.Ordinal))
            {
                Environment.SetEnvironmentVariable("RSTC_RELEASE_CHANNEL", betaChannel ? "beta" : "");
            }

            if (source == "使用本地 zip 文件")
            {
                string zipMode = SelectPrompt("选择 zip 文件:", new[]
                {
                    "浏览选择 zip 文件（Windows 选择器）",
                    "手动输入 zip 路径",
                    "返回菜单"
                });
                if (zipMode == null || zipMode == "返回菜单")
                {
                    return gameDir;
                }

                while (true)
                {
                    string zip = zipMode.StartsWith("浏览")
                        ? NativePicker.PickZipFile("")
                        : TextPromptInput("本地 zip 完整路径（可拖入文件，b 返回）:", "", true);
                    if (zip == null)
                    {
                        return gameDir;
                    }

                    zip = zip.Trim().Trim('"');
                    if (zip.Length > 0 && File.Exists(zip))
                    {
                        localZip = zip;
                        break;
                    }

                    Ui.Note("文件不存在：" + zip, true);
                }
            }
            else
            {
                Ui.Section("下载方式（远程来源）");
                while (true)
                {
                    string mode = SelectPrompt("请选择下载方式:", new[]
                    {
                        "自动测速 - 选最快的",
                        "手动选择 - 自己挑镜像",
                        "自定义镜像地址",
                        "设置 HTTP 代理（可选）",
                        "返回菜单"
                    });
                    if (mode == null || mode == "返回菜单")
                    {
                        return gameDir;
                    }

                    if (mode.StartsWith("自动测速"))
                    {
                        SetAutoMirror(config);
                        break;
                    }

                    if (mode.StartsWith("手动选择"))
                    {
                        if (ConfigureManualMirror(config))
                        {
                            break;
                        }

                        continue;
                    }

                    if (mode.StartsWith("自定义"))
                    {
                        if (ConfigureCustomMirror(config))
                        {
                            break;
                        }

                        continue;
                    }

                    ConfigureProxy(config);
                }
            }

            Ui.Step(4, 4, "确认安装");
            string sourceText = localZip != null
                ? "本地 zip：" + Path.GetFileName(localZip)
                : betaChannel ? "在线下载 Beta 版（内测）" : "在线下载稳定版";
            Ui.Card("安装确认", BuildInstallRows(dir, name, sourceText, false));

            if (!ConfirmPrompt("开始安装？", true))
            {
                return gameDir;
            }

            return await RunInstallAsync(dir, name, localZip, betaChannel, config).ConfigureAwait(false);
        }

        /// <summary>脚本模式：保持原有提问顺序（实例名 → zip → 确认），供 menu-smoke 使用。</summary>
        private static async Task<string> InstallScriptedAsync(string gameDir, AppConfig config)
        {
            string dir = gameDir;
            if (string.IsNullOrEmpty(dir))
            {
                string input = TextPromptInput("游戏目录（.minecraft，留空取消）:", "", true);
                if (string.IsNullOrWhiteSpace(input))
                {
                    return gameDir;
                }

                dir = Path.GetFullPath(input.Trim().Trim('"'));
            }

            string name = TextPromptInput("实例名:", "红石镇客户端", false);
            if (name == null)
            {
                return gameDir;
            }

            name = name.Trim();
            if (!PackApplier.IsSafeInstanceName(name))
            {
                AnsiConsole.MarkupLine("[red]实例名不合法（不能含路径分隔符、盘符或保留名）[/]");
                return gameDir;
            }

            if (Directory.Exists(Path.Combine(dir, "versions", name)))
            {
                if (Installer.IsIncompleteInstallation(dir, name))
                {
                    AnsiConsole.MarkupLine("[red]上次安装未完成（存在安装中标记 " + Installer.IncompleteMarker + "）: " + Markup.Escape(Path.Combine(dir, "versions", name)) + "；请删除该目录后重试，或在交互菜单的「安装到新目录」里清理[/]");
                }
                else
                {
                    AnsiConsole.MarkupLine("[red]同名实例已存在，请换一个名字，或使用「更新现有实例」[/]");
                }

                return gameDir;
            }

            string localZipInput = TextPromptInput("本地整合包 zip（留空=在线下载最新）:", "", true);
            if (localZipInput == null)
            {
                return gameDir;
            }

            string localZip = string.IsNullOrWhiteSpace(localZipInput) ? null : localZipInput.Trim().Trim('"');
            string sourceText = localZip != null ? "本地 zip：" + Path.GetFileName(localZip) : "在线下载稳定版";
            Ui.Card("安装确认", BuildInstallRows(dir, name, sourceText, true));
            if (!ConfirmPrompt("开始安装？", true))
            {
                return gameDir;
            }

            return await RunInstallAsync(dir, name, localZip, false, config).ConfigureAwait(false);
        }

        private static (string Label, string ValueMarkup)[] BuildInstallRows(string dir, string name, string sourceText, bool scriptMode)
        {
            var javas = JavaDetector.Detect(dir);
            bool javaOk = javas.Any(j => j.MajorVersion >= RequiredJava);
            bool local = sourceText.StartsWith("本地 zip", StringComparison.Ordinal);
            var rows = new List<(string Label, string ValueMarkup)>
            {
                ("游戏目录", Markup.Escape(dir)),
                ("实例名", Markup.Escape(name)),
                ("整合包来源", Markup.Escape(sourceText)),
                ("安装内容", "原版 26.3 + 整合包；无需预装 Minecraft"),
                ("代理", NetworkConfig.ProxyUrl == null
                    ? "跟随系统代理"
                    : NetworkConfig.ProxyUrl.Length == 0
                        ? "直连（不使用代理）"
                        : Markup.Escape(NetworkConfig.ProxyUrl)),
                ("Java", javaOk
                    ? "[green]Java " + RequiredJava + " 已就绪[/]"
                    : "[yellow]未检测到 Java " + RequiredJava + "（安装可继续，启动前需自行安装）[/]")
            };
            if (!local)
            {
                rows.Insert(5, ("下载源", PackFetcher.PreferredMirror == -2
                    ? "自定义 " + Markup.Escape((PackFetcher.CustomMirror ?? "").Trim())
                    : PackFetcher.PreferredMirror >= 0
                        ? Markup.Escape(PackFetcher.MirrorNames[PackFetcher.PreferredMirror])
                        : "自动测速（选最快的）"));
            }

            return rows.ToArray();
        }

        private static async Task<string> RunInstallAsync(string dir, string name, string localZip, bool betaChannel, AppConfig config)
        {
            Ui.Note("开始安装…（下载量较大，可 Ctrl+C 取消；中断后重跑会复用已下载文件）");
            int code = await Installer.InstallFlowAsync(dir, name, localZip, betaChannel).ConfigureAwait(false);
            if (code == 0)
            {
                config.LastGameDir = dir;
                config.LastInstance = name;
                config.Save();
            }

            return dir;
        }

        /// <summary>交互式选择安装目录；新目录会问“直接使用，还是在其下新建 .minecraft”。Esc/B 返回。</summary>
        private static string ChooseInstallDir(string current)
        {
            while (true)
            {
                var options = new List<string>();
                if (!string.IsNullOrEmpty(current))
                {
                    options.Add("使用已检测到的 .minecraft：" + current);
                }

                options.Add("浏览文件夹（Windows 选择器）");
                options.Add("手动输入目录路径");
                options.Add("返回菜单");

                string choice = SelectPrompt("选择游戏目录（.minecraft）:", options);
                if (choice == null || choice == "返回菜单")
                {
                    return null;
                }

                string picked;
                if (choice.StartsWith("使用已检测"))
                {
                    picked = current;
                }
                else if (choice.StartsWith("浏览"))
                {
                    picked = NativePicker.PickFolder(current);
                }
                else
                {
                    picked = TextPromptInput("输入目录路径（b 返回）:", "", true);
                    if (picked == null)
                    {
                        continue;
                    }
                }

                if (string.IsNullOrWhiteSpace(picked))
                {
                    continue;
                }

                try
                {
                    picked = Path.GetFullPath(picked.Trim().Trim('"')).TrimEnd('\\');
                }
                catch (Exception)
                {
                    Ui.Note("路径格式不正确", true);
                    continue;
                }

                string finalPath = picked;
                string leaf = Path.GetFileName(picked);
                if (!string.Equals(leaf, ".minecraft", StringComparison.OrdinalIgnoreCase))
                {
                    string mode = SelectPrompt("目录：" + picked, new[]
                    {
                        "在该目录下新建 .minecraft（推荐）",
                        "直接使用该目录作为 .minecraft",
                        "返回"
                    });
                    if (mode == null || mode == "返回")
                    {
                        continue;
                    }

                    if (mode.StartsWith("在该目录下"))
                    {
                        finalPath = Path.Combine(picked, ".minecraft");
                    }
                }

                if (!Directory.Exists(finalPath))
                {
                    if (!ConfirmPrompt("目录还不存在，安装时创建：" + finalPath + "？", true))
                    {
                        continue;
                    }

                    return finalPath;
                }

                bool isEmpty = !Directory.EnumerateFileSystemEntries(finalPath).Any();
                bool looksLikeMc = Directory.Exists(Path.Combine(finalPath, "versions")) ||
                                   File.Exists(Path.Combine(finalPath, "options.txt"));
                if (!isEmpty && !looksLikeMc &&
                    !ConfirmPrompt("该目录非空且不是 .minecraft，安装会写入客户端文件，继续？", false))
                {
                    continue;
                }

                return finalPath;
            }
        }

        private static void HandleUnfinishedJournals(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
            {
                return;
            }

            string versions = Path.Combine(gameDir, "versions");
            if (!Directory.Exists(versions))
            {
                return;
            }

            foreach (string journalPath in Directory.EnumerateFiles(versions, ".rstc-journal.json", SearchOption.AllDirectories))
            {
                try
                {
                    var root = JsonNode.Parse(File.ReadAllText(journalPath, Encoding.UTF8)) as JsonObject;
                    string status = root?["status"]?.GetValue<string>() ?? "";
                    if (!string.Equals(status, "writing", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string instance = Path.GetFileName(Path.GetDirectoryName(journalPath));
                    AnsiConsole.MarkupLine("[yellow]检测到实例 " + Markup.Escape(instance) +
                                           " 有未完成更新（journal=" + Markup.Escape(status) + "）[/]");
                    string pick = SelectPrompt("是否回滚到更新前状态？", new[] { "回滚", "暂时忽略" });
            if (pick == null)
            {
                return;
            }
                    if (pick == "回滚")
                    {
                        PackApplier.Rollback(gameDir, instance);
                    }
                }
                catch (FlowFailureException)
                {
                    // 脚本输入错误/耗尽必须上抛，不能被吞掉导致后续输入错位
                    throw;
                }
                catch (Exception)
                {
                }
            }
        }

        private static async Task UpdateActionAsync(string gameDir)
        {
            var config = AppConfig.Load();
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
            {
                AnsiConsole.MarkupLine("[yellow]未定位游戏目录[/]");
                return;
            }

            Ui.Step(1, 3, "选择更新实例");
            string instance = ResolveInstance(gameDir, config, "选择要更新的实例:");
            if (string.IsNullOrEmpty(instance))
            {
                AnsiConsole.MarkupLine("[yellow]未找到已安装实例，请先用「安装到新目录」[/]");
                return;
            }

            config.LastInstance = instance;
            config.Save();

            Ui.Step(2, 3, "检查更新");
            UpdateCheck check = await UpdaterFlow.CheckAsync(gameDir, instance).ConfigureAwait(false);
            Ui.Card("更新检查", new[]
            {
                ("实例", Markup.Escape(instance)),
                ("本地版本", Markup.Escape(check.LocalVersion ?? "未知")),
                ("本地 MC", Markup.Escape(check.LocalMinecraft ?? "未知")),
                ("远端版本", Markup.Escape(check.RemoteVersion ?? "未知") +
                             (check.RemoteTag == null ? "" : "（" + Markup.Escape(check.RemoteTag) + "）")),
                ("结论", Markup.Escape(check.Message ?? (check.UpdateAvailable ? "有新版本" : "已是最新")))
            });

            if (check.LocalInstanceMissing || !check.UpdateAvailable)
            {
                return;
            }

            if (!ConfirmPrompt("下载并更新到 " + (check.RemoteVersion ?? "新版本") + "？", true))
            {
                return;
            }

            PreparedUpdate prepared;
            try
            {
                prepared = await UpdaterFlow.PrepareAsync(new UpdateOptions
                {
                    GameDir = gameDir,
                    Instance = instance
                }).ConfigureAwait(false);
            }
            catch (FlowFailureException ex)
            {
                AnsiConsole.MarkupLine("[red]" + Markup.Escape(ex.Message) + "[/]");
                return;
            }

            if (prepared == null || prepared.UpToDate)
            {
                return;
            }

            Ui.Step(3, 3, "确认并执行");
            var keep = new List<string>();
            long plannedDeleteBytes = 0;
            foreach (string rel in prepared.Plan.Deletes)
            {
                try
                {
                    string full = Path.Combine(gameDir, "versions", instance, rel.Replace('/', Path.DirectorySeparatorChar));
                    var info = new FileInfo(full);
                    if (info.Exists)
                    {
                        plannedDeleteBytes += info.Length;
                    }
                }
                catch (Exception)
                {
                    // 统计失败不影响计划：按 0 字节显示，真正删除仍走备份 + 校验。
                }
            }

            Ui.Card("更新计划", new[]
            {
                ("写入", prepared.Plan.Writes.Count + " 个（新增 " + prepared.Plan.NewFiles.Count + "，覆盖 " + prepared.Plan.Overwrites.Count + "）"),
                ("内容未变", prepared.Plan.Reused + " 个（不重写）"),
                ("包内不带", prepared.Plan.Deletes.Count + " 个本地文件，共 " + FileSizeText(plannedDeleteBytes)),
                ("受保护", "存档、截图、日志、设置等不会被删除"),
                ("同名冲突", prepared.Plan.Conflicts.Count + " 个（options.txt / servers.dat 另行确认）")
            });

            var toDelete = new List<string>();
            if (prepared.Plan.Deletes.Count > 0)
            {
                Ui.Note("以下文件不在新整合包中，可能是旧版本遗留，也可能是你自己添加的。默认全部保留，只有勾选的文件才会删除。");
                var chosen = MultiSelectPrompt("勾选要在更新时删除的本地文件（不勾选 = 全部保留）", prepared.Plan.Deletes);
                if (chosen == null)
                {
                    UpdaterFlow.CleanupZip(prepared);
                    return;
                }

                toDelete.AddRange(chosen);
                keep.AddRange(prepared.Plan.Deletes.Where(d => !chosen.Contains(d)));
            }

            long deleteBytes = 0;
            foreach (string rel in toDelete)
            {
                try
                {
                    string full = Path.Combine(gameDir, "versions", instance, rel.Replace('/', Path.DirectorySeparatorChar));
                    var info = new FileInfo(full);
                    if (info.Exists)
                    {
                        deleteBytes += info.Length;
                    }
                }
                catch (Exception)
                {
                }
            }

            string optionsMode = "keep";
            string serversMode = "keep";
            if (prepared.Plan.Conflicts.Any(c => string.Equals(c, "options.txt", StringComparison.OrdinalIgnoreCase)))
            {
                string pick = SelectPrompt("options.txt 与包内不同，采用哪个？", new[] { "保留我的", "用包里的" });
                if (pick == null)
                {
                    UpdaterFlow.CleanupZip(prepared);
                    return;
                }

                optionsMode = pick == "用包里的" ? "pack" : "keep";
            }

            if (prepared.Plan.Conflicts.Any(c => string.Equals(c, "servers.dat", StringComparison.OrdinalIgnoreCase)))
            {
                string pick = SelectPrompt("servers.dat 与包内不同，采用哪个？", new[] { "保留我的", "用包里的" });
                if (pick == null)
                {
                    UpdaterFlow.CleanupZip(prepared);
                    return;
                }

                serversMode = pick == "用包里的" ? "pack" : "keep";
            }

            Ui.Card("更新确认", new[]
            {
                ("保留不动", prepared.Plan.Deletes.Count - toDelete.Count + " 个本地文件" + (toDelete.Count == 0 ? "（全部保留）" : "")),
                ("将被删除", toDelete.Count == 0 ? "无" : toDelete.Count + " 个，共 " + FileSizeText(deleteBytes)),
                ("删除前", toDelete.Count == 0 ? "无文件删除" : "先备份到 rstc-backup，失败时回滚"),
                ("options.txt", optionsMode == "pack" ? "采用包内版本" : "保留本地版本"),
                ("servers.dat", serversMode == "pack" ? "采用包内版本" : "保留本地版本")
            });

            string confirmMessage = "确认执行更新？" +
                (toDelete.Count == 0 ? "不会删除本地文件" : "将删除 " + toDelete.Count + " 个本地文件（" + FileSizeText(deleteBytes) + "）");
            if (!ConfirmPrompt(confirmMessage, toDelete.Count == 0))
            {
                UpdaterFlow.CleanupZip(prepared);
                return;
            }

            int code = UpdaterFlow.ApplyPrepared(prepared, keep, optionsMode, serversMode);
            if (code != 0)
            {
                AnsiConsole.MarkupLine("[red]更新失败（exit " + code + "）[/]");
            }
        }

        private static string FileSizeText(long bytes)
        {
            if (bytes < 1024)
            {
                return bytes + " B";
            }

            if (bytes < 1048576)
            {
                return (bytes / 1024.0).ToString("F1") + " KiB";
            }

            return (bytes / 1048576.0).ToString("F1") + " MiB";
        }

        private static void MigrateAction(string gameDir)
        {
            var config = AppConfig.Load();
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
            {
                AnsiConsole.MarkupLine("[yellow]未定位游戏目录[/]");
                return;
            }

            Ui.Step(1, 4, "选择目标实例");
            var instances = FindInstances(gameDir);
            string target = null;
            if (!string.IsNullOrEmpty(config.LastInstance) && instances.Contains(config.LastInstance))
            {
                target = config.LastInstance;
            }

            if (target == null && instances.Count == 1)
            {
                target = instances[0];
            }

            if (target == null)
            {
                target = ResolveInstance(gameDir, config, "选择迁移目标实例:");
            }

            if (string.IsNullOrEmpty(target))
            {
                AnsiConsole.MarkupLine("[yellow]未找到目标实例，请先安装[/]");
                return;
            }

            config.LastInstance = target;
            config.Save();
            string targetDir = Path.Combine(gameDir, "versions", target);

            Ui.Step(2, 4, "选择旧实例来源");
            var candidates = Migration.DiscoverSources(gameDir, target);
            string lastSource = config.LastMigrateSource;
            if (!string.IsNullOrWhiteSpace(lastSource) && Directory.Exists(lastSource))
            {
                foreach (var item in Migration.ResolveSources(lastSource, gameDir))
                {
                    if (!SamePath(item.Dir, targetDir) && !candidates.Any(c => SamePath(c.Dir, item.Dir)))
                    {
                        candidates.Add(item);
                    }
                }
            }

            // 标签必须带路径：两个同名实例（或外部与本地各一个）不能共用一行文字，否则会把来源选错。
            var labels = candidates.Select(c => (c.IsExternal ? "外部: " : "") + c.Name + " — " + c.Dir).ToList();
            const string browseLabel = "浏览文件夹…";
            const string manualLabel = "手动输入路径…";
            labels.Add(browseLabel);
            labels.Add(manualLabel);
            labels.Add("返回菜单");

            MigrationSource source = null;
            while (source == null)
            {
                string picked = SelectPrompt("选择要迁移的旧实例:", labels);
                if (picked == null || picked == "返回菜单")
                {
                    return;
                }

                if (picked == browseLabel)
                {
                    string folder = NativePicker.PickFolder(gameDir);
                    source = ChooseSourceFromPath(folder, targetDir, gameDir);
                }
                else if (picked == manualLabel)
                {
                    string path = TextPromptInput("输入旧实例或客户端文件夹（含 .minecraft；b 返回）:", null, false);
                    source = ChooseSourceFromPath(path, targetDir, gameDir);
                }
                else
                {
                    int pickedIndex = labels.IndexOf(picked);
                    source = pickedIndex >= 0 && pickedIndex < candidates.Count ? candidates[pickedIndex] : null;
                }

                if (source != null && SamePath(source.Dir, targetDir))
                {
                    Ui.Note("来源与目标实例相同，请选择其他实例。", true);
                    source = null;
                }

                // 路径无效、只有目标自身或取消浏览时停在本步骤重新选择，不再整段退回主菜单重来。
            }

            config.LastMigrateSource = source.Dir;
            config.Save();

            Ui.Step(3, 4, "迁移内容与同名文件");
            List<CategoryStat> stats;
            try
            {
                stats = WithLoading("正在扫描可迁移内容…", progress =>
                    Migration.Analyze(source, targetDir, Migration.Categories, progress));
            }
            catch (Exception ex)
            {
                Ui.Note("扫描迁移内容失败: " + ex.Message, true);
                return;
            }

            var scanErrors = stats.SelectMany(s => s.Errors).ToList();
            if (scanErrors.Count > 0)
            {
                // 扫描出错时不能把“读不到”当成“没有文件”继续迁移：先停下，原样保留来源与目标。
                Ui.Note("有 " + scanErrors.Count + " 项内容无法读取或属于联接/符号链接，未写入任何文件：", true);
                foreach (var error in scanErrors.Take(3))
                {
                    Ui.Note(error);
                }

                return;
            }

            var categoryLabels = stats.Select(s => ScriptMode
                ? s.Category.Name
                : s.Category.Name + " · " + s.Files + " 文件 / " + (s.Bytes / 1048576.0).ToString("F1") + " MiB" +
                  (s.Existing > 0 ? " · 同名 " + s.Existing : "")).ToList();

            List<Migration.Category> chosen;
            // 在这里先复述来源、目标的完整路径，避免用户只看类别数字就按下一步。
            // 脚本模式也打印该卡片，让回归能核对用户实际看到的预览内容。
            var contentRows = new List<(string Label, string ValueMarkup)>
            {
                ("来源实例", Markup.Escape(source.Name + (source.IsExternal ? "（外部目录）" : ""))),
                ("来源路径", Markup.Escape(source.Dir)),
                ("目标实例", Markup.Escape(target)),
                ("目标路径", Markup.Escape(targetDir))
            };
            contentRows.AddRange(stats.Select(s => (s.Category.Name,
                s.Files + " 个文件 / " + (s.Bytes / 1048576.0).ToString("F1") + " MiB" +
                (s.Existing > 0 ? "，目标同名 " + s.Existing + " 个" : ""))));
            Ui.Card("可迁移内容", contentRows);

            if (ScriptMode)
            {
                var names = MultiPrompt("选择要迁移的类别（类别内全选）:", categoryLabels);
                chosen = stats.Where(s => names.Any(n => n.StartsWith(s.Category.Name, StringComparison.Ordinal)))
                    .Select(s => s.Category).ToList();
            }
            else
            {
                while (true)
                {
                    string scope = SelectPrompt("迁移内容:", new[]
                    {
                        "全部迁移（推荐，含 Distant Horizons 缓存）",
                        "自定义选择类别",
                        "返回菜单"
                    });
                    if (scope == null || scope == "返回菜单")
                    {
                        return;
                    }

                    if (scope.StartsWith("全部", StringComparison.Ordinal))
                    {
                        chosen = Migration.Categories.ToList();
                        break;
                    }

                    var names = MultiSelectPrompt("选择要迁移的类别（类别内全选）", categoryLabels, true);
                    if (names == null)
                    {
                        // Esc/B 从类别选择返回上一步“迁移内容”，不退出整个向导。
                        continue;
                    }

                    chosen = stats.Where(s => names.Any(n => n.StartsWith(s.Category.Name, StringComparison.Ordinal)))
                        .Select(s => s.Category).ToList();
                    break;
                }
            }

            if (chosen.Count == 0)
            {
                Ui.Note("没有选择任何类别，已取消。");
                return;
            }

            // 复用上面扫描出的统计，不重复长时间扫描；加载提示已经覆盖完整扫描。
            var chosenKeys = new HashSet<string>(chosen.Select(c => c.Key), StringComparer.OrdinalIgnoreCase);
            var chosenStats = stats.Where(s => chosenKeys.Contains(s.Category.Key)).ToList();
            int files = chosenStats.Sum(s => s.Files);
            long bytes = chosenStats.Sum(s => s.Bytes);
            int conflicts = chosenStats.Sum(s => s.Existing);
            if (files == 0)
            {
                Ui.Note("所选类别在来源实例中没有文件，已取消。", true);
                return;
            }

            ConflictMode mode = ConflictMode.Backup;
            if (conflicts > 0 && !ScriptMode)
            {
                string policy = SelectPrompt("目标已有 " + conflicts + " 个同名文件，怎么处理:", new[]
                {
                    "覆盖前备份（推荐）· 可回滚",
                    "跳过同名文件 · 只补缺失",
                    "停止迁移 · 不写任何文件",
                    "返回菜单"
                });
                if (policy == null || policy == "返回菜单")
                {
                    return;
                }

                if (policy.StartsWith("跳过", StringComparison.Ordinal))
                {
                    mode = ConflictMode.Skip;
                }
                else if (policy.StartsWith("停止", StringComparison.Ordinal))
                {
                    mode = ConflictMode.Abort;
                }
            }

            Ui.Step(4, 4, "确认并迁移");
            string modeText = mode == ConflictMode.Backup ? "覆盖前备份" : mode == ConflictMode.Skip ? "跳过同名" : "发现同名就停止";
            long backupBytes = mode == ConflictMode.Backup ? chosenStats.Sum(s => s.ExistingBytes) : 0;
            Ui.Card("迁移确认", new[]
            {
                ("来源", Markup.Escape(source.IsExternal ? source.Name + "（外部目录）" : source.Name)),
                ("来源路径", Markup.Escape(source.Dir)),
                ("目标实例", Markup.Escape(target)),
                ("目标路径", Markup.Escape(targetDir)),
                ("类别", Markup.Escape(string.Join("、", chosen.Select(c => c.Name)))),
                ("文件数", files + " 个"),
                ("预计大小", (bytes / 1048576.0).ToString("F1") + " MiB"),
                ("同名文件", conflicts > 0 ? "[yellow]" + conflicts + " 个（" + modeText + "）[/]" : "无"),
                ("备份占用", backupBytes > 0 ? (backupBytes / 1048576.0).ToString("F1") + " MiB（先备份再覆盖）" : "无")
            });
            if (!CheckFreeSpace(targetDir, bytes + backupBytes))
            {
                return;
            }

            if (!ConfirmPrompt("开始迁移？（来源实例只读，不改动）", true))
            {
                return;
            }

            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                long lastPaint = -1000;
                bool ok = Migration.Run(source, targetDir, chosen, mode,
                    () => Tui.CancelRequested,
                    (done, total, doneFiles, totalFiles, current) =>
                    {
                        if (ScriptMode || Console.IsOutputRedirected)
                        {
                            return;
                        }

                        long now = watch.ElapsedMilliseconds;
                        if (now - lastPaint < 80)
                        {
                            return;
                        }

                        lastPaint = now;
                        ProgressLine.DrawTransfer("迁移", done, total, doneFiles, totalFiles, current, watch.Elapsed);
                    },
                    out MigrationReport report);
                ProgressLine.Clear();
                if (ok)
                {
                    Ui.Card("迁移完成", new[]
                    {
                        ("来源", Markup.Escape(source.Name)),
                        ("来源路径", Markup.Escape(source.Dir)),
                        ("目标实例", Markup.Escape(target)),
                        ("目标路径", Markup.Escape(targetDir)),
                        ("文件数", report.Files + " 个"),
                        ("大小", (report.Bytes / 1048576.0).ToString("F1") + " MiB"),
                        ("耗时", report.Elapsed),
                        ("跳过", (report.SkippedIdentical + report.SkippedExisting) + " 个"),
                        ("校验", report.Verified + " / " + report.Files + " 个通过（≤8 MiB 比 SHA-256，大文件比大小）"),
                        ("备份", report.BackedUp > 0 ? report.BackedUp + " 个 / rstc-backup/migrate_*" : "无")
                    });
                    Ui.Note("来源实例未改动；迁移报告：" + (report.ReportPath ?? "未写入"));
                }
                else if (report.Cancelled)
                {
                    Ui.Card("迁移已取消", new[]
                    {
                        ("说明", report.RolledBack ? "已回滚本次写入" : "回滚未完全成功"),
                        ("处理", Markup.Escape(report.Message ?? ""))
                    });
                    if (!report.RolledBack && report.BackedUp > 0 && !string.IsNullOrEmpty(report.BackupRoot) && Directory.Exists(report.BackupRoot))
                    {
                        Ui.Note("备份保留在：" + report.BackupRoot);
                    }
                }
                else
                {
                    Ui.Card("迁移未完成", new[]
                    {
                        ("原因", Markup.Escape(report.Message ?? "未知")),
                        ("处理", report.RolledBack
                            ? "已回滚本次写入，来源实例未改动；目标实例保持迁移前状态"
                            : "回滚未完全成功：请勿启动目标实例，按备份目录人工核对")
                    });
                    if (report.BackedUp > 0 && !string.IsNullOrEmpty(report.BackupRoot) && Directory.Exists(report.BackupRoot))
                    {
                        Ui.Note("备份保留在：" + report.BackupRoot);
                    }
                }
            }
            catch (Exception ex)
            {
                ProgressLine.Clear();
                Ui.Card("迁移失败", new[]
                {
                    ("异常", Markup.Escape(ex.GetType().Name)),
                    ("信息", Markup.Escape(ex.Message))
                });
            }
        }

        /// <summary>交互式执行耗时扫描：转轮与已发现文件数原地刷新；完成后清理该行。脚本/重定向时不绘制。</summary>
        private static T WithLoading<T>(string label, Func<Action<int>, T> work)
        {
            if (ScriptMode || Console.IsOutputRedirected)
            {
                return work(_ => { });
            }

            int seen = 0;
            var task = Task.Run(() => work(n => Volatile.Write(ref seen, n)));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int frame = 0;
            try
            {
                while (!task.IsCompleted)
                {
                    ProgressLine.DrawLoading(label, frame++, watch.Elapsed, Volatile.Read(ref seen));
                    Thread.Sleep(120);
                }
            }
            finally
            {
                ProgressLine.Clear();
            }

            return task.GetAwaiter().GetResult();
        }

        /// <summary>
        /// 把用户给的路径解析成旧实例：选中的是游戏目录时，versions 下的每个版本目录都要列出来让用户
        /// 明确选择（包括没有玩家数据的版本），不再凭“唯一候选”自动决定来源；只有直接选中某个实例目录才直接采用。
        /// </summary>
        private static MigrationSource ChooseSourceFromPath(string path, string targetDir, string gameDir)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            string chosenDir = null;
            try
            {
                chosenDir = Migration.NormalizeDir(path);
            }
            catch (Exception)
            {
            }

            // includeEmptyVersions：带玩家数据的“唯一候选”也不能跳过选择；列出所有版本目录（含只有 json/jar 的）。
            var resolved = Migration.ResolveSources(path, gameDir, includeEmptyVersions: true);
            if (resolved.Count == 0)
            {
                Ui.Note("该路径下没有找到可迁移实例。请选择客户端文件夹（含 .minecraft）、.minecraft、versions 或实例目录。", true);
                return null;
            }

            resolved = resolved.Where(s => !SamePath(s.Dir, targetDir)).ToList();
            if (resolved.Count == 0)
            {
                Ui.Note("该路径只包含目标实例自身，已取消。", true);
                return null;
            }

            // 只有用户直接指向了某个实例目录，才视为他已经选定；选的是父目录（哪怕只有一个候选）都必须展示列表。
            if (resolved.Count == 1 && chosenDir != null && SamePath(chosenDir, resolved[0].Dir) && resolved[0].HasPlayerData)
            {
                return resolved[0];
            }

            // 选了上一级目录时，先把范围缩小到具体客户端，避免一屏列出几十个历史实例。
            // 先排除没有任何带玩家数据版本的客户端（选了也没东西可迁）。
            var groups = resolved
                .GroupBy(s => (s.Root ?? "").TrimEnd('\\', '/'), StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Any(s => s.HasPlayerData))
                .ToList();
            if (groups.Count == 0)
            {
                Ui.Note("该路径下找到了 " + resolved.Count + " 个版本目录，但都没有可迁移的玩家数据（需要 options.txt、saves 或 mods）。", true);
                return null;
            }

            if (groups.Count > 1)
            {
                var rootLabels = groups.Select(g => ClientRootName(g.Key)).ToList();
                bool duplicated = rootLabels.Distinct(StringComparer.OrdinalIgnoreCase).Count() != rootLabels.Count;
                if (duplicated)
                {
                    rootLabels = groups.Select(g => ClientRootName(g.Key) + " — " + g.Key).ToList();
                }

                string rootPick = SelectPrompt("该目录下有多个客户端，选择要迁移的客户端:", rootLabels);
                if (rootPick == null)
                {
                    return null;
                }

                resolved = groups[rootLabels.IndexOf(rootPick)].ToList();
            }
            else
            {
                resolved = groups[0].ToList();
            }

            // 绝不能少列无玩家数据的版本目录，否则用户会以为只有自动选中的那个实例。
            // “返回上一步”同时保证选项数 ≥ 2，避免 SelectPrompt 对单选项静默返回。
            const string backLabel = "返回上一步";
            var labels = resolved.Select(s =>
            {
                string status = s.HasPlayerData ? "" : "（无玩家数据，仅版本文件）";
                return (s.IsExternal ? "外部: " : "") + s.Name + status + " — " + s.Dir;
            }).ToList();
            labels.Add(backLabel);
            string title = resolved.Count == 1
                ? "该目录下有 1 个有玩家数据的版本，请核对路径并选择要迁移的实例:"
                : "该目录下有 " + resolved.Count + " 个版本目录，请选择要迁移的实例（无玩家数据的不能作为来源）:";

            while (true)
            {
                string picked = SelectPrompt(title, labels);
                if (picked == null || picked == backLabel)
                {
                    return null;
                }

                int index = labels.IndexOf(picked);
                MigrationSource candidate = index >= 0 && index < resolved.Count ? resolved[index] : null;
                if (candidate == null)
                {
                    return null;
                }

                if (candidate.HasPlayerData)
                {
                    return candidate;
                }

                Ui.Note("「" + candidate.Name + "」没有可迁移的玩家数据（只有版本文件）。请选择有玩家数据的实例。", true);
            }
        }

        private static string ClientRootName(string root)
        {
            string trimmed = (root ?? "").TrimEnd('\\', '/');
            if (string.Equals(Path.GetFileName(trimmed), ".minecraft", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = Path.GetDirectoryName(trimmed) ?? trimmed;
            }

            string name = Path.GetFileName(trimmed);
            return string.IsNullOrEmpty(name) ? trimmed : name;
        }

        private static bool CheckFreeSpace(string targetDir, long bytes)
        {
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(targetDir));
                var drive = new DriveInfo(root);
                long free = drive.AvailableFreeSpace;
                if (bytes + 200L * 1024 * 1024 <= free)
                {
                    return true;
                }

                Ui.Note("目标磁盘剩余 " + (free / 1048576.0).ToString("F0") + " MiB，小于迁移大小 + 200 MiB 余量。", true);
                return ConfirmPrompt("空间可能不足，仍要继续？", false);
            }
            catch (Exception)
            {
                return true;
            }
        }

        private static bool SamePath(string left, string right)
        {
            if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
            {
                return false;
            }

            return string.Equals(Path.GetFullPath(left).TrimEnd('\\'), Path.GetFullPath(right).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
        }

        private static async Task SelfUpdateActionAsync()
        {
            SelfUpdateCheck check = await SelfUpdater.CheckAsync().ConfigureAwait(false);
            string sizeText = check.AssetSize > 0
                ? (check.AssetSize / 1048576.0).ToString("F1") + " MiB"
                : "未知";
            Ui.Card("更新器自更新", new[]
            {
                ("当前版本", check.Current.ToString()),
                ("最新版本", Markup.Escape(check.LatestTag ?? "未知")),
                ("安装包", Markup.Escape(check.AssetName ?? "无") + "（" + sizeText + "）"),
                ("更新说明", Markup.Escape(check.ReleaseUrl ?? "无")),
                ("结论", Markup.Escape(check.Message ?? ""))
            });

            if (!check.UpdateAvailable)
            {
                return;
            }

            Ui.Note("下载后会先校验 sha256；替换在程序退出后进行，通常 5~10 秒。");
            if (!ConfirmPrompt("下载并更新到 " + (check.LatestTag ?? "新版本") + "？", true))
            {
                return;
            }

            int code = await SelfUpdater.ApplyAsync(check).ConfigureAwait(false);
            if (code == 0)
            {
                Ui.Card("更新已准备", new[]
                {
                    ("新版本", Markup.Escape(check.LatestTag ?? "未知")),
                    ("安装包", "已下载并通过 sha256 校验"),
                    ("下一步", "程序即将退出并自动替换，通常 5~10 秒"),
                    ("重新打开", "替换完成后重新运行更新器即可")
                });
                Environment.Exit(0);
            }

            Ui.Card("自更新未完成", new[]
            {
                ("退出码", code.ToString()),
                ("处理", "旧版本保持可用，可稍后重试"),
                ("排查", "见上方错误信息，或到 GitHub Releases 手动下载")
            });
        }

        private static void RollbackAction(string gameDir)
        {
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
            {
                Ui.Card("回滚未完成更新", new[]
                {
                    ("结果", "未定位到游戏目录"),
                    ("处理", "已检查：" + Markup.Escape(gameDir ?? "(空)")),
                    ("下一步", "先在“设置”里选择 .minecraft 目录")
                });
                return;
            }

            string versions = Path.Combine(gameDir, "versions");
            var candidates = new List<(string Name, string Label, string Status)>();
            if (Directory.Exists(versions))
            {
                foreach (string journalPath in Directory.EnumerateFiles(versions, ".rstc-journal.json", SearchOption.AllDirectories))
                {
                    try
                    {
                        var root = JsonNode.Parse(File.ReadAllText(journalPath, Encoding.UTF8)) as JsonObject;
                        string status = root?["status"]?.GetValue<string>() ?? "";
                        if (string.Equals(status, "writing", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase))
                        {
                            string name = Path.GetFileName(Path.GetDirectoryName(journalPath));
                            string label = name + " · " + (string.Equals(status, "writing", StringComparison.OrdinalIgnoreCase)
                                ? "更新中断（writing）"
                                : "更新失败（failed）");
                            candidates.Add((name, label, status));
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
            }

            if (candidates.Count == 0)
            {
                Ui.Card("回滚未完成更新", new[]
                {
                    ("结果", "没有需要回滚的更新"),
                    ("已检查", Markup.Escape(versions)),
                    ("说明", "只针对中断/失败的整包更新；取消下载或已完成的更新不会留下回滚点")
                });
                return;
            }

            candidates.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            var chosen = candidates[0];
            if (candidates.Count > 1)
            {
                string label = SelectPrompt("选择要回滚的实例:", candidates.Select(c => c.Label).ToList());
                if (label == null)
                {
                    return;
                }

                chosen = candidates.First(c => c.Label == label);
            }

            string instanceDir = Path.Combine(versions, chosen.Name);
            string journalPath2 = Path.Combine(instanceDir, ".rstc-journal.json");
            var journal = JsonNode.Parse(File.ReadAllText(journalPath2, Encoding.UTF8)) as JsonObject;
            string backupRoot = journal?["backupPath"]?.GetValue<string>() ?? "(未记录)";
            int restoreCount = (journal?["overwrites"]?.AsArray().Count ?? 0) + (journal?["deletes"]?.AsArray().Count ?? 0);
            int deleteCount = journal?["newFiles"]?.AsArray().Count ?? 0;

            Ui.Step(1, 2, "回滚内容");
            Ui.Card("回滚确认", new[]
            {
                ("实例", Markup.Escape(chosen.Name)),
                ("状态", string.Equals(chosen.Status, "writing", StringComparison.OrdinalIgnoreCase) ? "更新中断（writing）" : "更新失败（failed）"),
                ("恢复文件", restoreCount + " 个（用备份覆盖回去）"),
                ("删除文件", deleteCount + " 个（更新时新增的）"),
                ("备份位置", Markup.Escape(backupRoot)),
                ("注意", "会覆盖实例中当前同名文件；备份目录本身会保留")
            });

            if (!ConfirmPrompt("现在回滚？", true))
            {
                return;
            }

            Ui.Step(2, 2, "执行回滚");
            int code = PackApplier.Rollback(gameDir, chosen.Name);
            if (code == 0)
            {
                Ui.Card("回滚完成", new[]
                {
                    ("实例", Markup.Escape(chosen.Name)),
                    ("恢复文件", restoreCount + " 个"),
                    ("删除文件", deleteCount + " 个"),
                    ("状态标记", "journal.status = rolledback"),
                    ("备份保留", Markup.Escape(backupRoot))
                });
                return;
            }

            Ui.Card("回滚未完成", new[]
            {
                ("实例", Markup.Escape(chosen.Name)),
                ("退出码", code.ToString()),
                ("处理", code == 7 ? "备份缺失或写入失败，journal 未被标记，可按上方路径人工恢复" : "journal 状态不允许自动回滚"),
                ("备份", Markup.Escape(backupRoot))
            });
        }

        private static string Settings(AppConfig config, string currentGameDir)
        {
            while (true)
            {
                string gameDir = string.IsNullOrEmpty(config.LastGameDir) ? currentGameDir : config.LastGameDir;
                string instance = string.IsNullOrEmpty(config.LastInstance) ? "(未设置)" : config.LastInstance;
                Ui.Card("设置", new[]
                {
                    ("游戏目录", Markup.Escape(gameDir ?? "(未设置)")),
                    ("默认实例", Markup.Escape(instance)),
                    ("下载源", Markup.Escape(DescribeMirror(config))),
                    ("网络代理", Markup.Escape(DescribeProxy()))
                });

                string pick = SelectPrompt("要修改什么？", new[]
                {
                    "修改游戏目录",
                    "设置默认实例",
                    "设置下载源",
                    "设置网络代理",
                    "返回菜单"
                });
                if (pick == null || pick == "返回菜单")
                {
                    return gameDir;
                }

                if (pick == "修改游戏目录")
                {
                    string full = ChooseInstallDir(gameDir);
                    if (full != null && !string.Equals(full, gameDir, StringComparison.OrdinalIgnoreCase))
                    {
                        config.LastGameDir = full;
                        config.Save();
                        Ui.Note("已保存游戏目录：" + full);
                    }

                    continue;
                }

                if (pick == "设置默认实例")
                {
                    var instances = FindInstances(gameDir);
                    var choices = instances.Select(i => i + (string.Equals(i, config.LastInstance, StringComparison.OrdinalIgnoreCase) ? "（当前默认）" : "")).ToList();
                    choices.Add("手动输入实例名");
                    choices.Add("清除默认实例");
                    choices.Add("返回");
                    string choice = SelectPrompt("选择默认实例:", choices);
                    if (choice == null || choice == "返回")
                    {
                        continue;
                    }

                    if (choice == "清除默认实例")
                    {
                        config.LastInstance = null;
                        config.Save();
                        Ui.Note("已清除默认实例，下次操作时会重新询问");
                        continue;
                    }

                    string name = choice == "手动输入实例名"
                        ? TextPromptInput("实例名（b 取消）:", "", true)
                        : choice.Replace("（当前默认）", string.Empty);
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    config.LastInstance = name.Trim();
                    config.Save();
                    Ui.Note("已保存默认实例：" + config.LastInstance);
                    continue;
                }

                if (pick == "设置下载源")
                {
                    string mode = SelectPrompt("选择下载源:", new[]
                    {
                        "自动测速 - 选最快的",
                        "手动选择 - 自己挑镜像",
                        "自定义镜像地址",
                        "返回"
                    });
                    if (mode == null || mode == "返回")
                    {
                        continue;
                    }

                    if (mode.StartsWith("自动测速"))
                    {
                        SetAutoMirror(config);
                    }
                    else if (mode.StartsWith("手动选择"))
                    {
                        ConfigureManualMirror(config);
                    }
                    else
                    {
                        ConfigureCustomMirror(config);
                    }

                    continue;
                }

                ConfigureProxy(config);
            }
        }

        private static string DescribeMirror(AppConfig config)
        {
            if (PackFetcher.PreferredMirror == -2 && !string.IsNullOrEmpty(PackFetcher.CustomMirror))
            {
                return "自定义 " + PackFetcher.CustomMirror;
            }

            int index = PackFetcher.PreferredMirror;
            if (index >= 0 && index < PackFetcher.MirrorNames.Length)
            {
                return PackFetcher.MirrorNames[index];
            }

            return "自动测速";
        }

        private static void ApplySavedMirror(AppConfig config)
        {
            if (config.MirrorIndex == -2 && !string.IsNullOrEmpty(config.CustomMirror))
            {
                PackFetcher.PreferredMirror = -2;
                PackFetcher.CustomMirror = config.CustomMirror;
                return;
            }

            if (config.MirrorIndex >= 0 && config.MirrorIndex < PackFetcher.MirrorNames.Length)
            {
                PackFetcher.PreferredMirror = config.MirrorIndex;
                PackFetcher.CustomMirror = null;
                return;
            }

            PackFetcher.PreferredMirror = -1;
            PackFetcher.CustomMirror = null;
        }

        private static string DescribeProxy()
        {
            if (NetworkConfig.ProxyUrl == null)
            {
                return "跟随系统代理";
            }

            return NetworkConfig.ProxyUrl.Length == 0 ? "直连（不使用代理）" : NetworkConfig.ProxyUrl;
        }

        private static void SetAutoMirror(AppConfig config)
        {
            PackFetcher.PreferredMirror = -1;
            PackFetcher.CustomMirror = null;
            config.MirrorIndex = -1;
            config.CustomMirror = null;
            config.Save();
            Ui.Note("已保存下载源：自动测速");
        }

        private static bool ConfigureManualMirror(AppConfig config)
        {
            var choices = PackFetcher.MirrorNames
                .Select(n => n == "GitHub 直连" ? n + "（可能需要梯子）" : n)
                .ToList();
            choices.Add("自定义");
            choices.Add("返回");
            string mirror = SelectPrompt("选择镜像:", choices);
            if (mirror == null || mirror == "返回")
            {
                return false;
            }

            if (mirror == "自定义")
            {
                return ConfigureCustomMirror(config);
            }

            int index = Array.IndexOf(PackFetcher.MirrorNames, mirror.Replace("（可能需要梯子）", string.Empty));
            if (index < 0)
            {
                return false;
            }

            PackFetcher.PreferredMirror = index;
            PackFetcher.CustomMirror = null;
            config.MirrorIndex = index;
            config.CustomMirror = null;
            config.Save();
            Ui.Note("已保存下载源：" + PackFetcher.MirrorNames[index]);
            return true;
        }

        private static bool ConfigureCustomMirror(AppConfig config)
        {
            string custom = TextPromptInput("镜像地址（例如 https://gh-proxy.com/；b 取消）:", "", true);
            if (string.IsNullOrWhiteSpace(custom))
            {
                return false;
            }

            PackFetcher.CustomMirror = custom.Trim();
            PackFetcher.PreferredMirror = -2;
            config.MirrorIndex = -2;
            config.CustomMirror = PackFetcher.CustomMirror;
            config.Save();
            Ui.Note("已保存下载源：自定义 " + PackFetcher.CustomMirror);
            return true;
        }

        private static void ConfigureProxy(AppConfig config)
        {
            string proxy = TextPromptInput("HTTP 代理（留空=直连，auto=跟随系统，例 http://127.0.0.1:7890；b 取消）:", "", true);
            if (proxy == null)
            {
                return;
            }

            string proxyInput = proxy.Trim();
            if (string.Equals(proxyInput, "auto", StringComparison.OrdinalIgnoreCase) ||
                proxyInput == "跟随系统")
            {
                NetworkConfig.ProxyUrl = null;
                config.ProxyUrl = null;
                config.Save();
                Ui.Note("已恢复跟随系统代理（auto）");
                return;
            }

            NetworkConfig.ProxyUrl = proxyInput.Length == 0 ? string.Empty : proxyInput;
            config.ProxyUrl = NetworkConfig.ProxyUrl;
            config.Save();
            Ui.Note(NetworkConfig.ProxyUrl.Length == 0
                ? "已关闭代理（直连，不再使用系统代理）"
                : "代理已设置并保存：" + NetworkConfig.ProxyUrl);
        }

        /// <summary>上次安装中断/失败留下的未完成实例目录名（供快速安装提示、自定义安装清理）。</summary>
        private static List<string> FindIncompleteInstallations(string gameDir)
        {
            var result = new List<string>();
            try
            {
                if (string.IsNullOrEmpty(gameDir))
                {
                    return result;
                }

                string versionsDir = Path.Combine(gameDir, "versions");
                if (!Directory.Exists(versionsDir))
                {
                    return result;
                }

                foreach (string dir in Directory.GetDirectories(versionsDir))
                {
                    string leaf = Path.GetFileName(dir);
                    if (Installer.IsIncompleteInstallation(gameDir, leaf))
                    {
                        result.Add(leaf);
                    }
                }
            }
            catch (Exception)
            {
            }

            return result;
        }

        private static List<string> FindInstances(string gameDir)
        {
            var instances = new List<string>();
            if (string.IsNullOrEmpty(gameDir) || !Directory.Exists(gameDir))
            {
                return instances;
            }

            string versionsDir = Path.Combine(gameDir, "versions");
            if (!Directory.Exists(versionsDir))
            {
                return instances;
            }

            foreach (string dir in Directory.GetDirectories(versionsDir))
            {
                if (File.Exists(Path.Combine(dir, "modrinth.index.json")))
                {
                    instances.Add(Path.GetFileName(dir));
                }
            }

            if (instances.Count == 0)
            {
                foreach (string dir in Directory.GetDirectories(versionsDir))
                {
                    if (File.Exists(Path.Combine(dir, "RSTC_version.txt")))
                    {
                        instances.Add(Path.GetFileName(dir));
                    }
                }
            }

            return instances;
        }

        private static string FindCurrentInstance(string gameDir, AppConfig config)
        {
            var instances = FindInstances(gameDir);
            if (instances.Count == 0)
            {
                return null;
            }

            bool sameDir = !string.IsNullOrEmpty(config.LastGameDir) && !string.IsNullOrEmpty(gameDir) &&
                           string.Equals(Path.GetFullPath(config.LastGameDir), Path.GetFullPath(gameDir),
                               StringComparison.OrdinalIgnoreCase);
            if (sameDir && !string.IsNullOrEmpty(config.LastInstance) && instances.Contains(config.LastInstance))
            {
                return config.LastInstance;
            }

            return instances
                .OrderByDescending(i => InstanceTimestamp(gameDir, i))
                .First();
        }

        /// <summary>实例“新近程度”：优先 RSTC_version.txt 的修改时间，否则目录时间。</summary>
        private static DateTime InstanceTimestamp(string gameDir, string instance)
        {
            try
            {
                string tag = Path.Combine(gameDir, "versions", instance, "RSTC_version.txt");
                if (File.Exists(tag))
                {
                    return File.GetLastWriteTimeUtc(tag);
                }

                string dir = Path.Combine(gameDir, "versions", instance);
                return Directory.Exists(dir) ? Directory.GetLastWriteTimeUtc(dir) : DateTime.MinValue;
            }
            catch (Exception)
            {
                return DateTime.MinValue;
            }
        }

        /// <summary>多实例时让用户选择，避免状态/更新对准错误实例（M8）。</summary>
        private static string ResolveInstance(string gameDir, AppConfig config, string title)
        {
            var instances = FindInstances(gameDir);
            if (instances.Count == 0)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(config.LastInstance) && instances.Contains(config.LastInstance))
            {
                return config.LastInstance;
            }

            if (instances.Count == 1)
            {
                return instances[0];
            }

            return SelectPrompt(title, instances);
        }
    }
}
