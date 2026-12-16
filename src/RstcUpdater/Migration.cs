using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Spectre.Console;

namespace RstcUpdater
{
    internal enum ConflictMode
    {
        /// <summary>发现同名文件就停止（不写盘）。</summary>
        Abort,
        /// <summary>跳过目标已有的同名文件，只补缺失。</summary>
        Skip,
        /// <summary>先备份目标同名文件，再覆盖（默认）。</summary>
        Backup
    }

    /// <summary>一个可迁移的旧实例：既支持同 .minecraft 内，也支持外部目录。</summary>
    internal sealed class MigrationSource
    {
        public string Root;       // .minecraft 根（外部来源也记录其推断根）
        public string Name;       // 实例名（versions 下的目录名）
        public string Dir;        // 实例绝对路径
        public bool IsExternal;

        public string Label
        {
            get { return IsExternal ? Name + "（外部）" : Name; }
        }

        /// <summary>
        /// 该版本目录是否有可迁移的玩家数据。仅用于界面标注；有些版本目录只有
        /// json / jar 等版本文件，会被 <see cref="ResolveSources"/> 默认过滤掉。
        /// </summary>
        public bool HasPlayerData
        {
            get { return Migration.LooksLikeInstance(Dir); }
        }
    }

    internal sealed class CategoryStat
    {
        public Migration.Category Category;
        public int Files;
        public long Bytes;
        public int Existing;
        public long ExistingBytes;
        public int Skipped;
        public int BackedUp;
        public int Verified;
        public int VerifyFailed;
        public List<string> Errors = new List<string>();
    }

    internal sealed class MigrationReport
    {
        public MigrationSource Source;
        public string TargetDir;
        public ConflictMode Mode;
        public List<CategoryStat> Categories = new List<CategoryStat>();
        public int Files;
        public int SkippedIdentical;
        public int SkippedExisting;
        public int BackedUp;
        public int Verified;
        public int VerifyFailed;
        public long Bytes;
        public string BackupRoot;
        public string ReportPath;
        /// <summary>report.json 写入失败时的原因（供诊断；正常为 null）。</summary>
        public string ReportError;
        public DateTime Started;
        public DateTime Finished;
        public bool Cancelled;
        public bool Failed;
        /// <summary>回滚是否完整成功（被覆盖文件全部恢复、新建文件全部删除或本无需要回滚的项）。</summary>
        public bool RolledBack;
        public int RollbackRestored;
        public int RollbackRemoved;
        public List<string> RollbackFailed = new List<string>();
        public string Message;

        public string Elapsed
        {
            get
            {
                TimeSpan span = Finished > Started ? Finished - Started : TimeSpan.Zero;
                return span.ToString("mm\\:ss");
            }
        }
    }

    /// <summary>
    /// V1 白名单迁移：只搬玩家数据类别，不搬 mods/config（整合包自带）。
    /// 支持同 .minecraft 内与跨目录来源；冲突默认「备份后覆盖」，也可跳过或中止。
    /// </summary>
    internal static class Migration
    {
        internal sealed class Category
        {
            public string Key;
            public string Name;
            public string[] Paths;
            public bool NeedsWildcard;

            public override string ToString()
            {
                return Name;
            }
        }

        public static readonly List<Category> Categories = new List<Category>
        {
            new Category { Key = "saves", Name = "存档", Paths = new[] { "saves" } },
            new Category { Key = "screenshots", Name = "截图", Paths = new[] { "screenshots" } },
            new Category { Key = "maps", Name = "地图/小地图", Paths = new[] { "xaero", "journeymap", "XaeroWaypoints" }, NeedsWildcard = true },
            new Category { Key = "dh", Name = "Distant Horizons 缓存", Paths = new[] { "Distant_Horizons_server_data", @"config\DistantHorizons.toml" } },
            new Category { Key = "settings", Name = "游戏设置与键位", Paths = new[] { "options.txt", "servers.dat" } },
            // Minecraft 的创造模式「已保存的快捷栏」存放在实例根目录的 hotbar.nbt（26.3 实测 1.15 MB）。
            new Category { Key = "hotbar", Name = "已保存的快捷栏", Paths = new[] { "hotbar.nbt" } }
        };

        /// <summary>同 .minecraft 内可迁移的实例名（保持旧接口，供 CLI/测试使用）。</summary>
        public static List<string> FindSources(string gameDir, string excludeInstance)
        {
            return DiscoverSources(gameDir, excludeInstance).Select(s => s.Name).ToList();
        }

        /// <summary>列出当前 .minecraft 内其他可迁移实例。</summary>
        public static List<MigrationSource> DiscoverSources(string gameDir, string excludeInstance)
        {
            var result = new List<MigrationSource>();
            string versions = Path.Combine(gameDir, "versions");
            if (!Directory.Exists(versions))
            {
                return result;
            }

            foreach (string dir in Directory.GetDirectories(versions))
            {
                string name = Path.GetFileName(dir);
                if (string.Equals(name, excludeInstance, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(name, Provisioner.TargetVersion, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(name, Provisioner.FabricVersionId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (LooksLikeInstance(dir))
                {
                    result.Add(new MigrationSource { Root = gameDir, Name = name, Dir = dir, IsExternal = false });
                }
            }

            result.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            return result;
        }

        /// <summary>
        /// 把用户选择的路径解析成来源列表：客户端根目录（含 .minecraft）、.minecraft、versions 目录、
        /// 实例目录，或装着多个客户端的上一级目录都可。
        /// gameDir 是当前游戏目录（用于判断是否外部来源）；可空。
        /// 目录里存在 versions 且其中含实例时，优先枚举 versions，不再把该目录本身当作实例。
        /// 客户端根目录下的 .minecraft 是实际游戏目录（旧版启动器/整合包常见的布局）。
        /// </summary>
        public static List<MigrationSource> ResolveSources(string path, string gameDir = null, bool includeEmptyVersions = false)
        {
            var result = new List<MigrationSource>();
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return result;
            }

            string full = NormalizeDir(path);
            CollectSources(full, gameDir, result, 0, includeEmptyVersions);

            // 去重（同一实例可能被多条路径扫到），排序后返回。
            var unique = new List<MigrationSource>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MigrationSource item in result)
            {
                if (seen.Add(NormalizeDir(item.Dir)))
                {
                    unique.Add(item);
                }
            }

            unique.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            return unique;
        }

        /// <summary>
        /// 递归收集来源。层级有限：客户端根 → .minecraft → 实例；或上一级目录 → 客户端根 → 实例。
        /// </summary>
        private static void CollectSources(string dir, string gameDir, List<MigrationSource> result, int depth, bool includeEmptyVersions)
        {
            if (depth > 3 || string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return;
            }

            int before = result.Count;
            string versions = Path.Combine(dir, "versions");
            if (Directory.Exists(versions))
            {
                // 游戏目录：只枚举 versions 下的实例，不把整个 .minecraft 当作实例。
                foreach (string instance in SafeDirectories(versions))
                {
                    // 交互向导传 includeEmptyVersions=true：versions 下的每个目录都要列出来让用户明确选择，
                    // 绝不能因为“只有一个像实例的候选”就替用户决定来源。HasPlayerData 标注哪些有数据。
                    if (!IsReparsePoint(instance) && (LooksLikeInstance(instance) || includeEmptyVersions))
                    {
                        result.Add(CreateSource(gameDir, dir, instance));
                    }
                }

                if (result.Count == before && LooksLikeInstance(dir))
                {
                    result.Add(CreateSource(gameDir, dir, dir));
                }

                return;
            }

            // 客户端根目录（例如“红石镇客户端26.3”/“红石镇客户端26.3\”内层）：实际游戏目录在 .minecraft。
            string nested = Path.Combine(dir, ".minecraft");
            if (!IsReparsePoint(nested) && Directory.Exists(nested))
            {
                CollectSources(nested, gameDir, result, depth + 1, includeEmptyVersions);
                if (result.Count == before && LooksLikeInstance(dir))
                {
                    result.Add(CreateSource(gameDir, dir, dir));
                }

                return;
            }

            // 没有 versions / .minecraft：可能是 versions 目录、装着多个客户端或实例的文件夹，或实例目录本身。
            foreach (string child in SafeDirectories(dir))
            {
                if (IsReparsePoint(child))
                {
                    continue;
                }

                bool clientRoot = Directory.Exists(Path.Combine(child, ".minecraft")) ||
                                  Directory.Exists(Path.Combine(child, "versions"));
                if (clientRoot)
                {
                    CollectSources(child, gameDir, result, depth + 1, includeEmptyVersions);
                }
                else if (LooksLikeInstance(child))
                {
                    result.Add(CreateSource(gameDir, dir, child));
                }
            }

            if (result.Count == before && LooksLikeInstance(dir))
            {
                result.Add(CreateSource(gameDir, dir, dir));
            }
        }

        private static string[] SafeDirectories(string dir)
        {
            try
            {
                return Directory.GetDirectories(dir);
            }
            catch (Exception)
            {
                // 读不到的目录由随后的扫描错误提示处理；这里不能让选路径直接崩溃。
                return new string[0];
            }
        }

        private static MigrationSource CreateSource(string gameDir, string scannedRoot, string instanceDir)
        {
            string name = Path.GetFileName(instanceDir);
            string root = string.Equals(instanceDir, scannedRoot, StringComparison.OrdinalIgnoreCase)
                ? scannedRoot
                : GuessRoot(instanceDir);
            bool external;
            if (!string.IsNullOrWhiteSpace(gameDir))
            {
                string own = NormalizeDir(gameDir);
                external = !string.Equals(instanceDir, own, StringComparison.OrdinalIgnoreCase) &&
                           !instanceDir.StartsWith(own + "\\", StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                external = !string.Equals(Path.GetFileName(root), ".minecraft", StringComparison.OrdinalIgnoreCase);
            }

            return new MigrationSource { Root = root, Name = name, Dir = instanceDir, IsExternal = external };
        }

        public static bool LooksLikeInstance(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return false;
            }

            return File.Exists(Path.Combine(dir, "options.txt")) ||
                   Directory.Exists(Path.Combine(dir, "mods")) ||
                   Directory.Exists(Path.Combine(dir, "saves")) ||
                   File.Exists(Path.Combine(dir, "RSTC_version.txt"));
        }

        private static string GuessRoot(string instanceDir)
        {
            string parent = Path.GetDirectoryName(instanceDir.TrimEnd('\\'));
            if (!string.IsNullOrEmpty(parent) &&
                string.Equals(Path.GetFileName(parent), "versions", StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetDirectoryName(parent) ?? parent;
            }

            return parent ?? instanceDir;
        }

        private static bool IsReparsePoint(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch (Exception)
            {
                // 读不到属性由后续枚举统一记错误；这里不当作联接，避免吞掉真实原因。
                return false;
            }
        }

        /// <summary>path 到 top（含两端）之间是否存在联接/符号链接。用于拦住类别根或顶层单文件的联接。</summary>
        private static bool ChainHasReparsePoint(string top, string path)
        {
            string stop;
            string cur;
            try
            {
                stop = NormalizeDir(top);
                cur = NormalizeDir(path);
            }
            catch (Exception)
            {
                return true;
            }

            for (int guard = 0; guard < 128; guard++)
            {
                if (cur.Length < stop.Length)
                {
                    break;
                }

                if (IsReparsePoint(cur))
                {
                    return true;
                }

                if (string.Equals(cur, stop, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetFileName(cur), string.Empty, StringComparison.Ordinal))
                {
                    break;
                }

                string parent = Path.GetDirectoryName(cur.TrimEnd('\\'));
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, cur, StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                cur = parent;
            }

            return false;
        }

        /// <summary>把类别解析成实际源路径（支持 XaeroWaypoints* 多目录）。</summary>
        private static List<string> ResolvePaths(string instanceDir, Category category, string path, List<string> errors = null)
        {
            var result = new List<string>();
            if (category.NeedsWildcard && path == "XaeroWaypoints")
            {
                if (Directory.Exists(instanceDir))
                {
                    try
                    {
                        result.AddRange(Directory.GetDirectories(instanceDir, "XaeroWaypoints*"));
                    }
                    catch (Exception ex)
                    {
                        if (errors != null)
                        {
                            errors.Add("无法列出 " + instanceDir + " 下的 " + path + ": " + ex.Message);
                        }
                    }
                }

                return result;
            }

            string full = Path.Combine(instanceDir, path);
            if (Directory.Exists(full) || File.Exists(full))
            {
                result.Add(full);
            }

            return result;
        }

        /// <summary>列出「类别 + 源→目标」文件对（绝对路径）。sourceDir / targetDir 必须已规范化。</summary>
        private static List<(Category Category, string Src, string Dst)> BuildOperations(MigrationSource source, string sourceDir, string targetDir, IEnumerable<Category> categories, List<string> errors = null, Action fileFound = null)
        {
            errors = errors ?? new List<string>();
            var operations = new List<(Category, string, string)>();
            foreach (var category in categories)
            {
                foreach (string path in category.Paths)
                {
                    foreach (string src in ResolvePaths(sourceDir, category, path, errors))
                    {
                        // 枚举只检查条目本身：类别根目录（如 versions\X\saves）或顶层单文件如果本身是联接，
                        // 直接走进去就会把外部文件带进来。这里连同实例目录到该路径的每一级都检查。
                        if (ChainHasReparsePoint(sourceDir, src))
                        {
                            errors.Add("来源包含联接/符号链接（未跟随）: " + src);
                            continue;
                        }

                        if (Directory.Exists(src))
                        {
                            string dstRoot = Path.Combine(targetDir, Path.GetFileName(src));
                            var files = new List<string>();
                            WalkFiles(src, files, errors, fileFound);
                            files.Sort(StringComparer.OrdinalIgnoreCase);
                            foreach (string file in files)
                            {
                                string rel = file.Substring(src.Length).TrimStart('\\');
                                operations.Add((category, file, Path.Combine(dstRoot, rel)));
                            }
                        }
                        else
                        {
                            operations.Add((category, src, Path.Combine(targetDir, path)));
                            fileFound?.Invoke();
                        }
                    }
                }
            }

            return operations;
        }

        /// <summary>
        /// 递归枚举文件：不跟随目录联接/符号链接（避免把外部数据带入或陷入环），
        /// 任何目录读取失败都记入 errors，不静默当作空目录。
        /// </summary>
        private static void WalkFiles(string dir, List<string> files, List<string> errors, Action fileFound = null)
        {
            string[] entries;
            try
            {
                entries = Directory.GetFileSystemEntries(dir);
            }
            catch (Exception ex)
            {
                errors.Add("无法读取目录 " + dir + ": " + ex.Message);
                return;
            }

            foreach (string entry in entries)
            {
                FileAttributes attr;
                try
                {
                    attr = File.GetAttributes(entry);
                }
                catch (Exception ex)
                {
                    errors.Add("无法读取 " + entry + ": " + ex.Message);
                    continue;
                }

                if ((attr & FileAttributes.ReparsePoint) != 0)
                {
                    errors.Add("来源包含联接/符号链接（未跟随）: " + entry);
                    continue;
                }

                if ((attr & FileAttributes.Directory) != 0)
                {
                    WalkFiles(entry, files, errors, fileFound);
                }
                else
                {
                    files.Add(entry);
                    fileFound?.Invoke();
                }
            }
        }

        /// <summary>预览：每个类别的文件数、字节数、目标同名数。progress 返回已发现的累计文件数（扫描线程调用，供加载提示使用）。</summary>
        public static List<CategoryStat> Analyze(MigrationSource source, string targetDir, IEnumerable<Category> categories, Action<int> progress = null)
        {
            var stats = new List<CategoryStat>();
            string sourceFull = NormalizeDir(source.Dir);
            string targetFull = NormalizeDir(targetDir);
            int found = 0;
            Action fileFound = progress == null ? null : new Action(() => progress(++found));
            foreach (var category in categories)
            {
                var stat = new CategoryStat { Category = category };
                var errors = new List<string>();
                foreach (var op in BuildOperations(source, sourceFull, targetFull, new[] { category }, errors, fileFound))
                {
                    stat.Files++;
                    stat.Bytes += SafeLength(op.Src);

                    if (File.Exists(op.Dst))
                    {
                        stat.Existing++;
                        stat.ExistingBytes += SafeLength(op.Dst);
                    }
                }

                stat.Errors = errors;
                stats.Add(stat);
            }

            return stats;
        }

        public static int CountConflicts(string gameDir, string fromInstance, string toInstance, IEnumerable<Category> categories)
        {
            var source = new MigrationSource
            {
                Root = gameDir,
                Name = fromInstance,
                Dir = Path.Combine(gameDir, "versions", fromInstance),
                IsExternal = false
            };
            return Analyze(source, Path.Combine(gameDir, "versions", toInstance), categories).Sum(s => s.Existing);
        }

        public static int CountOperations(string gameDir, string fromInstance, string toInstance, IEnumerable<Category> categories)
        {
            var source = new MigrationSource
            {
                Root = gameDir,
                Name = fromInstance,
                Dir = Path.Combine(gameDir, "versions", fromInstance),
                IsExternal = false
            };
            return Analyze(source, Path.Combine(gameDir, "versions", toInstance), categories).Sum(s => s.Files);
        }

        public static long EstimateSize(string instanceDir, IEnumerable<Category> categories)
        {
            long total = 0;
            foreach (var category in categories)
            {
                foreach (string path in category.Paths)
                {
                    foreach (string full in ResolvePaths(instanceDir, category, path))
                    {
                        if (Directory.Exists(full))
                        {
                            var files = new List<string>();
                            WalkFiles(full, files, new List<string>());
                            foreach (string file in files)
                            {
                                total += SafeLength(file);
                            }
                        }
                        else if (File.Exists(full))
                        {
                            total += new FileInfo(full).Length;
                        }
                    }
                }
            }

            return total;
        }

        /// <summary>旧接口：overwrite=true 等价 Backup，false 等价 Abort。</summary>
        public static bool Run(string gameDir, string fromInstance, string toInstance, IEnumerable<Category> categories, bool overwrite, out string summary, Action<int, int, string> progress = null)
        {
            var source = new MigrationSource
            {
                Root = gameDir,
                Name = fromInstance,
                Dir = Path.Combine(gameDir, "versions", fromInstance),
                IsExternal = false
            };
            bool ok = Run(source, Path.Combine(gameDir, "versions", toInstance), categories,
                overwrite ? ConflictMode.Backup : ConflictMode.Abort,
                null,
                (bytesDone, bytesTotal, filesDone, filesTotal, current) =>
                    progress?.Invoke(filesDone, filesTotal, current),
                out MigrationReport report);
            summary = report.Message;
            return ok;
        }

        /// <summary>
        /// 按类别复制。默认 Backup：先备份目标同名文件再覆盖；Skip 只补缺失；Abort 发现同名即停止。
        /// 源目录只读；失败/取消会回滚本次新建文件并恢复备份。
        /// </summary>
        public static bool Run(MigrationSource source, string targetDir, IEnumerable<Category> categories, ConflictMode mode,
            Func<bool> cancelled,
            Action<long, long, int, int, string> progress,
            out MigrationReport report)
        {
            report = new MigrationReport
            {
                Source = source,
                TargetDir = targetDir,
                Mode = mode,
                Started = DateTime.Now
            };
            report.Categories = categories.Select(c => new CategoryStat { Category = c }).ToList();

            if (!Directory.Exists(source.Dir))
            {
                report.Message = "源实例不存在: " + source.Dir;
                FinishReport(report, false);
                return false;
            }

            if (!Directory.Exists(targetDir))
            {
                report.Message = "目标实例不存在: " + targetDir;
                FinishReport(report, false);
                return false;
            }

            // 先规范化（去掉相对路径段、末尾分隔符），之后所有拼路径、备份相对路径和回滚都只用规范化根。
            string sourceFull = NormalizeDir(source.Dir);
            string targetFull = NormalizeDir(targetDir);
            report.TargetDir = targetFull;
            if (string.Equals(sourceFull, targetFull, StringComparison.OrdinalIgnoreCase) ||
                sourceFull.StartsWith(targetFull + "\\", StringComparison.OrdinalIgnoreCase) ||
                targetFull.StartsWith(sourceFull + "\\", StringComparison.OrdinalIgnoreCase))
            {
                report.Message = "源与目标目录重叠，已拒绝迁移: " + sourceFull + " -> " + targetFull;
                FinishReport(report, false);
                return false;
            }

            var buildErrors = new List<string>();
            var ops = BuildOperations(source, sourceFull, targetFull, categories, buildErrors);
            if (buildErrors.Count > 0)
            {
                report.Message = "无法完整读取来源目录，未写入任何文件: " + string.Join("; ", buildErrors.Take(3)) +
                                 (buildErrors.Count > 3 ? " 等 " + buildErrors.Count + " 项" : "");
                FinishReport(report, false);
                return false;
            }

            long totalBytes = 0;
            foreach (var op in ops)
            {
                totalBytes += SafeLength(op.Src);
            }

            List<(Category Category, string Src, string Dst)> conflicts = null;
            if (mode == ConflictMode.Abort)
            {
                conflicts = ops.Where(op => File.Exists(op.Dst) && !SameContent(op.Src, op.Dst)).ToList();
            }

            if (mode == ConflictMode.Abort && conflicts.Count > 0)
            {
                report.Message = "目标已存在 " + conflicts.Count + " 个内容不同的同名文件（例如 " +
                                 string.Join(", ", conflicts.Take(3).Select(c => Path.GetFileName(c.Dst))) +
                                 "）。已停止，未写入任何文件。";
                FinishReport(report, false);
                return false;
            }

            string gameRoot = GuessRoot(targetFull);
            string backupRoot = Path.Combine(gameRoot, "rstc-backup", "migrate_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
            report.BackupRoot = backupRoot;

            var createdFiles = new List<string>();
            var createdDirs = new List<string>();
            long bytesDone = 0;
            int filesDone = 0;
            var verifyFailures = new List<string>();

            try
            {
                foreach (var op in ops)
                {
                    if (cancelled != null && cancelled())
                    {
                        throw new OperationCanceledException();
                    }

                    var stat = report.Categories.First(c => c.Category.Key == op.Category.Key);
                    string parent = Path.GetDirectoryName(op.Dst) ?? targetFull;
                    if (!Directory.Exists(parent))
                    {
                        Directory.CreateDirectory(parent);
                        createdDirs.Add(parent);
                    }

                    bool existed = File.Exists(op.Dst);
                    if (existed)
                    {
                        if (SameContent(op.Src, op.Dst))
                        {
                            report.SkippedIdentical++;
                            stat.Skipped++;
                            filesDone++;
                            bytesDone += SafeLength(op.Src);
                            progress?.Invoke(bytesDone, totalBytes, filesDone, ops.Count, Path.GetFileName(op.Dst) + "（已相同）");
                            continue;
                        }

                        if (mode == ConflictMode.Skip)
                        {
                            report.SkippedExisting++;
                            stat.Skipped++;
                            filesDone++;
                            bytesDone += SafeLength(op.Src);
                            progress?.Invoke(bytesDone, totalBytes, filesDone, ops.Count, Path.GetFileName(op.Dst) + "（已跳过）");
                            continue;
                        }

                        if (mode == ConflictMode.Abort)
                        {
                            // 预扫描之后目标又出现了同名文件：中止模式绝不覆盖，直接走失败回滚。
                            throw new IOException("目标出现了新的同名文件: " + RelativeTo(targetFull, op.Dst) + "（中止模式不覆盖）");
                        }

                        string rel = RelativeTo(targetFull, op.Dst);
                        string backup = Path.Combine(backupRoot, "files", rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(backup) ?? Path.Combine(backupRoot, "files"));
                        File.Copy(op.Dst, backup, true);
                        report.BackedUp++;
                        stat.BackedUp++;
                    }
                    else
                    {
                        // 先登记再写：写到一半失败或被取消时，回滚才知道要删掉这个半成品。
                        createdFiles.Add(op.Dst);
                    }

                    CopyFile(op.Src, op.Dst, ref bytesDone, totalBytes, filesDone, ops.Count, progress, cancelled);

                    bool verified = VerifyCopy(op.Src, op.Dst);
                    if (verified)
                    {
                        report.Verified++;
                        stat.Verified++;
                    }
                    else
                    {
                        report.VerifyFailed++;
                        stat.VerifyFailed++;
                        verifyFailures.Add(RelativeTo(targetFull, op.Dst));
                    }

                    stat.Files++;
                    stat.Bytes += SafeLength(op.Src);
                    report.Files++;
                    report.Bytes += SafeLength(op.Src);
                    filesDone++;
                }

                if (report.VerifyFailed > 0)
                {
                    // 校验失败不算成功：抛出后统一回滚，绝不打印 PASS / 完成卡。
                    throw new IOException("写入后校验失败 " + report.VerifyFailed + " 个文件（" +
                                          string.Join(", ", verifyFailures.Take(3)) + "）");
                }

                report.Message = BuildSummary(report);
                FinishReport(report, true);
                return true;
            }
            catch (OperationCanceledException)
            {
                report.Cancelled = true;
                RollBack(report, backupRoot, targetFull, createdFiles, createdDirs);
                report.Message = "迁移已取消；" + RollbackText(report);
                FinishReport(report, false);
                return false;
            }
            catch (Exception ex)
            {
                report.Failed = true;
                RollBack(report, backupRoot, targetFull, createdFiles, createdDirs);
                report.Message = "迁移失败: " + ex.GetType().Name + ": " + ex.Message + "；" + RollbackText(report);
                if (Directory.Exists(backupRoot))
                {
                    report.Message += "；备份保留在 " + backupRoot;
                }

                FinishReport(report, false);
                return false;
            }
        }

        private static void RollBack(MigrationReport report, string backupRoot, string targetFull, List<string> createdFiles, List<string> createdDirs)
        {
            var failures = new List<string>();
            report.RollbackRestored = RestoreFromBackup(backupRoot, targetFull, failures);
            report.RollbackRemoved = RemoveCreated(createdFiles, failures);
            RemoveEmptyDirs(createdDirs, targetFull);
            report.RollbackFailed = failures;
            // 只有“备份过的全部恢复 + 没有任何失败项”才敢说已回滚。
            report.RolledBack = report.RollbackRestored == report.BackedUp && failures.Count == 0;
        }

        private static string RollbackText(MigrationReport report)
        {
            if (report.RolledBack)
            {
                return "已回滚（恢复 " + report.RollbackRestored + " 个被覆盖文件，删除 " + report.RollbackRemoved + " 个新建文件）";
            }

            string detail = report.RollbackFailed.Count > 0
                ? "，失败 " + report.RollbackFailed.Count + " 项: " + string.Join("; ", report.RollbackFailed.Take(3))
                : report.RollbackRestored < report.BackedUp
                    ? "，" + (report.BackedUp - report.RollbackRestored) + " 个备份文件缺失或未能恢复"
                    : "";
            return "回滚未完全成功（已恢复 " + report.RollbackRestored + "/" + report.BackedUp + " 个被覆盖文件，已删除 " +
                   report.RollbackRemoved + " 个新建文件" + detail + "）；请按备份目录人工核对";
        }

        private static void CopyFile(string src, string dst, ref long bytesDone, long totalBytes, int filesDone, int filesTotal,
            Action<long, long, int, int, string> progress, Func<bool> cancelled)
        {
            const int bufferSize = 1024 * 1024;
            var buffer = new byte[bufferSize];
            using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (cancelled != null && cancelled())
                    {
                        throw new OperationCanceledException();
                    }

                    output.Write(buffer, 0, read);
                    bytesDone += read;
                    progress?.Invoke(bytesDone, totalBytes, filesDone, filesTotal, Path.GetFileName(dst));
                }
            }

            try
            {
                File.SetLastWriteTimeUtc(dst, File.GetLastWriteTimeUtc(src));
            }
            catch (Exception)
            {
            }
        }

        private static bool VerifyCopy(string src, string dst)
        {
            try
            {
                // 仅测试用：强制校验失败，验证“校验失败不能当成功”的失败路径（RSTC_TEST_FORCE_VERIFY_FAIL=1）。
                if (Environment.GetEnvironmentVariable("RSTC_TEST_FORCE_VERIFY_FAIL") == "1")
                {
                    return false;
                }

                long srcLength = new FileInfo(src).Length;
                long dstLength = new FileInfo(dst).Length;
                if (srcLength != dstLength)
                {
                    return false;
                }

                // 大文件只校验长度，避免把几 GB 的 DH 缓存读两遍。
                if (srcLength > 8L * 1024 * 1024)
                {
                    return true;
                }

                return string.Equals(HashFile(src), HashFile(dst), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool SameContent(string src, string dst)
        {
            try
            {
                if (new FileInfo(src).Length != new FileInfo(dst).Length)
                {
                    return false;
                }

                return string.Equals(HashFile(src), HashFile(dst), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string HashFile(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] hash = sha.ComputeHash(stream);
                var builder = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                {
                    builder.Append(b.ToString("x2"));
                }

                return builder.ToString();
            }
        }

        private static long SafeLength(string path)
        {
            try
            {
                return new FileInfo(path).Length;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static string BuildSummary(MigrationReport report)
        {
            string text = string.Join("\n", report.Categories.Select(c =>
                c.Category.Name + ": " + c.Files + " 个文件" + (c.Skipped > 0 ? "，跳过 " + c.Skipped : "")));
            text += "\n总计: " + report.Files + " 个文件 / " + (report.Bytes / 1048576.0).ToString("F1") + " MiB";
            if (report.SkippedIdentical + report.SkippedExisting > 0)
            {
                text += "，跳过 " + (report.SkippedIdentical + report.SkippedExisting) + " 个" +
                        (report.SkippedIdentical > 0 ? "（内容相同 " + report.SkippedIdentical + "）" : "");
            }

            if (report.BackedUp > 0)
            {
                text += "，覆盖前备份 " + report.BackedUp + " 个";
            }

            if (report.VerifyFailed > 0)
            {
                text += "，校验失败 " + report.VerifyFailed + " 个";
            }

            return text + "（源未改动）";
        }

        private static void FinishReport(MigrationReport report, bool success)
        {
            report.Finished = DateTime.Now;
            try
            {
                if (string.IsNullOrEmpty(report.BackupRoot) && !string.IsNullOrEmpty(report.TargetDir))
                {
                    // 早期拒绝（来源缺失、冲突、重叠等）也写报告，便于事后核对；
                    // 目录名沿用 rstc-backup/migrate_<时间戳>，与正常运行的报告位置一致。
                    string normalized = NormalizeDir(report.TargetDir);
                    report.BackupRoot = Path.Combine(GuessRoot(normalized), "rstc-backup",
                        "migrate_" + report.Started.ToString("yyyyMMdd_HHmmss_fff"));
                }

                if (!string.IsNullOrEmpty(report.BackupRoot))
                {
                    Directory.CreateDirectory(report.BackupRoot);
                    var root = new JsonObject
                    {
                        ["sourceDir"] = report.Source?.Dir,
                        ["targetDir"] = report.TargetDir,
                        ["mode"] = report.Mode.ToString(),
                        ["success"] = success,
                        ["cancelled"] = report.Cancelled,
                        ["rolledBack"] = report.RolledBack,
                        ["rollbackRestored"] = report.RollbackRestored,
                        ["rollbackRemoved"] = report.RollbackRemoved,
                        ["rollbackFailed"] = report.RollbackFailed.Count,
                        ["files"] = report.Files,
                        ["bytes"] = report.Bytes,
                        ["skippedIdentical"] = report.SkippedIdentical,
                        ["skippedExisting"] = report.SkippedExisting,
                        ["backedUp"] = report.BackedUp,
                        ["verified"] = report.Verified,
                        ["verifyFailed"] = report.VerifyFailed,
                        ["startedAt"] = report.Started.ToString("o"),
                        ["finishedAt"] = report.Finished.ToString("o"),
                        ["elapsedSeconds"] = (report.Finished - report.Started).TotalSeconds,
                        ["backupRoot"] = report.BackupRoot,
                        ["message"] = report.Message,
                        ["categories"] = new JsonArray(report.Categories.Select(c => (JsonNode)new JsonObject
                        {
                            ["key"] = c.Category.Key,
                            ["name"] = c.Category.Name,
                            ["files"] = c.Files,
                            ["bytes"] = c.Bytes,
                            ["skipped"] = c.Skipped,
                            ["backedUp"] = c.BackedUp,
                            ["verified"] = c.Verified,
                            ["verifyFailed"] = c.VerifyFailed
                        }).ToArray())
                    };
                    report.ReportPath = Path.Combine(report.BackupRoot, "report.json");
                    File.WriteAllText(report.ReportPath, root.ToJsonString(), new UTF8Encoding(false));
                }
            }
            catch (Exception ex)
            {
                report.ReportPath = null;
                report.ReportError = ex.GetType().Name + ": " + ex.Message;
            }
        }

        /// <summary>迁移失败时从备份恢复被覆盖文件；返回恢复数量，失败项记入 failures。</summary>
        private static int RestoreFromBackup(string backupRoot, string target, List<string> failures)
        {
            string filesRoot = string.IsNullOrEmpty(backupRoot) ? null : Path.Combine(backupRoot, "files");
            if (filesRoot == null || !Directory.Exists(filesRoot))
            {
                return 0;
            }

            int restored = 0;
            List<string> backupFiles;
            try
            {
                backupFiles = Directory.EnumerateFiles(filesRoot, "*", SearchOption.AllDirectories).ToList();
            }
            catch (Exception ex)
            {
                failures.Add("无法枚举备份目录: " + ex.Message);
                return 0;
            }

            foreach (string backupFile in backupFiles)
            {
                string rel = backupFile.Substring(filesRoot.Length).TrimStart('\\');
                string dst = Path.Combine(target, rel);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(dst) ?? target);
                    if (File.Exists(dst))
                    {
                        File.SetAttributes(dst, FileAttributes.Normal);
                    }

                    File.Copy(backupFile, dst, true);
                    restored++;
                }
                catch (Exception ex)
                {
                    failures.Add("恢复 " + rel + " 失败: " + ex.Message);
                }
            }

            return restored;
        }

        private static int RemoveCreated(List<string> createdFiles, List<string> failures)
        {
            int removed = 0;
            foreach (string file in createdFiles)
            {
                try
                {
                    if (File.Exists(file))
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                        File.Delete(file);
                        removed++;
                    }
                }
                catch (Exception ex)
                {
                    failures.Add("删除新建文件 " + Path.GetFileName(file) + " 失败: " + ex.Message);
                }
            }

            return removed;
        }

        /// <summary>把绝对路径规范化为不带末尾分隔符的完整路径（保留盘符根）。</summary>
        internal static string NormalizeDir(string dir)
        {
            string full = Path.GetFullPath(dir);
            string root = Path.GetPathRoot(full) ?? "";
            while (full.Length > root.Length &&
                   (full.EndsWith("\\", StringComparison.Ordinal) || full.EndsWith("/", StringComparison.Ordinal)))
            {
                full = full.Substring(0, full.Length - 1);
            }

            return full;
        }

        /// <summary>取相对路径；若文件不在 root 之下则抛异常（不静默算错）。</summary>
        private static string RelativeTo(string root, string file)
        {
            if (file.Length > root.Length &&
                file.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                (file[root.Length] == '\\' || file[root.Length] == '/'))
            {
                return file.Substring(root.Length).TrimStart('\\', '/');
            }

            throw new IOException("路径不在预期目录内: " + file);
        }

        private static void RemoveEmptyDirs(List<string> createdDirs, string target)
        {
            string targetFull = Path.GetFullPath(target).TrimEnd('\\');
            foreach (string dir in createdDirs.OrderByDescending(d => d.Length))
            {
                string current = dir;
                while (current.Length > targetFull.Length &&
                       Directory.Exists(current) &&
                       !Directory.EnumerateFileSystemEntries(current).Any())
                {
                    try
                    {
                        Directory.Delete(current);
                    }
                    catch (Exception)
                    {
                        break;
                    }

                    current = Path.GetDirectoryName(current);
                }
            }
        }
    }
}
