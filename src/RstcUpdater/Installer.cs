using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Spectre.Console;

namespace RstcUpdater
{
    /// <summary>V1 安装流程：原版 26.3 → 校验整合包 → Fabric → 实例 → 应用 → 完成信息。</summary>
    internal static class Installer
    {
        private const int ExitCancelledCode = 130;

        /// <summary>安装进行中的标记文件；成功完成后删除。留在实例目录里即代表“上次安装未完成”。</summary>
        public const string IncompleteMarker = ".rstc-installing";

        /// <summary>
        /// 只有本更新器在写入实例前放的安装中标记（.rstc-installing）才算“上次安装未完成”。
        /// 不再用“有 json 没 jar”之类的通用启发式：那会把 Fabric/Forge 的原版 profile 误判成半成品。
        /// 成功安装会删除标记；校验通过前出现标记、或中途崩溃留下标记，都按未完成处理。
        /// </summary>
        public static bool IsIncompleteInstallation(string gameDir, string instanceName)
        {
            if (string.IsNullOrEmpty(gameDir) || !PackApplier.IsSafeInstanceName(instanceName))
            {
                return false;
            }

            if (string.Equals(instanceName, Provisioner.TargetVersion, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(instanceName, Provisioner.FabricVersionId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string dir = Path.Combine(gameDir, "versions", instanceName);
            if (!Directory.Exists(dir))
            {
                return false;
            }

            // 标记在写入实例前放置、只有成功后才删除，因此它的存在就说明上次没有成功完成。
            return File.Exists(Path.Combine(dir, IncompleteMarker));
        }

        /// <summary>
        /// 只删除判定为“未完成的安装”的实例目录（完整实例一律拒绝）。成功返回 null，失败返回错误信息。
        /// 目录内的文件不进入备份，调用方必须先让用户确认。
        /// </summary>
        public static string DeleteIncompleteInstallation(string gameDir, string instanceName)
        {
            if (!IsIncompleteInstallation(gameDir, instanceName))
            {
                return "不是未完成的安装目录，未执行删除";
            }

            try
            {
                string versionsDir = Path.GetFullPath(Path.Combine(gameDir, "versions"));
                string dir = Path.GetFullPath(Path.Combine(versionsDir, instanceName));
                if (!string.Equals(Path.GetDirectoryName(dir), versionsDir, StringComparison.OrdinalIgnoreCase))
                {
                    return "目录不在 versions 下，未执行删除";
                }

                Directory.Delete(dir, true);
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        public static async Task<int> InstallFlowAsync(string gameDir, string instanceName, string localZipPath = null, bool betaChannel = false)
        {
            gameDir = Path.GetFullPath(gameDir);
            if (!PackApplier.IsSafeInstanceName(instanceName))
            {
                Console.Error.WriteLine("实例名不合法: " + instanceName);
                return 2;
            }

            if (!Directory.Exists(gameDir))
            {
                Directory.CreateDirectory(gameDir);
            }

            Ui.Phase("准备游戏目录");
            AnsiConsole.MarkupLine("[grey]  目标: [/]" + Markup.Escape(gameDir) + "  [grey]实例: [/]" + Markup.Escape(instanceName));
            string instanceDir = Path.Combine(gameDir, "versions", instanceName);
            if (Directory.Exists(instanceDir))
            {
                if (IsIncompleteInstallation(gameDir, instanceName))
                {
                    Console.Error.WriteLine("上次安装未完成（存在安装中标记 " + IncompleteMarker + "）: " + instanceDir);
                    Console.Error.WriteLine("请在菜单「安装到新目录」里用同一个实例名重试并清理该目录，或换一个实例名。");
                }
                else
                {
                    Console.Error.WriteLine("同名实例已存在: " + instanceName + "（请换一个名字，或走「更新现有实例」）");
                }

                return 2;
            }

            string tag = "?";
            string assetName = "?";
            string zipPath = null;
            bool downloaded = false;
            PackAssetRef packAsset = null;
            Task<string> packTask = null;
            bool earlyCancelled = false;
            ConsoleCancelEventHandler earlyHandler = (s, e) =>
            {
                e.Cancel = true;
                earlyCancelled = true;
            };
            Console.CancelKeyPress += earlyHandler;
            try
            {
            if (string.IsNullOrEmpty(localZipPath))
            {
                Ui.Note("正在获取整合包 Release（GitHub API，可能需要几秒；Ctrl+C 取消）…");
                ReleaseInfo release = await ReleaseClient.GetLatestByChannelAsync(ReleaseClient.PackRepo, betaChannel).ConfigureAwait(false);
                if (release == null)
                {
                    Console.Error.WriteLine("无法获取整合包 Release（网络/限流，且无缓存）");
                    return 5;
                }

                if (release.FromCache)
                {
                    string when = release.FetchedAt.HasValue
                        ? release.FetchedAt.Value.ToString("yyyy-MM-dd HH:mm")
                        : "未知时间";
                    Ui.Note("当前使用本地缓存（" + when + "），可能不是最新版本；限流时可设置 RSTC_GITHUB_TOKEN 后重试。");
                }

                if (!betaChannel)
                {
                    string stableVer = ReleaseClient.VersionFromAssetName(ReleaseClient.FindPackAsset(release)?.Name);
                    if (IsLegacyPackVersion(stableVer))
                    {
                        if (release.FromCache)
                        {
                            Console.Error.WriteLine("稳定通道来自本地缓存（缓存版本 " + stableVer +
                                                    "，可能已过期），为避免装错版本已中止；请稍后重试，或设置 RSTC_GITHUB_TOKEN。");
                            return 5;
                        }

                        Ui.Note("稳定版 " + stableVer + " 基于旧版 Minecraft，与目标 " + Provisioner.TargetVersion +
                                " 不兼容；自动改用内测 Beta 通道…");
                        ReleaseInfo betaRelease = await ReleaseClient.GetLatestByChannelAsync(ReleaseClient.PackRepo, true).ConfigureAwait(false);
                        if (betaRelease != null)
                        {
                            release = betaRelease;
                            betaChannel = true;
                        }
                    }
                }

                if (earlyCancelled)
                {
                    Console.Error.WriteLine("安装已取消。");
                    return ExitCancelledCode;
                }

                string tmpDir = Path.Combine(gameDir, ".rstc-tmp");
                Directory.CreateDirectory(tmpDir);
                string releaseJson = Path.Combine(tmpDir, "latest-release.json");
                File.WriteAllText(releaseJson, release.RawJson, new UTF8Encoding(false));
                packAsset = PackFetcher.ResolveAsset(releaseJson, null);
                if (packAsset == null)
                {
                    return 5;
                }

                // 先测速再下载：避免测速时后台已有流量，影响结果。
                MirrorSpeedTest.PrepareIfNeeded(gameDir);
                // 整合包镜像也在这里先测并显示结果；后台下载直接复用，避免静默卡顿。
                PackFetcher.PrepareMirror(packAsset.Url);

                PackFetcher.SuppressProgress = true;
                packTask = PackFetcher.DownloadAssetAsync(gameDir, packAsset);
                StartPackWatch(packTask);
                Ui.Note("整合包已在后台并行下载（与原版同时进行，完成后校验）…");
            }
            }
            finally
            {
                Console.CancelKeyPress -= earlyHandler;
            }

            if (earlyCancelled)
            {
                Console.Error.WriteLine("安装已取消。");
                return ExitCancelledCode;
            }

            // 1) 原版 26.3（完整性判定 + 最多 3 次；CmlLib 会复用已下载文件，相当于断点续跑）
            Ui.Phase("下载原版 Minecraft " + Provisioner.TargetVersion);
            ProgressLine.ParallelRequested = packTask != null;
            if (IsVanillaComplete(gameDir))
            {
                AnsiConsole.MarkupLine("[grey]26.3 原版已完整，跳过下载[/]");
            }
            else
            {
                if (File.Exists(Path.Combine(gameDir, "versions", Provisioner.TargetVersion, Provisioner.TargetVersion + ".json")))
                {
                    AnsiConsole.MarkupLine("[yellow]检测到 26.3 不完整（上次中断），继续补齐…[/]" +
                                           "[grey]（会先核对本地已有文件，核对阶段不产生下载字节，可能停留几十秒）[/]");
                }

                int code = -1;
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    code = await Program.InstallVanillaAsync(gameDir).ConfigureAwait(false);
                    if (code == 0 || code == ExitCancelledCode)
                    {
                        break;
                    }

                    AnsiConsole.MarkupLine("[yellow]原版安装失败（exit " + code + "），重试 " + attempt + "/3；已下载文件会复用[/]");
                    await Task.Delay(2000).ConfigureAwait(false);
                }

                if (code != 0)
                {
                    bool wasCancelled = code == ExitCancelledCode;
                    if (packTask != null)
                    {
                        PackFetcher.AbortRequested = true;
                        try
                        {
                            await packTask.ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                        }

                        PackFetcher.AbortRequested = false;
                    }

                    PackFetcher.SuppressProgress = false;
                    ProgressLine.AbortParallel();
                    Console.Error.WriteLine(wasCancelled ? "安装已取消。" : "原版 26.3 安装失败（已重试 3 次），已中止");
                    return code;
                }
            }

            // 2) 整合包：在线时已在后台并行下载，这里等待/校验；本地 zip 直接读元数据
            if (packTask != null)
            {
                if (!ProgressLine.Parallel)
                {
                    ProgressLine.BeginParallel();
                    ProgressLine.SetParallelVanillaSummary("原版已就绪，跳过下载");
                }

                try
                {
                    await AwaitPackDownloadAsync(packTask).ConfigureAwait(false);
                    zipPath = await packTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    PackFetcher.SuppressProgress = false;
                    ProgressLine.AbortParallel();
                    Console.Error.WriteLine("安装已取消。");
                    return ExitCancelledCode;
                }
                catch (Exception ex)
                {
                    PackFetcher.SuppressProgress = false;
                    ProgressLine.AbortParallel();
                    Console.Error.WriteLine("整合包后台下载失败: " + ex.GetType().Name + ": " + ex.Message);
                    return 5;
                }

                if (ProgressLine.Parallel && !string.IsNullOrEmpty(PackFetcher.LastSummary))
                {
                    ProgressLine.SetParallelPackSummary(PackFetcher.LastSummary);
                }

                ProgressLine.FinishParallel();
                downloaded = true;
                assetName = packAsset.Name;
                tag = packAsset.Tag;
                PackFetcher.SuppressProgress = false;
                Ui.Note("整合包后台下载完成：" + assetName);
            }
            else
            {
                zipPath = Path.GetFullPath(localZipPath);
                assetName = Path.GetFileName(zipPath);
                var localMeta = PackApplier.ReadMetadata(zipPath);
                if (localMeta == null)
                {
                    Console.Error.WriteLine("包缺少 modrinth.index.json: " + zipPath);
                    return 5;
                }

                tag = "local-" + (localMeta.VersionId ?? "test");
            }
            var meta = PackApplier.ReadMetadata(zipPath);
            if (meta == null)
            {
                Console.Error.WriteLine("整合包缺少 modrinth.index.json");
                return 5;
            }

            if (!string.Equals(meta.Minecraft, Provisioner.TargetVersion, StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("该整合包基于 Minecraft " + meta.Minecraft + "，与 V1 目标 " +
                                        Provisioner.TargetVersion + " 不符。");
                if (downloaded)
                {
                    File.Delete(zipPath);
                }

                if (!betaChannel)
                {
                    Ui.Note("提示：可改用「在线下载 Beta 版（内测 6.0）」重试，或等待正式版发布。", true);
                }

                return 5;
            }

            // 3) Fabric profile + 库（网络抖动时重试）
            Ui.Phase("安装 Fabric " + Provisioner.FabricVersionId + " 与实例");
            Ui.Note("准备 Fabric 配置与依赖库…");
            FabricProfile fabric = null;
            for (int attempt = 1; attempt <= 3 && fabric == null; attempt++)
            {
                fabric = await Provisioner.EnsureFabricAsync(gameDir, true).ConfigureAwait(false);
                if (fabric == null)
                {
                    AnsiConsole.MarkupLine("[yellow]Fabric 获取失败，重试 " + attempt + "/3[/]");
                    await Task.Delay(2000).ConfigureAwait(false);
                }
            }

            if (fabric == null)
            {
                Console.Error.WriteLine("Fabric profile/库获取失败（已重试 3 次）");
                return 5;
            }

            // 4) 实例（默认 A2 自包含平铺）
            Ui.Note("创建实例 " + instanceName + "（A2 平铺）…");
            // 先把“安装中”标记落到实例目录，再开始写 json/jar；这样建到一半崩溃也能被下次识别。
            try
            {
                Directory.CreateDirectory(instanceDir);
                File.WriteAllText(Path.Combine(instanceDir, IncompleteMarker), DateTime.Now.ToString("o"), new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // 标记只用于下次识别未完成安装；写不进去不阻断本次安装（校验/完成仍按实测结果）。
            }

            if (!Provisioner.CreateInstance(gameDir, instanceName, "A2", fabric))
            {
                return 7;
            }

            Provisioner.EnsureLanguageCompatibility(gameDir, instanceName);

            // 5) 应用整合包
            Ui.Phase("应用整合包文件");
            int apply = PackApplier.Run(new PackApplier.PackOptions
            {
                GameDir = gameDir,
                ZipPath = zipPath,
                Instance = instanceName,
                Update = false,
                Tag = tag
            });
            if (apply != 0)
            {
                Console.Error.WriteLine("整合包安装失败（exit " + apply + "），实例目录保留供排查: " + instanceDir);
                return apply;
            }

            if (downloaded)
            {
                try
                {
                    File.Delete(zipPath);
                }
                catch (IOException)
                {
                }
            }

            Provisioner.CleanupUnusedFabricProfile(gameDir);
            try
            {
                File.Delete(Path.Combine(instanceDir, IncompleteMarker));
            }
            catch (Exception)
            {
            }

            PrintCompletion(gameDir, instanceName, tag, assetName);
            return 0;
        }

        private static bool IsVanillaComplete(string gameDir)
        {
            string versionJson = Path.Combine(gameDir, "versions", Provisioner.TargetVersion, Provisioner.TargetVersion + ".json");
            string jar = Path.Combine(gameDir, "versions", Provisioner.TargetVersion, Provisioner.TargetVersion + ".jar");
            string assetIndex = Path.Combine(gameDir, "assets", "indexes", "34.json");
            string objects = Path.Combine(gameDir, "assets", "objects");
            if (!File.Exists(versionJson) || !File.Exists(jar) || !File.Exists(assetIndex))
            {
                return false;
            }

            try
            {
                if (new FileInfo(jar).Length != 41483720L)
                {
                    return false;
                }

                return Directory.Exists(objects) &&
                       Directory.EnumerateFiles(objects, "*", SearchOption.AllDirectories).Count() >= 5149;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>后台整合包长时间没有字节时，把「准备中」刷新成「连接中 Ns · 源」，避免看起来卡死。</summary>
        private static void StartPackWatch(Task<string> packTask)
        {
            var watch = Stopwatch.StartNew();
            var sourceWatch = Stopwatch.StartNew();
            var byteWatch = Stopwatch.StartNew();
            string source = "";
            long lastBytes = -1;
            var thread = new Thread(() =>
            {
                while (!packTask.IsCompleted)
                {
                    try
                    {
                        if (ProgressLine.Parallel)
                        {
                            long bytes = PackFetcher.LastBytes;
                            string current = PackFetcher.ActiveSource ?? "";
                            if (current != source)
                            {
                                source = current;
                                sourceWatch.Restart();
                            }

                            if (bytes == 0)
                            {
                                if (watch.ElapsedMilliseconds > 1500)
                                {
                                    ProgressLine.SetPackConnecting((int)sourceWatch.Elapsed.TotalSeconds, source);
                                }
                            }
                            else if (bytes != lastBytes)
                            {
                                lastBytes = bytes;
                                byteWatch.Restart();
                            }
                            else if (byteWatch.Elapsed.TotalSeconds >= 5)
                            {
                                ProgressLine.SetPackStalled((int)byteWatch.Elapsed.TotalSeconds);
                            }
                        }
                    }
                    catch (Exception)
                    {
                    }

                    Thread.Sleep(1000);
                }
            });
            thread.IsBackground = true;
            thread.Start();
        }

        /// <summary>等待后台整合包下载，并在等待期间显示进度（原版下载完成后）。</summary>
        private static async Task AwaitPackDownloadAsync(Task task)
        {
            ConsoleCancelEventHandler cancelHandler = (s, e) =>
            {
                e.Cancel = true;
                PackFetcher.AbortRequested = true;
            };
            Console.CancelKeyPress += cancelHandler;
            try
            {
                while (!task.IsCompleted)
                {
                    if (!ProgressLine.Parallel)
                    {
                        ProgressLine.Draw("下载整合包", PackFetcher.LastBytes, PackFetcher.LastTotal,
                            PackFetcher.LastSpeed, "并行下载中");
                    }

                    await Task.Delay(400).ConfigureAwait(false);
                }
            }
            finally
            {
                Console.CancelKeyPress -= cancelHandler;
            }

            ProgressLine.Clear();
            try
            {
                await task.ConfigureAwait(false);
            }
            finally
            {
                PackFetcher.SuppressProgress = false;
            }
        }

        /// <summary>稳定版整合包版本低于 6.0 时视为旧 MC 基准（5.x 是 1.21.10），自动切 Beta。</summary>
        private static bool IsLegacyPackVersion(string version)
        {
            if (string.IsNullOrEmpty(version))
            {
                return false;
            }

            int major = 0;
            bool started = false;
            foreach (char c in version)
            {
                if (char.IsDigit(c))
                {
                    major = major * 10 + (c - '0');
                    started = true;
                }
                else if (started)
                {
                    break;
                }
            }

            return major > 0 && major < 6;
        }
        private static void PrintCompletion(string gameDir, string instanceName, string tag, string assetName)
        {
            Ui.Card("安装完成", new[]
            {
                ("实例", Markup.Escape(instanceName)),
                ("路径", Markup.Escape(Path.Combine(gameDir, "versions", instanceName))),
                ("整合包版本", Markup.Escape(tag ?? "?")),
                ("资产", Markup.Escape(assetName ?? "?"))
            });
            AnsiConsole.MarkupLine("[grey]  启动方式：在 PCL2 / HMCL 里把游戏目录指向 [/]" + Markup.Escape(gameDir));
            AnsiConsole.MarkupLine("[grey]            选择实例 [/]" + Markup.Escape(instanceName) + "[grey] 启动；若启动器未开启版本隔离，需手动开启。[/]");
            AnsiConsole.MarkupLine("[grey]  提示：启动器版本列表里请选择「" + Markup.Escape(instanceName) + "」；纯原版 26.3 条目是游戏本身，不要选错。[/]");
        }
    }
}
