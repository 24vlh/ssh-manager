using System.IO;
using System.Runtime.InteropServices;
using Jsy.Desktop;
using SshManager.Window;

namespace SshManager.Program;

internal static class Program
{
    [STAThread]
    private static int Main(string[] arguments)
    {
        // Before anything else: from here on no other program of this account reads the memory.
        try { if (ProcessGuard.Enter(arguments, waits: false) is { } ended) return ended; }
        catch (Problem problem)
        {
            // There is no window yet, and none may come without the guard.
            AppStart.Speak(MainWindow.Options);
            _ = MessageBoxW(0, Sentences.Of(problem).Message, "SSH Manager", 0x10 /* a fault */);
            return 1;
        }
        // Windows looks for the libraries of a program beside it at first. Whoever may write there could bring one along.
        SetDefaultDllDirectories(0x800 /* only the folder of Windows */);
        // Only this one of WPF needs another file from beside it. It gets that from its own folder, where .NET lies, and the rest from Windows, and WPF finds it loaded. Without the file WPF looks in its own way.
        string? drawing = ((string?)AppContext.GetData("NATIVE_DLL_SEARCH_DIRECTORIES") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(folder => Path.Combine(folder, "wpfgfx_cor3.dll")).FirstOrDefault(File.Exists);
        if (drawing is not null) _ = NativeLibrary.TryLoad(drawing, typeof(Program).Assembly, DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32, out _);
        RealDesk? desk = null;
        WindowsComputer? pc = null;
        var person = new WindowQuestions { WasClosed = arguments.Contains(WindowsComputer.WhenNeeded) };
        try
        {
            return AppStart.Run(MainWindow.Options, arguments, app =>
            {
                // A new language makes the window again. The vault stays open meanwhile.
                pc ??= new WindowsComputer(app.Data.Folder);
                if (desk is null) desk = new RealDesk(pc, person, WindowQuestions.OnTheWindow);
                else desk.SpeakAgain();
                var window = new MainWindow(app, desk);
                window.StandBesideTheClock();
                person.Serve(window);
                // Windows starts it at the sign-in. Nobody asked for the window then.
                if (app.Window is null && arguments.Contains(WindowsComputer.AtSignIn)) window.WindowState = System.Windows.WindowState.Minimized;
                return window;
            });
        }
        finally
        {
            desk?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            pc?.Dispose();
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int MessageBoxW(nint owner, string words, string title, uint kind);
    [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SetDefaultDllDirectories(int which);
}
