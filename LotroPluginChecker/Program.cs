using LotroPluginChecker.Core;

namespace LotroPluginChecker;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // The UI is rendered by WebView2. Avoid EnableVisualStyles here: in a
        // single-file publish WinForms writes a temporary activation manifest to
        // %TEMP%, which some locked-down Windows configurations deny.
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.SetCompatibleTextRenderingDefault(false);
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
