using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SshManager.Starter
{
    /// <summary>
    /// Windows starts it at the sign-in, in place of an app whose drive can be away. It waits for the drive, starts the app and ends. It holds no key and no password, and the app takes it away again.
    /// </summary>
    internal static class Program
    {
        private const int Every = 2000;
        private static readonly string Note = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "start");

        [STAThread]
        private static int Main()
        {
            // A drive without a card would ask for one in a window of Windows.
            _ = SetErrorMode(1);
            using (new Mutex(true, @"Local\jsy-ssh-manager-waits", out bool isFirst))
            {
                if (!isFirst) return 0;
                // Most of the time the drive is there, and nobody sees anything.
                if (!Look()) return 0;
                Application.EnableVisualStyles();
                Wait();
                return 0;
            }
        }

        private static void Wait()
        {
            var what = Read();
            if (what == null) return;
            using (var menu = new ContextMenuStrip())
            using (var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
            using (var sign = new NotifyIcon { Icon = icon, Text = what.Words.Length > 63 ? what.Words.Substring(0, 63) : what.Words, ContextMenuStrip = menu, Visible = true })
            {
                menu.Items.Add(what.Stop, null, (_, __) => Application.ExitThread());
                menu.Items.Add(what.Remove, null, (_, __) => { Remove(); Application.ExitThread(); });
                // A drive that doesn't answer must not hold up the menu, so somebody else looks.
                var looks = new Thread(() =>
                {
                    while (Look()) Thread.Sleep(Every);
                    Application.Exit();
                }) { IsBackground = true };
                looks.Start();
                Application.Run();
                sign.Visible = false;
            }
        }

        /// <returns>True while there is something to wait for.</returns>
        private static bool Look()
        {
            try
            {
                var what = Read();
                if (what == null) return false;
                string app = what.Find(DriveInfo.GetDrives().Select(drive => drive.Name), NumberOf, File.Exists);
                if (app == null) return true;
                using (Process.Start(new ProcessStartInfo(app, "-signin") { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory })) return false;
            }
            // The drive came a moment ago, or went again.
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is System.ComponentModel.Win32Exception) { return true; }
        }

        /// <returns>Null after the app has taken it away.</returns>
        private static Waiting Read()
        {
            try { return Waiting.Read(File.ReadAllLines(Note)); }
            catch (Exception error) when (error is FileNotFoundException || error is DirectoryNotFoundException) { return null; }
        }

        /// <summary>For a drive that never comes back, and with it the app that would switch this off.</summary>
        private static void Remove()
        {
            try
            {
                using (var run = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                    if (run?.GetValue("SSH Manager") is string line && line.IndexOf(Application.ExecutablePath, StringComparison.OrdinalIgnoreCase) >= 0) run.DeleteValue("SSH Manager", false);
                File.Delete(Note);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is System.Security.SecurityException) { }
        }

        private static uint? NumberOf(string root) => GetVolumeInformation(root, null, 0, out uint number, IntPtr.Zero, IntPtr.Zero, null, 0) ? number : (uint?)null;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetVolumeInformation(string root, string name, int nameSize, out uint number, IntPtr longest, IntPtr flags, string system, int systemSize);

        [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint SetErrorMode(uint mode);
    }
}
