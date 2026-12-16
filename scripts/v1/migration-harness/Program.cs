using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using RstcUpdater;

// 5.4.0 迁移失败路径回归：reviewer-518 的 F1/F2/F3、W1、W3、W4 必须真实可复现。
// 构建前先 dotnet build src\RstcUpdater\RstcUpdater.csproj -c Release（csproj 引用 bin\Release\net48\RstcUpdater.exe）。
internal static class Program
{
    private static int _failures;
    private static string _root;

    private static int Main()
    {
        _root = Path.Combine(Path.GetTempPath(), "rstc-migharness-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(_root);
        try
        {
            DotSegmentTarget();
            CancelMidCopy();
            VerifyFailureRollsBack();
            RollbackFailureReported();
            CopyFailureOnReadOnlyTargetIsRolledBack();
            RootLooksLikeInstance();
            ClientRootWithMinecraftFolder();
            AllVersionDirsCanBeListed();
            ParentFolderWithSeveralClientRoots();
            SavedHotbarCategory();
            JunctionIsNotFollowed();
        }
        catch (Exception ex)
        {
            Console.WriteLine("UNEXPECTED " + ex);
            _failures++;
        }
        finally
        {
            try
            {
                ClearReadOnly(_root);
                Directory.Delete(_root, true);
            }
            catch (Exception ex)
            {
                Console.WriteLine("cleanup: " + ex.Message);
            }
        }

        Console.WriteLine(_failures == 0 ? "MIGRATION_HARNESS=PASS" : "MIGRATION_HARNESS=FAIL failures=" + _failures);
        return _failures == 0 ? 0 : 1;
    }

    private static void Check(string name, bool condition, string detail = "")
    {
        if (!condition)
        {
            _failures++;
        }

        Console.WriteLine((condition ? "[OK]   " : "[FAIL] ") + name + (string.IsNullOrEmpty(detail) ? "" : " :: " + detail));
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, text, Encoding.UTF8);
    }

    private static string NewGame(string name)
    {
        string game = Path.Combine(_root, name);
        Write(Path.Combine(game, "versions", "T", "saves", "w", "level.dat"), "TARGET");
        Write(Path.Combine(game, "versions", "S", "saves", "w", "level.dat"), "SOURCE");
        return game;
    }

    private static MigrationSource Src(string game, string name = "S")
    {
        return new MigrationSource { Root = game, Name = name, Dir = Path.Combine(game, "versions", name), IsExternal = false };
    }

    private static List<Migration.Category> Cats(params string[] keys)
    {
        return Migration.Categories.Where(c => keys.Contains(c.Key)).ToList();
    }

    private static string TargetFile(string game, string instance = "T")
    {
        return Path.Combine(game, "versions", instance, "saves", "w", "level.dat");
    }

    private static void ClearReadOnly(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
        {
            try { File.SetAttributes(file, FileAttributes.Normal); } catch { }
        }
    }

    // F2：目标路径带 "." 段时，之前的备份相对路径会算错、回滚认错位置。
    private static void DotSegmentTarget()
    {
        string game = NewGame("dot");
        string dotted = Path.Combine(game, "versions", ".", "T", ".");
        bool ok = Migration.Run(Src(game), dotted, Cats("saves"), ConflictMode.Backup, () => false, null, out MigrationReport report);
        string normalized = Path.GetFullPath(Path.Combine(game, "versions", "T")).TrimEnd('\\');
        Check("F2 点段目标迁移成功", ok, report.Message);
        Check("F2 目标文件为新内容", File.Exists(TargetFile(game)) && File.ReadAllText(TargetFile(game)) == "SOURCE");
        Check("F2 报告目标为规范化路径", string.Equals(report.TargetDir, normalized, StringComparison.OrdinalIgnoreCase), report.TargetDir);
        Check("F2 被覆盖文件已进备份", report.BackedUp == 1 &&
            Directory.GetFiles(game, "level.dat", SearchOption.AllDirectories)
                .Any(f => f.IndexOf("rstc-backup", StringComparison.OrdinalIgnoreCase) >= 0 && File.ReadAllText(f) == "TARGET"));
        Check("F2 报告写在备份目录（游戏目录内）", !string.IsNullOrEmpty(report.ReportPath) && File.Exists(report.ReportPath) &&
            report.ReportPath.StartsWith(game, StringComparison.OrdinalIgnoreCase) && report.ReportPath.IndexOf("rstc-backup", StringComparison.OrdinalIgnoreCase) >= 0,
            report.ReportPath ?? report.ReportError);
    }

    // F3：新文件写到一半被取消时，半成品必须被回滚删除；被覆盖的旧文件必须恢复。
    private static void CancelMidCopy()
    {
        string game = Path.Combine(_root, "cancel");
        Write(Path.Combine(game, "versions", "T", "saves", "aaa_small.dat"), "OLD-A");
        Write(Path.Combine(game, "versions", "S", "saves", "aaa_small.dat"), "NEW-A");
        string big = Path.Combine(game, "versions", "S", "saves", "zzz_big.bin");
        byte[] buffer = new byte[1 << 20];
        new Random(7).NextBytes(buffer);
        using (var stream = File.Create(big))
        {
            for (int i = 0; i < 48; i++)
            {
                stream.Write(buffer, 0, buffer.Length);
            }
        }

        bool cancel = false;
        bool ok = Migration.Run(Src(game), Path.Combine(game, "versions", "T"), Cats("saves"), ConflictMode.Backup,
            () => cancel,
            (done, total, doneFiles, totalFiles, current) => { if (doneFiles >= 1) { cancel = true; } },
            out MigrationReport report);
        string small = Path.Combine(game, "versions", "T", "saves", "aaa_small.dat");
        string partial = Path.Combine(game, "versions", "T", "saves", "zzz_big.bin");
        Check("F3 取消不算成功", !ok && report.Cancelled && !report.Failed, report.Message);
        Check("F3 半成品新文件已删除", !File.Exists(partial), partial);
        Check("F3 被覆盖旧文件已恢复", File.Exists(small) && File.ReadAllText(small) == "OLD-A");
        Check("F3 报告如实：已回滚 1 恢复 1 删除", report.RolledBack && report.RollbackRestored == 1 && report.RollbackRemoved == 1,
            "rolledBack=" + report.RolledBack + " restored=" + report.RollbackRestored + " removed=" + report.RollbackRemoved);
    }

    // F1：写入后校验失败必须走失败+回滚，而不是回滚后仍报告成功。
    private static void VerifyFailureRollsBack()
    {
        string game = NewGame("verify");
        Environment.SetEnvironmentVariable("RSTC_TEST_FORCE_VERIFY_FAIL", "1");
        bool ok;
        MigrationReport report;
        try
        {
            ok = Migration.Run(Src(game), Path.Combine(game, "versions", "T"), Cats("saves"), ConflictMode.Backup, () => false, null, out report);
        }
        finally
        {
            Environment.SetEnvironmentVariable("RSTC_TEST_FORCE_VERIFY_FAIL", null);
        }

        Check("F1 校验失败返回失败", !ok && report.Failed && !report.Cancelled, report.Message);
        Check("F1 校验失败计数为 1", report.VerifyFailed == 1 && report.Verified == 0);
        Check("F1 校验失败已回滚旧文件", report.RolledBack && File.ReadAllText(TargetFile(game)) == "TARGET");
        Check("F1 失败信息含校验失败", (report.Message ?? "").Contains("校验失败"), report.Message);
    }

    // W3：回滚恢复不了备份时不能再说“已回滚”。这里在运行中删掉备份目录，回滚必然缺文件。
    private static void RollbackFailureReported()
    {
        string game = NewGame("rollbackfail");
        string backupRoot = null;
        Environment.SetEnvironmentVariable("RSTC_TEST_FORCE_VERIFY_FAIL", "1");
        bool ok;
        MigrationReport report;
        try
        {
            ok = Migration.Run(Src(game), Path.Combine(game, "versions", "T"), Cats("saves"), ConflictMode.Backup,
                () => false,
                (done, total, doneFiles, totalFiles, current) =>
                {
                    if (backupRoot == null)
                    {
                        // GuessRoot 把备份放在 versions 的上级（游戏目录/rstc-backup）。
                        backupRoot = Directory.GetDirectories(game, "migrate_*", SearchOption.AllDirectories).FirstOrDefault();
                        if (backupRoot != null)
                        {
                            Directory.Delete(backupRoot, true);
                        }
                    }
                },
                out report);
        }
        finally
        {
            Environment.SetEnvironmentVariable("RSTC_TEST_FORCE_VERIFY_FAIL", null);
        }

        Check("W3 运行失败且备份文件确实缺失（测试前提）", !ok && backupRoot != null && !Directory.Exists(Path.Combine(backupRoot, "files")), backupRoot ?? "未找到备份目录");
        Check("W3 回滚不完整时不得声称已回滚", !report.RolledBack, "rolledBack=" + report.RolledBack);
        Check("W3 文案如实说明回滚未完全成功", (report.Message ?? "").Contains("回滚未完全成功"), report.Message);
        Check("W3 回滚结果数据一致（恢复 0 / 备份 1）", report.RollbackRestored == 0 && report.BackedUp == 1,
            "restored=" + report.RollbackRestored + " backedUp=" + report.BackedUp);
    }

    // 目标文件只读导致覆盖失败时，回滚要把只读文件恢复原内容并报告成功。
    private static void CopyFailureOnReadOnlyTargetIsRolledBack()
    {
        string game = NewGame("readonly");
        File.SetAttributes(TargetFile(game), FileAttributes.ReadOnly);
        bool ok = Migration.Run(Src(game), Path.Combine(game, "versions", "T"), Cats("saves"), ConflictMode.Backup, () => false, null, out MigrationReport report);
        Check("只读目标覆盖失败返回失败", !ok && report.Failed, report.Message);
        Check("只读目标失败后已回滚", report.RolledBack && report.RollbackRestored == 1 && File.ReadAllText(TargetFile(game)) == "TARGET");
        Check("只读目标失败信息含已回滚", (report.Message ?? "").Contains("已回滚"), report.Message);
    }

    // W1：游戏根目录本身像实例（有 options.txt、saves）但有 versions 实例时，应先枚举 versions。
    private static void RootLooksLikeInstance()
    {
        string game = Path.Combine(_root, "rootlooks");
        Write(Path.Combine(game, "options.txt"), "ROOT");
        Write(Path.Combine(game, "saves", "w", "level.dat"), "ROOT");
        Write(Path.Combine(game, "versions", "S", "saves", "w", "level.dat"), "SOURCE");
        var resolved = Migration.ResolveSources(game, game);
        Check("W1 versions 优先，不把根自身当来源", resolved.Count == 1 && resolved[0].Name == "S" && resolved[0].IsExternal == false,
            string.Join(",", resolved.Select(s => s.Name + "|" + s.Dir)));
        var single = Migration.ResolveSources(Path.Combine(game, "versions", "S"), game);
        Check("W1 直接指向实例目录仍可解析且为内部来源", single.Count == 1 && !single[0].IsExternal);
    }

    // 5.5.1：真实旧客户端目录是“客户端根\\.minecraft\\versions\\实例”，根目录本身没有 versions。
    private static void ClientRootWithMinecraftFolder()
    {
        string game = NewGame("nested-target");
        string client = Path.Combine(_root, "红石镇客户端26.3");
        string mc = Path.Combine(client, ".minecraft");
        string instance = Path.Combine(mc, "versions", "红石镇客户端");
        Write(Path.Combine(instance, "saves", "w", "level.dat"), "OLD");
        Write(Path.Combine(instance, "options.txt"), "lang:zh_cn\n");
        Write(Path.Combine(mc, "versions", "26.3", "26.3.json"), "{}");
        Write(Path.Combine(mc, "versions", "fabric-loader-0.20.1-26.3", "fabric.mod.json"), "{}");

        var fromClient = Migration.ResolveSources(client, game);
        Check("N1 选含 .minecraft 的客户端根能找到旧实例",
            fromClient.Count == 1 && fromClient[0].Name == "红石镇客户端" &&
            string.Equals(fromClient[0].Dir, instance, StringComparison.OrdinalIgnoreCase),
            string.Join(",", fromClient.Select(s => s.Name + "|" + s.Dir)));
        Check("N1 客户端根来源标为外部", fromClient.Count == 1 && fromClient[0].IsExternal);

        var fromMc = Migration.ResolveSources(mc, game);
        Check("N1 直接选 .minecraft 仍能解析", fromMc.Count == 1 && string.Equals(fromMc[0].Dir, instance, StringComparison.OrdinalIgnoreCase));
        var fromVersions = Migration.ResolveSources(Path.Combine(mc, "versions"), game);
        Check("N1 直接选 versions 仍能解析", fromVersions.Count == 1 && string.Equals(fromVersions[0].Dir, instance, StringComparison.OrdinalIgnoreCase));
        var fromInstance = Migration.ResolveSources(instance, game);
        Check("N1 直接选实例目录仍能解析", fromInstance.Count == 1 && string.Equals(fromInstance[0].Dir, instance, StringComparison.OrdinalIgnoreCase));
    }

    // 5.5.1：选到装着多个客户端的上一级，应列出每个客户端里的真实实例，不只碰运气取第一个像实例的目录。
    private static void ParentFolderWithSeveralClientRoots()
    {
        string game = NewGame("family-target");
        string family = Path.Combine(_root, "红石镇客户端");
        string nestedA = Path.Combine(family, "红石镇客户端26.3", ".minecraft", "versions", "红石镇客户端");
        Write(Path.Combine(nestedA, "saves", "w", "level.dat"), "A");
        string rootB = Path.Combine(family, "红石镇客户端1.21.10");
        Write(Path.Combine(rootB, "versions", "旧版", "saves", "w", "level.dat"), "B");
        string nestedC = Path.Combine(family, "红石镇1.20.1定制客户端", ".minecraft", "versions", "RIAFst");
        Write(Path.Combine(nestedC, "mods", "a.jar"), "C");
        // .minecraft 根自己也有 options/mods/saves，但有 versions 实例时不能把它本身当来源。
        Write(Path.Combine(family, "红石镇1.20.1定制客户端", ".minecraft", "mods", "stale.jar"), "ROOT");

        var all = Migration.ResolveSources(family, game);
        var dirs = all.Select(s => s.Dir.ToLowerInvariant()).ToList();
        Check("N2 上级目录能解析到所有客户端根下的实例",
            dirs.Contains(nestedA.ToLowerInvariant()) && dirs.Contains(nestedC.ToLowerInvariant()) &&
            all.Any(s => s.Name == "旧版" && s.Dir.StartsWith(rootB, StringComparison.OrdinalIgnoreCase)),
            string.Join(" | ", all.Select(s => s.Name + "|" + s.Dir)));
        Check("N2 结果去重", dirs.Count == dirs.Distinct().Count());
        Check("N2 有 versions 实例时不把 .minecraft 根当作另一个实例", !all.Any(s => s.Name == ".minecraft"));
    }

    // 5.5.2：用户在游戏目录上点选时，versions 下每个版本目录（包括只有版本文件的）都必须能列出来。
    // 默认发现仍只列带玩家数据的实例，供旧流程和默认 CLI 使用；向导/CLI 显式选择时会传 includeEmptyVersions。
    private static void AllVersionDirsCanBeListed()
    {
        string game = NewGame("all-versions-target");
        string client = Path.Combine(_root, "多版本客户端");
        string versions = Path.Combine(client, ".minecraft", "versions");
        Write(Path.Combine(versions, "红石镇客户端", "options.txt"), "lang:zh_cn\n");
        Write(Path.Combine(versions, "26.3", "26.3.json"), "{}");
        Write(Path.Combine(versions, "fabric-loader-0.20.1-26.3", "26.3.json"), "{}");
        Write(Path.Combine(versions, "无关文件.txt"), "not a version directory");

        var byDefault = Migration.ResolveSources(client, game);
        Check("N3 默认发现仍只列有玩家数据的实例",
            byDefault.Count == 1 && byDefault[0].Name == "红石镇客户端" && byDefault[0].HasPlayerData,
            string.Join(" | ", byDefault.Select(s => s.Name + "|" + s.HasPlayerData)));

        var listed = Migration.ResolveSources(client, game, includeEmptyVersions: true);
        var names = new HashSet<string>(listed.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
        Check("N3 includeEmptyVersions 列出 versions 下全部版本目录（不列普通文件）",
            listed.Count == 3 && names.Contains("红石镇客户端") && names.Contains("26.3") &&
            names.Contains("fabric-loader-0.20.1-26.3"),
            string.Join(" | ", listed.Select(s => s.Name + "|" + s.HasPlayerData)));
        Check("N3 只有含玩家数据的版本标为 HasPlayerData",
            listed.Count(s => s.HasPlayerData) == 1 &&
            listed.Single(s => s.HasPlayerData).Name == "红石镇客户端" &&
            listed.Count(s => !s.HasPlayerData) == 2);
        Check("N3 列出的目录都在所选客户端下且是外部来源",
            listed.All(s => s.IsExternal && s.Dir.StartsWith(versions, StringComparison.OrdinalIgnoreCase)));
    }

    // 5.5.4：Minecraft 的「已保存的快捷栏」= 实例根目录 hotbar.nbt，应可单独选择，也随全部迁移带走。
    private static void SavedHotbarCategory()
    {
        string game = NewGame("hotbar");
        string target = Path.Combine(game, "versions", "T");
        string sourceHotbar = Path.Combine(game, "versions", "S", "hotbar.nbt");
        string targetHotbar = Path.Combine(target, "hotbar.nbt");
        byte[] hotbarBytes = new byte[] { 0x0A, 0x00, 0x00, 0x09, 0x00, 0x01, 0x38, 0x41, 0x42 };
        byte[] oldHotbar = new byte[] { 0x0A, 0x00, 0x00, 0x09, 0x00, 0x01, 0x38, 0x4F, 0x4C, 0x44 };
        File.WriteAllBytes(sourceHotbar, hotbarBytes);
        File.WriteAllBytes(targetHotbar, oldHotbar);

        Check("H1 白名单含已保存的快捷栏 hotbar.nbt",
            Migration.Categories.Any(c => c.Key == "hotbar" && c.Name == "已保存的快捷栏" &&
                                          c.Paths.Length == 1 && c.Paths[0] == "hotbar.nbt"));
        var stat = Migration.Analyze(Src(game), target, Cats("hotbar"));
        Check("H1 预览统计 hotbar.nbt 与目标同名文件",
            stat.Count == 1 && stat[0].Category.Key == "hotbar" && stat[0].Files == 1 &&
            stat[0].Bytes == hotbarBytes.Length && stat[0].Existing == 1 && stat[0].ExistingBytes == oldHotbar.Length,
            $"files={stat.Sum(s => s.Files)} existing={stat.Sum(s => s.Existing)}");
        bool ok = Migration.Run(Src(game), target, Cats("hotbar"), ConflictMode.Backup, () => false, null, out MigrationReport report);
        Check("H1 hotbar.nbt 单独选类别迁移成功", ok, report.Message);
        Check("H1 目标 hotbar.nbt 为新内容、源未改动",
            File.ReadAllBytes(targetHotbar).SequenceEqual(hotbarBytes) && File.ReadAllBytes(sourceHotbar).SequenceEqual(hotbarBytes));
        Check("H1 原快捷栏被备份",
            report.BackedUp == 1 && Directory.GetFiles(game, "hotbar.nbt", SearchOption.AllDirectories)
                .Any(f => f.IndexOf("rstc-backup", StringComparison.OrdinalIgnoreCase) >= 0 && File.ReadAllBytes(f).SequenceEqual(oldHotbar)));
        var statAfter = Migration.Analyze(Src(game), target, Cats("hotbar"));
        Check("H1 迁移后重扫识别同名 hotbar", statAfter.Count == 1 && statAfter[0].Existing == 1 && statAfter[0].Files == 1);

        int calls = 0;
        int last = 0;
        int previous = 0;
        bool monotonic = true;
        var all = Migration.Analyze(Src(game), target, Cats("saves", "hotbar"), n =>
        {
            calls++;
            if (n < previous)
            {
                monotonic = false;
            }
            previous = n;
            last = n;
        });
        int total = all.Sum(s => s.Files);
        Check("H2 扫描进度回调报告累计文件数且单调递增",
            calls > 0 && calls == total && last == total && monotonic,
            $"calls={calls} last={last} total={total}");
        Check("H2 不传进度回调仍可正常扫描", Migration.Analyze(Src(game), target, Cats("saves", "hotbar")).Sum(s => s.Files) == total);
    }

    // W4：来源里的联接/符号链接不得跟随（会把外部文件复制进来或成环）。
    private static void JunctionIsNotFollowed()
    {
        string game = NewGame("junction");
        string secret = Path.Combine(_root, "secret");
        Write(Path.Combine(secret, "secret.txt"), "SECRET");
        string link = Path.Combine(game, "versions", "S", "saves", "link");
        var start = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + secret + "\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using (var process = Process.Start(start))
        {
            process.WaitForExit(15000);
        }

        if (!Directory.Exists(link))
        {
            Check("W4 测试前提：联接创建成功", false, link);
            return;
        }

        var stats = Migration.Analyze(Src(game), Path.Combine(game, "versions", "T"), Cats("saves"));
        Check("W4 扫描报告联接为问题", stats.Any(s => s.Errors.Count > 0),
            string.Join(" | ", stats.SelectMany(s => s.Errors).Take(2)));
        bool ok = Migration.Run(Src(game), Path.Combine(game, "versions", "T"), Cats("saves"), ConflictMode.Backup, () => false, null, out MigrationReport report);
        Check("W4 含联接来源拒绝迁移且不写入", !ok && (report.Message ?? "").Contains("无法完整读取"), report.Message);
        Check("W4 目标保持原样、秘密文件未被读入目标", File.ReadAllText(TargetFile(game)) == "TARGET" &&
            !Directory.GetFiles(Path.Combine(game, "versions", "T"), "*", SearchOption.AllDirectories).Any(f => File.ReadAllText(f) == "SECRET"));
        Directory.Delete(link);
    }
}
