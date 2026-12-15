using System;
using System.IO;
using System.Reflection;

class P
{
    static int fails = 0;
    static Type inst;

    static object Call(string name, params object[] args)
    {
        var m = inst.GetMethod(name, BindingFlags.Public | BindingFlags.Static);
        if (m == null) throw new Exception("missing method " + name);
        return m.Invoke(null, args);
    }

    static void Check(string label, bool cond)
    {
        Console.WriteLine((cond ? "PASS " : "FAIL ") + label);
        if (!cond) fails++;
    }

    static int Main(string[] a)
    {
        Assembly asm = Assembly.LoadFrom(a[0]);
        inst = asm.GetType("RstcUpdater.Installer", true);
        string root = Path.Combine(Path.GetTempPath(), "rstc-state-harness-work");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.CreateDirectory(Path.Combine(root, "versions"));

        string old = Path.Combine(root, "versions", "OLD");
        Directory.CreateDirectory(Path.Combine(old, "mods"));
        File.WriteAllText(Path.Combine(old, ".rstc-installing"), "x");
        File.WriteAllText(Path.Combine(old, "mods", "a.jar"), "x");
        Check("marker => incomplete", (bool)Call("IsIncompleteInstallation", root, "OLD"));
        File.WriteAllText(Path.Combine(old, "RSTC_version.txt"), "v1");
        Check("marker wins over RSTC_version.txt (marker is written only before verified end)", (bool)Call("IsIncompleteInstallation", root, "OLD"));
        File.Delete(Path.Combine(old, ".rstc-installing"));
        Check("without marker => not incomplete even when version.txt exists", !(bool)Call("IsIncompleteInstallation", root, "OLD"));

        string leg = Path.Combine(root, "versions", "LEG");
        Directory.CreateDirectory(leg);
        File.WriteAllText(Path.Combine(leg, "LEG.json"), "{}");
        Check("json without jar is NOT an RSTC incomplete install", !(bool)Call("IsIncompleteInstallation", root, "LEG"));
        File.WriteAllText(Path.Combine(leg, "LEG.jar"), "x");
        Check("json+jar (vanilla-like) => not incomplete", !(bool)Call("IsIncompleteInstallation", root, "LEG"));

        string fabric = Path.Combine(root, "versions", "fabric-loader-0.20.1-26.3");
        Directory.CreateDirectory(fabric);
        File.WriteAllText(Path.Combine(fabric, "fabric-loader-0.20.1-26.3.json"), "{}");
        Check("Fabric profile without jar is not incomplete", !(bool)Call("IsIncompleteInstallation", root, "fabric-loader-0.20.1-26.3"));
        File.WriteAllText(Path.Combine(fabric, ".rstc-installing"), "x");
        Check("Fabric profile id is excluded even if a stray marker exists", !(bool)Call("IsIncompleteInstallation", root, "fabric-loader-0.20.1-26.3"));
        string vanilla = Path.Combine(root, "versions", "26.3");
        Directory.CreateDirectory(vanilla);
        File.WriteAllText(Path.Combine(vanilla, ".rstc-installing"), "x");
        Check("vanilla version id is excluded from incomplete detection", !(bool)Call("IsIncompleteInstallation", root, "26.3"));

        string complete = Path.Combine(root, "versions", "COMPLETE");
        Directory.CreateDirectory(complete);
        File.WriteAllText(Path.Combine(complete, "RSTC_version.txt"), "v1");
        File.WriteAllText(Path.Combine(complete, "modrinth.index.json"), "{}");
        string refused = (string)Call("DeleteIncompleteInstallation", root, "COMPLETE");
        Check("refuses deleting complete instance (" + refused + ")", refused != null && Directory.Exists(complete));

        string d1 = Path.Combine(root, "versions", "DEL1");
        Directory.CreateDirectory(Path.Combine(d1, "mods"));
        File.WriteAllText(Path.Combine(d1, ".rstc-installing"), "x");
        File.WriteAllText(Path.Combine(d1, "mods", "a.jar"), "x");
        string err = (string)Call("DeleteIncompleteInstallation", root, "DEL1");
        Check("delete incomplete returns null (" + (err ?? "<null>") + ")", err == null);
        Check("deleted incomplete dir gone", !Directory.Exists(d1));

        Check("unsafe name rejected", !(bool)Call("IsIncompleteInstallation", root, "..\\versions"));
        string des = (string)Call("DeleteIncompleteInstallation", root, "..\\..");
        Check("unsafe name delete rejected (" + des + ")", des != null);
        Check("missing dir => not incomplete", !(bool)Call("IsIncompleteInstallation", root, "NOPE"));
        string mi = Path.Combine(root, "versions", "MI");
        Directory.CreateDirectory(mi);
        File.WriteAllText(Path.Combine(mi, "modrinth.index.json"), "{}");
        Check("modrinth.index.json without marker => not incomplete", !(bool)Call("IsIncompleteInstallation", root, "MI"));

        string empty = Path.Combine(root, "versions", "EMPTY");
        Directory.CreateDirectory(empty);
        Check("empty dir => not incomplete (no marker)", !(bool)Call("IsIncompleteInstallation", root, "EMPTY"));

        Directory.Delete(root, true);
        Console.WriteLine(fails == 0 ? "STATE_HARNESS=PASS" : "STATE_HARNESS=FAIL");
        return fails == 0 ? 0 : 1;
    }
}
