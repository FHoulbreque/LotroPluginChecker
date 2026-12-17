using System.Diagnostics;

namespace LotroPluginChecker.Core;

public static class GameProcessDetector
{
    private static readonly string[] ProcessNames = { "lotroclient64", "lotroclient" };

    public static bool IsGameRunning()
    {
        foreach (var name in ProcessNames)
        {
            try
            {
                var processes = Process.GetProcessesByName(name);
                try
                {
                    if (processes.Length > 0) return true;
                }
                finally
                {
                    foreach (var process in processes) process.Dispose();
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                // If process inspection is unavailable, do not block read-only or backup actions.
            }
        }
        return false;
    }
}
