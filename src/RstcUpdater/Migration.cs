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
    }

    internal sealed class CategoryStat
    {
        public Migration.Category Category;
        public int Files;
        public long Bytes;
        public int Existing;
        public int Skipped;
        public int BackedUp;
        public int Verified;
        public int VerifyFailed;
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
        public DateTime Started;
        public DateTime Finished;
        public bool Cancelled;
        public bool Failed;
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
            new Category { Key = "settings", Name = "游戏设置与键位", Paths = new[] { "options.txt", "servers.dat" } }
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

        /// <summary>把用户选择的路径解析成来源列表：.minecraft 根、versions 目录或实例目录都可。</summary>
        public static List<MigrationSource> ResolveSources(string path)
        {
            var result = new List<MigrationSource>();
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return result;
            }

            string full = Path.GetFullPath(path).TrimEnd('\\');
            if (LooksLikeInstance(full))
            {
                string name = Path.GetFileName(full);
                string root = GuessRoot(full);
                result.Add(new MigrationSource
                {
                    Root = root,
                    Name = name,
                    Dir = full,
                    IsExternal = !string.Equals(Path.GetFileName(root), ".minecraft", StringComparison.OrdinalIgnoreCase)
                });
                return result;
            }

            string versions = Path.Combine(full, "versions");
            string scanDir = Directory.Exists(versions) ? versions : full;
            if (!Directory.Exists(scanDir))
            {
                return result;
            }

            foreach (string dir in Directory.GetDirectories(scanDir))
            {
                if (LooksLikeInstance(dir))
                {
                    string name = Path.GetFileName(dir);
                    result.Add(new MigrationSource
                    {
                        Root = full,
                        Name = name,
                        Dir = dir,
                        IsExternal = !string.Equals(Path.GetFileName(full), ".minecraft", StringComparison.OrdinalIgnoreCase)
                    });
                }
            }

            result.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
            return result;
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

        /// <summary>把类别解析成实际源路径（支持 XaeroWaypoints* 多目录）。</summary>
        private static List<string> ResolvePaths(string instanceDir, Category category, string path)
        {
            var result = new List<string>();
            if (category.NeedsWildcard && path == "XaeroWaypoints")
            {
                if (Directory.Exists(instanceDir))
                {
                    result.AddRange(Directory.GetDirectories(instanceDir, "XaeroWaypoints*"));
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

        /// <summary>列出「类别 + 源→目标」文件对（绝对路径）。</summary>
        private static List<(Category Category, string Src, string Dst)> BuildOperations(MigrationSource source, string targetDir, IEnumerable<Category> categories)
        {
            var operations = new List<(Category, string, string)>();
            foreach (var category in categories)
            {
                foreach (string path in category.Paths)
                {
                    foreach (string src in ResolvePaths(source.Dir, category, path))
                    {
                        if (Directory.Exists(src))
                        {
                            string dstRoot = Path.Combine(targetDir, Path.GetFileName(src));
                            foreach (string file in SafeEnumerateFiles(src))
                            {
                                string rel = file.Substring(src.Length).TrimStart('\\');
                                operations.Add((category, file, Path.Combine(dstRoot, rel)));
                            }
                        }
                        else
                        {
                            operations.Add((category, src, Path.Combine(targetDir, path)));
                        }
                    }
                }
            }

            return operations;
        }

        private static IEnumerable<string> SafeEnumerateFiles(string dir)
        {
            try
            {
                return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList();
            }
            catch (Exception)
            {
                return Enumerable.Empty<string>();
            }
        }

        /// <summary>预览：每个类别的文件数、字节数、目标同名数。</summary>
        public static List<CategoryStat> Analyze(MigrationSource source, string targetDir, IEnumerable<Category> categories)
        {
            var stats = new List<CategoryStat>();
            foreach (var category in categories)
            {
                var stat = new CategoryStat { Category = category };
                foreach (var op in BuildOperations(source, targetDir, new[] { category }))
                {
                    stat.Files++;
                    try
                    {
                        stat.Bytes += new FileInfo(op.Src).Length;
                    }
                    catch (Exception)
                    {
                    }

                    if (File.Exists(op.Dst))
                    {
                        stat.Existing++;
                    }
                }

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
                            try
                            {
                                total += Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)
                                    .Sum(f => new FileInfo(f).Length);
                            }
                            catch (Exception)
                            {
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

            var ops = BuildOperations(source, targetDir, categories);
            long totalBytes = 0;
            foreach (var op in ops)
            {
                try
                {
                    totalBytes += new FileInfo(op.Src).Length;
                }
                catch (Exception)
                {
                }
            }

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

            string sourceFull = Path.GetFullPath(source.Dir).TrimEnd('\\');
            string targetFull = Path.GetFullPath(targetDir).TrimEnd('\\');
            if (string.Equals(sourceFull, targetFull, StringComparison.OrdinalIgnoreCase) ||
                sourceFull.StartsWith(targetFull + "\\", StringComparison.OrdinalIgnoreCase) ||
                targetFull.StartsWith(sourceFull + "\\", StringComparison.OrdinalIgnoreCase))
            {
                report.Message = "源与目标目录重叠，已拒绝迁移: " + sourceFull + " -> " + targetFull;
                FinishReport(report, false);
                return false;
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
            var failures = new List<string>();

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

                        string rel = op.Dst.Substring(targetFull.Length).TrimStart('\\');
                        string backup = Path.Combine(backupRoot, "files", rel);
                        Directory.CreateDirectory(Path.GetDirectoryName(backup) ?? Path.Combine(backupRoot, "files"));
                        File.Copy(op.Dst, backup, true);
                        report.BackedUp++;
                        stat.BackedUp++;
                    }

                    CopyFile(op.Src, op.Dst, ref bytesDone, totalBytes, filesDone, ops.Count, progress);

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
                        failures.Add(Path.GetFileName(op.Dst));
                    }

                    if (!existed)
                    {
                        createdFiles.Add(op.Dst);
                    }

                    stat.Files++;
                    stat.Bytes += SafeLength(op.Src);
                    report.Files++;
                    report.Bytes += SafeLength(op.Src);
                    filesDone++;
                }

                report.Message = BuildSummary(report);
                FinishReport(report, true);
                return true;
            }
            catch (OperationCanceledException)
            {
                int restored = RestoreFromBackup(backupRoot, targetFull);
                int removed = RemoveCreated(createdFiles);
                RemoveEmptyDirs(createdDirs, targetFull);
                report.Cancelled = true;
                report.Message = "迁移已取消并回滚（恢复 " + restored + " 个被覆盖文件，删除 " + removed + " 个新建文件）";
                FinishReport(report, false);
                return false;
            }
            catch (Exception ex)
            {
                int restored = RestoreFromBackup(backupRoot, targetFull);
                int removed = RemoveCreated(createdFiles);
                RemoveEmptyDirs(createdDirs, targetFull);
                report.Message = "迁移失败: " + ex.GetType().Name + ": " + ex.Message +
                                 "；已回滚（恢复 " + restored + " 个被覆盖文件，删除 " + removed + " 个新建文件）";
                if (Directory.Exists(backupRoot))
                {
                    report.Message += "；备份保留在 " + backupRoot;
                }

                report.Failed = true;
                FinishReport(report, false);
                return false;
            }
        }

        private static void CopyFile(string src, string dst, ref long bytesDone, long totalBytes, int filesDone, int filesTotal,
            Action<long, long, int, int, string> progress)
        {
            const int bufferSize = 1024 * 1024;
            var buffer = new byte[bufferSize];
            using (var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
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
            catch (Exception)
            {
                report.ReportPath = null;
            }
        }

        /// <summary>迁移失败时从备份恢复被覆盖文件；返回恢复数量。</summary>
        private static int RestoreFromBackup(string backupRoot, string target)
        {
            if (string.IsNullOrEmpty(backupRoot) || !Directory.Exists(Path.Combine(backupRoot, "files")))
            {
                return 0;
            }

            int restored = 0;
            string filesRoot = Path.Combine(backupRoot, "files");
            foreach (string backupFile in Directory.EnumerateFiles(filesRoot, "*", SearchOption.AllDirectories))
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
                catch (Exception)
                {
                }
            }

            return restored;
        }

        private static int RemoveCreated(List<string> createdFiles)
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
                catch (Exception)
                {
                }
            }

            return removed;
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
