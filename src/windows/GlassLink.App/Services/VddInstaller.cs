using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using GlassLink.Core.Vdd;

namespace GlassLink.Services;

internal static class VddInstaller
{
    public static string DriverFolder => Path.Combine(AppContext.BaseDirectory, "vdd");

    public static bool HasBundledDriver =>
        File.Exists(Path.Combine(DriverFolder, "MttVDD.inf")) &&
        File.Exists(Path.Combine(DriverFolder, "MttVDD.dll")) &&
        File.Exists(Path.Combine(DriverFolder, "nefconw.exe"));

    public static bool Install(out string error)
    {
        error = string.Empty;
        if (!HasBundledDriver)
        {
            error = "安装目录缺少 vdd 驱动文件";
            return false;
        }

        var script = Path.Combine(Path.GetTempPath(), "glasslink-install-vdd.ps1");
        try
        {
            File.WriteAllText(script, BuildScript(DriverFolder), new UTF8Encoding(true));
            var info = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using var proc = Process.Start(info);
            if (proc == null)
            {
                error = "无法启动安装程序";
                return false;
            }

            if (!proc.WaitForExit(180000))
            {
                error = "驱动安装超时";
                return false;
            }

            if (proc.ExitCode != 0)
            {
                error = $"驱动安装失败（退出码 {proc.ExitCode}）";
                return false;
            }

            for (var i = 0; i < 40; i++)
            {
                if (VirtualDisplayDriver.IsInstalled())
                {
                    return true;
                }

                Thread.Sleep(500);
            }

            error = "驱动已安装但未响应";
            return false;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "已取消管理员授权";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string BuildScript(string folder)
    {
        var raw = """
            $ErrorActionPreference = 'Stop'
            $dir = '__DRIVER_DIR__'
            $nef = Join-Path $dir 'nefconw.exe'
            $inf = Join-Path $dir 'MttVDD.inf'
            $classGuid = '4D36E968-E325-11CE-BFC1-08002BE10318'
            $LASTEXITCODE = 0
            & $nef --remove-device-node --hardware-id 'Root\MttVDD' --class-guid $classGuid 2>$null | Out-Null
            & $nef --create-device-node --class-name 'Display' --class-guid $classGuid --hardware-id 'Root\MttVDD' | Out-Null
            if ($LASTEXITCODE -ne 0) { exit 3 }
            & $nef --install-driver --inf-path $inf | Out-Null
            if ($LASTEXITCODE -ne 0) { exit 4 }
            $dest = 'C:\VirtualDisplayDriver'
            New-Item -ItemType Directory -Force -Path $dest | Out-Null
            $settings = Join-Path $dest 'vdd_settings.xml'
            if (-not (Test-Path $settings)) { Copy-Item (Join-Path $dir 'vdd_settings.xml') $settings }
            Copy-Item (Join-Path $dir 'LICENSE.txt') (Join-Path $dest 'LICENSE.txt') -Force
            Start-Sleep -Seconds 2
            exit 0
            """;
        return raw.Replace("__DRIVER_DIR__", folder.Replace("'", "''"));
    }
}
