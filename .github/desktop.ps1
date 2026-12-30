# Says how large the screen of a test computer is and which windows stand on it, and puts them down.
# The live checks press with the real pointer, so a window of somebody else in front of theirs makes each of them fail.
# On GitHub's ARM64 computer the page "Microsoft account" of the setup of Windows lies over the whole screen, always in front. Windows leaves
# such a page out of the list of windows and it can't be put down, so the program that shows it is ended. Then Windows opens Start, which Escape closes.
# Its screen has 1024 by 768 pixels. The checks need 1920 by 1080, which it can show too.
# That computer also asks every 90 seconds, in a terminal, whether it may update WSL. The terminal has the keyboard until somebody closes it, and a check that
# asks where the keyboard is fails then. So on GitHub nothing that starts wsl.exe gets it. Windows starts a program there that has no window and ends at once.
# Only for a computer that is there for tests.
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class Desktop
{
    private delegate bool Each(IntPtr window, IntPtr nothing);
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Spot { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(Each each, IntPtr nothing);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Spot spot);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint how, IntPtr extra);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, int which);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int how);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box box);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int what);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int what);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int what, out int value, int size);

    /// <summary>The program whose window a press in the middle of the screen would reach.</summary>
    public static System.Diagnostics.Process InTheMiddle()
    {
        Spot spot; spot.X = GetSystemMetrics(0) / 2; spot.Y = GetSystemMetrics(1) / 2;
        uint process; GetWindowThreadProcessId(GetAncestor(WindowFromPoint(spot), 2), out process);
        return System.Diagnostics.Process.GetProcessById((int)process);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Mode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public short Version, Driver, Size, Extra;
        public int Fields, X, Y, Turned, Fixed;
        public short Colour, Duplex, Lines, Fonts, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public short Dots;
        public int Bits, Width, Height, Flags, Rate, A, B, C, D, E, F, G, H;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int which, ref Mode mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettings(ref Mode mode, int how);

    /// <summary>Another size for the screen, until the next start of Windows.</summary>
    public static bool Resize(int width, int height)
    {
        var mode = new Mode(); mode.Size = (short)Marshal.SizeOf(typeof(Mode));
        if (!EnumDisplaySettings(null, -1, ref mode)) return false;
        mode.Width = width; mode.Height = height; mode.Fields = 0x80000 | 0x100000;
        return ChangeDisplaySettings(ref mode, 0) == 0;
    }

    public static void Escape() { keybd_event(27, 0, 0, IntPtr.Zero); keybd_event(27, 0, 2, IntPtr.Zero); }

    public static string Screen() { return GetSystemMetrics(0) + " by " + GetSystemMetrics(1); }

    /// <summary>The windows that somebody would see, the first one in front, without the desktop and the taskbar.</summary>
    public static string[] Windows(bool putDown)
    {
        var found = new List<string>();
        EnumWindows((window, nothing) =>
        {
            var name = new StringBuilder(256); GetClassName(window, name, 256);
            int hidden; Box box; uint process;
            if (!IsWindowVisible(window) || IsIconic(window) || Array.IndexOf(new[] { "Progman", "WorkerW", "Shell_TrayWnd" }, name.ToString()) >= 0) return true;
            if (DwmGetWindowAttribute(window, 14, out hidden, 4) == 0 && hidden != 0) return true;
            GetWindowRect(window, out box); GetWindowThreadProcessId(window, out process);
            if (box.Right - box.Left < 2 || box.Bottom - box.Top < 2) return true;
            var title = new StringBuilder(256); GetWindowText(window, title, 256);
            string program; try { program = System.Diagnostics.Process.GetProcessById((int)process).ProcessName; } catch (ArgumentException) { program = "?"; }
            found.Add(program + ", \"" + title + "\", " + name + ", " + (box.Right - box.Left) + " by " + (box.Bottom - box.Top) + " at " + box.Left + ", " + box.Top + ((GetWindowLong(window, -20) & 8) != 0 ? ", always in front" : ""));
            if (putDown) ShowWindow(window, 6);
            return true;
        }, IntPtr.Zero);
        return found.ToArray();
    }
}
'@
if ($env:GITHUB_ACTIONS) {
  # On the Windows Server of GitHub the program that carries this run stands in a terminal of its own. Whoever ends that ends the computer.
  $open = @(Get-Process WindowsTerminal -ErrorAction Ignore).Id
  $instead = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\wsl.exe'
  $null = New-Item $instead -Force
  Set-ItemProperty $instead Debugger "$env:SystemRoot\System32\systray.exe"
}
"The screen has $([Desktop]::Screen()) pixels."
if ($env:GITHUB_ACTIONS -and [Desktop]::Resize(1920, 1080)) { Start-Sleep -Seconds 2; "Now it has $([Desktop]::Screen())." }
$before = [Desktop]::Windows($true)
"Windows on it: $($before.Count)"; $before
$free = 0
for ($i = 0; $i -lt 30 -and $free -lt 3; $i++) {
  $front = [Desktop]::InTheMiddle()
  if ($front.ProcessName -eq 'explorer') { $free++ }
  else {
    $free = 0
    "In front: $($front.ProcessName)"
    if ($front.ProcessName -eq 'WWAHost' -and $env:GITHUB_ACTIONS) { Stop-Process -Id $front.Id -Force }
    elseif ($front.ProcessName -in 'StartMenuExperienceHost', 'SearchHost') { [Desktop]::Escape() }
    else { $null = [Desktop]::Windows($true) }
  }
  Start-Sleep -Seconds 1
}
# What asked already ends too, and so does a terminal that something else opens from now on. One that was open before is only put down.
if ($env:GITHUB_ACTIONS) {
  $watch = "while (`$true) { Get-Process wsl, WindowsTerminal -ErrorAction Ignore | Where-Object Id -NotIn @($($open -join ', ')) | Stop-Process -Force -ErrorAction Ignore; Start-Sleep -Milliseconds 500 }"
  Start-Process (Get-Process -Id $PID).Path -ArgumentList '-NoProfile', '-Command', "`"$watch`"" -WindowStyle Hidden
}
if ($free -ge 3) { 'The desktop is free.' } else { "The desktop is not free. In front: $([Desktop]::InTheMiddle().ProcessName)" }
