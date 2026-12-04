using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

// 竹林鸟朱雀 Hub 安装程序
// 单文件：内嵌 payload.zip（app + driver），解包到 Program Files，
// 用 pnputil 注册驱动与 APO，建快捷方式，最后启动主程序。
internal static class Setup
{
    private const string Ver = "2.0.5";
    private static string _log;

    private static readonly string TargetDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ZhubHub");

    private static void Log(string s)
    {
        try { File.AppendAllText(_log, s + "\r\n", Encoding.UTF8); } catch { }
        Console.WriteLine(s);
    }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        _log = Path.Combine(Path.GetTempPath(), "zhub-setup.log");
        try { File.Delete(_log); } catch { }

        string target = TargetDir;
        bool extractOnly = false;
        bool silent = false;
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a.StartsWith("/dir=", StringComparison.OrdinalIgnoreCase)) target = a.Substring(5).Trim('"');
            else if (a.Equals("/extract", StringComparison.OrdinalIgnoreCase)) extractOnly = true;
            else if (a.Equals("/silent", StringComparison.OrdinalIgnoreCase)) silent = true;
        }

        Log("=== 竹林鸟朱雀 Hub 安装程序 " + Ver + " ===");
        Log("安装目录：" + target);
        Log("日志文件：" + _log);

        if (Environment.OSVersion.Version.Major < 6)
        {
            Log("需要 Windows 7 或更高版本。");
            return 1;
        }

        if (!extractOnly && !silent)
        {
            Console.WriteLine();
            Console.WriteLine("即将安装：驱动 + APO 音效组件 + 控制面板。");
            Console.WriteLine("请先把耳机插到 USB 口，安装过程中设备会短暂重启。");
            Console.WriteLine("按回车开始安装，按 Ctrl+C 取消…");
            try { Console.ReadLine(); } catch { }
        }

        // 1. 关闭正在运行的主程序
        if (!extractOnly) StopApp();

        // 2. 解包
        string tmp = Path.Combine(Path.GetTempPath(), "zhub-payload-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        try
        {
            Directory.CreateDirectory(tmp);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            {
                if (s == null) { Log("错误：安装包损坏（缺少 payload）。"); return 2; }
                string zip = Path.Combine(tmp, "payload.zip");
                using (FileStream fs = File.Create(zip)) s.CopyTo(fs);
                ZipFile.ExtractToDirectory(zip, tmp);
            }
            Log("已解包安装文件。");
        }
        catch (Exception ex)
        {
            Log("解包失败：" + ex.Message);
            return 2;
        }

        // 3. 复制到安装目录（保留 driver 与 app 的相对层级：app\bin\ZhubHub.exe + driver\apo\…）
        try
        {
            Directory.CreateDirectory(target);
            CopyDir(Path.Combine(tmp, "app"), Path.Combine(target, "app"));
            CopyDir(Path.Combine(tmp, "driver"), Path.Combine(target, "driver"));
            CopyFileIfExists(Path.Combine(tmp, "修复音效.cmd"), Path.Combine(target, "修复音效.cmd"));
            CopyFileIfExists(Path.Combine(tmp, "repair-apo.ps1"), Path.Combine(target, "repair-apo.ps1"));
            Log("程序文件已复制。");
        }
        catch (Exception ex)
        {
            Log("复制文件失败：" + ex.Message + "（请确认以管理员身份运行）");
            return 3;
        }

        string exe = Path.Combine(target, @"app\bin\ZhubHub.exe");
        if (extractOnly)
        {
            Log("仅解包模式完成：" + exe);
            Cleanup(tmp);
            return 0;
        }

        // 4. 驱动 + APO
        bool apoOk = InstallDriver(target, silent);
        Log(apoOk ? "APO 音效组件已注册。" : "警告：APO 注册状态未确认，可在安装后运行「修复音效」再试。");

        // 5. 快捷方式
        try
        {
            MakeShortcut(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "竹林鸟朱雀 Hub", exe);
            string menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "竹林鸟朱雀 Hub");
            Directory.CreateDirectory(menu);
            MakeShortcut(menu, "竹林鸟朱雀 Hub", exe, exe);
            string fixCmd = Path.Combine(target, "修复音效.cmd");
            if (File.Exists(fixCmd)) MakeShortcut(menu, "修复音效（管理员）", fixCmd, exe);
            Log("已创建桌面与开始菜单快捷方式。");
        }
        catch (Exception ex) { Log("创建快捷方式失败：" + ex.Message); }

        // 6. 卸载信息 + 卸载脚本
        WriteUninstall(target, exe);

        Cleanup(tmp);

        // 7. 启动
        if (!silent)
        {
            try
            {
                Process.Start(exe);
                Log("已启动控制面板。");
            }
            catch (Exception ex) { Log("启动失败：" + ex.Message); }
        }

        Log("=== 安装完成 ===");
        if (!silent)
        {
            Console.WriteLine("按回车退出…");
            try { Console.ReadLine(); } catch { }
        }
        return 0;
    }

    private static void StopApp()
    {
        try
        {
            Process[] ps = Process.GetProcessesByName("ZhubHub");
            if (ps.Length == 0) return;
            Log("检测到正在运行的旧版本，正在关闭…");
            foreach (Process p in ps)
            {
                try { p.CloseMainWindow(); } catch { }
            }
            for (int i = 0; i < 20; i++)
            {
                System.Threading.Thread.Sleep(250);
                if (Process.GetProcessesByName("ZhubHub").Length == 0) return;
            }
            foreach (Process p in Process.GetProcessesByName("ZhubHub"))
            {
                try { p.Kill(); } catch { }
            }
            System.Threading.Thread.Sleep(500);
        }
        catch { }
    }

    private static void CopyDir(string src, string dst)
    {
        if (!Directory.Exists(src)) return;
        Directory.CreateDirectory(dst);
        foreach (string f in Directory.GetFiles(src))
        {
            File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        }
        foreach (string d in Directory.GetDirectories(src))
        {
            CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
        }
    }

    private static void CopyFileIfExists(string src, string dst)
    {
        if (File.Exists(src)) File.Copy(src, dst, true);
    }

    private static void Cleanup(string dir)
    {
        try { Directory.Delete(dir, true); } catch { }
    }

    // ---------------- 驱动 ----------------
    private static string Pnputil(string args, bool echo)
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo("pnputil.exe", args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (echo && o.Trim().Length > 0) Log("  " + o.Trim().Replace("\r\n", "\r\n  "));
                return o;
            }
        }
        catch (Exception ex)
        {
            Log("  调用 pnputil 失败：" + ex.Message);
            return "";
        }
    }

    private static bool InstallDriver(string root, bool silent)
    {
        string drv = Path.Combine(root, "driver");
        string baseInf = Path.Combine(drv, @"base\CM002X1.Inf");
        string apoInf = Path.Combine(drv, @"apo\CM002X1_APO.inf");
        string extInf = Path.Combine(drv, @"ext\CM002X1_Ext.inf");
        if (!File.Exists(extInf))
        {
            Log("错误：驱动文件缺失，安装包不完整。");
            return false;
        }

        const string dev = @"USB\VID_0D8C&PID_0334&MI_00";

        Log("静默安装驱动包（需要 10~60 秒）…");
        Pnputil("/add-driver \"" + baseInf + "\" /install", false);
        Pnputil("/add-driver \"" + apoInf + "\" /install", false);
        Pnputil("/add-driver \"" + extInf + "\"", false);
        Pnputil("/add-driver \"" + baseInf + "\" /install", false);

        // 扩展包常因“已安装”陈旧记录被跳过：先删旧记录再重装
        string enumOut = Pnputil("/enum-drivers", false);
        string extOem = FindOem(enumOut, "cm002x1_ext");
        if (!string.IsNullOrEmpty(extOem))
        {
            Log("扩展包 " + extOem + " 清除陈旧记录后重装…");
            Pnputil("/delete-driver " + extOem + " /uninstall /force", false);
            System.Threading.Thread.Sleep(1500);
        }
        Pnputil("/add-driver \"" + extInf + "\" /install", false);

        Pnputil("/restart-device /deviceid \"" + dev + "\"", false);
        System.Threading.Thread.Sleep(2500);

        if (ApoRegistered()) return true;

        Log("未检测到 APO 注册，尝试整设备重装…");
        string list = Pnputil("/enum-devices /instanceid \"" + dev + "\"", false);
        // 直接用已知实例 ID 删除
        Pnputil("/remove-device \"" + dev + "\\6&2d7ffe23&0&0000\"", false);
        System.Threading.Thread.Sleep(1500);
        Pnputil("/scan-devices", false);

        for (int i = 0; i < 12; i++)
        {
            System.Threading.Thread.Sleep(2500);
            if (ApoRegistered()) return true;
        }
        return ApoRegistered();
    }

    private static string FindOem(string enumOut, string token)
    {
        string[] blocks = enumOut.Split(new string[] { "\r\n\r\n", "\n\n" }, StringSplitOptions.RemoveEmptyEntries);
        foreach (string b in blocks)
        {
            if (b.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0) continue;
            int i = b.IndexOf("oem", StringComparison.OrdinalIgnoreCase);
            if (i < 0) continue;
            int j = i;
            while (j < b.Length && (char.IsLetterOrDigit(b[j]) || b[j] == '.')) j++;
            return b.Substring(i, j - i);
        }
        return null;
    }

    private static bool ApoRegistered()
    {
        const string cls = @"SYSTEM\CurrentControlSet\Control\Class\{5989fce8-9cd0-467d-8a6a-5419e31529d4}";
        const string sub = @"AudioEngine\AudioProcessingObjects\{22677C05-5EC6-443C-8082-8D4A1662F4A3}";
        try
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(cls))
            {
                if (k == null) return false;
                foreach (string name in k.GetSubKeyNames())
                {
                    using (RegistryKey a = k.OpenSubKey(name + "\\" + sub))
                    {
                        if (a == null) continue;
                        object fn = a.GetValue("FriendlyName");
                        if (fn != null && fn.ToString().Trim().Length > 0) return true;
                    }
                }
            }
        }
        catch { }
        return false;
    }

    // ---------------- 快捷方式 / 卸载 ----------------
    private static void MakeShortcut(string dir, string name, string target)
    {
        MakeShortcut(dir, name, target, target);
    }

    private static void MakeShortcut(string dir, string name, string target, string iconSource)
    {
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name + ".lnk");

        Type t = Type.GetTypeFromProgID("WScript.Shell");
        if (t == null) return;
        object shell = Activator.CreateInstance(t);
        object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
        Type lt = lnk.GetType();
        lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
        lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(target) });
        lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { iconSource + ",0" });
        lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "竹林鸟朱雀耳机控制面板" });
        lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
    }

    private static void WriteUninstall(string root, string exe)
    {
        try
        {
            string cmd = Path.Combine(root, "卸载.cmd");
            string body =
                "@echo off\r\n" +
                "chcp 936 >nul\r\n" +
                "title 卸载 竹林鸟朱雀 Hub\r\n" +
                "net session >nul 2>&1\r\n" +
                "if errorlevel 1 (\r\n" +
                "  powershell -NoProfile -Command \"Start-Process -FilePath '%~f0' -Verb RunAs\"\r\n" +
                "  exit /b\r\n" +
                ")\r\n" +
                "taskkill /im ZhubHub.exe /f >nul 2>&1\r\n" +
                "del /q \"%USERPROFILE%\\Desktop\\竹林鸟朱雀 Hub.lnk\" >nul 2>&1\r\n" +
                "rd /s /q \"%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\竹林鸟朱雀 Hub\" >nul 2>&1\r\n" +
                "reg delete \"HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\ZhubHub\" /f >nul 2>&1\r\n" +
                "echo 正在删除程序文件（驱动保留在系统中，可在设备管理器中手动卸载）…\r\n" +
                "cd /d \"%TEMP%\"\r\n" +
                "rd /s /q \"" + root + "\"\r\n" +
                "echo 卸载完成。\r\n" +
                "pause\r\n";
            File.WriteAllText(cmd, body, Encoding.GetEncoding(936));

            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ZhubHub"))
            {
                k.SetValue("DisplayName", "竹林鸟朱雀 Hub");
                k.SetValue("DisplayVersion", Ver);
                k.SetValue("Publisher", "zhulinniao");
                k.SetValue("InstallLocation", root);
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("UninstallString", "\"" + cmd + "\"");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }
        catch (Exception ex) { Log("写入卸载信息失败：" + ex.Message); }
    }
}
