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
            var language = SettingsValidator.DetectDefaultLanguage();
            MessageBox.Show(
                $"{NativeText.Get(language, "startup.failure")}\n\n{ex.Message}\n\n{ex.GetType().Name}",
                "LOTRO Plugin Checker",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
