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
