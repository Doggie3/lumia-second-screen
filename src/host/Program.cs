namespace LumiaSecondScreen;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetDefaultFont(new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point));

        using var mutex = new Mutex(true, "Local\\LumiaSecondScreen.Host", out bool createdNew);
        if (!createdNew)
        {
            MessageBox.Show("Lumia 副屏已经在运行。\r\n请查看任务栏中的窗口。", "Lumia 副屏",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Application.Run(new MainForm());
    }
}
