using LotroPluginChecker.Core;

namespace LotroPluginChecker;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        try
        {
            var paths = AppPaths.Create();
            Application.Run(new MainForm(paths));
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"LOTRO Plugin Checker n'a pas pu démarrer.\n\n{ex.Message}\n\n{ex.GetType().Name}",
                "LOTRO Plugin Checker",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
