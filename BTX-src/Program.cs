using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace BTX
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool isTestMode = Array.IndexOf(args, "--selftest") >= 0 || Array.IndexOf(args, "--capture") >= 0 || Array.IndexOf(args, "--clitest") >= 0;
            string testDataDir = "";
            if (isTestMode)
            {
                // Physical isolation: tests NEVER touch the real ~/.btx profile.
                testDataDir = Path.Combine(Path.GetTempPath(), "btx-test-data-" + System.Diagnostics.Process.GetCurrentProcess().Id);
                Environment.SetEnvironmentVariable("BTX_DATA_DIR", testDataDir);
            }

            try
            {
                int sIdx = Array.IndexOf(args, "--selftest");
                if (sIdx >= 0)
                {
                    string outFile = sIdx + 1 < args.Length ? args[sIdx + 1] : Path.Combine(Path.GetTempPath(), "btx-selftest.txt");
                    int code = SelfTestHarness.RunSelfTest(outFile);
                    try { if (testDataDir != "" && Directory.Exists(testDataDir)) Directory.Delete(testDataDir, true); } catch { }
                    Environment.Exit(code);
                    return;
                }
                int clIdx = Array.IndexOf(args, "--clitest");
                if (clIdx >= 0)
                {
                    string outFile = clIdx + 1 < args.Length ? args[clIdx + 1] : Path.Combine(Path.GetTempPath(), "btx-clitest.txt");
                    int code = SelfTestHarness.RunCliIntegration(outFile);
                    try { if (testDataDir != "" && Directory.Exists(testDataDir)) Directory.Delete(testDataDir, true); } catch { }
                    Environment.Exit(code);
                    return;
                }
                int cIdx = Array.IndexOf(args, "--capture");
                if (cIdx >= 0)
                {
                    string dir = cIdx + 1 < args.Length ? args[cIdx + 1] : Path.Combine(Path.GetTempPath(), "btx-shots");
                    SelfTestHarness.CaptureScreenshots(dir);
                    return;
                }
            Application.Run(new MainForm());
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "btx-crash.txt"), ex.ToString());
            }
            finally
            {
                if (isTestMode && !string.IsNullOrEmpty(testDataDir))
                {
                    try { if (Directory.Exists(testDataDir)) Directory.Delete(testDataDir, true); } catch { }
                }
            }
        }
    }
}
