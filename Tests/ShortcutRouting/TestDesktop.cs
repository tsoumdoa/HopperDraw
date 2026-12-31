using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

// These tests need steady keyboard focus. On a Windows desktop of their own no other program
// can take it, and they cannot take it from whoever is using the computer.
internal static class TestDesktop
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        internal int Size;
        internal string Reserved, Desktop, Title;
        internal int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        internal short Show, Reserved2;
        internal IntPtr Reserved3, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation { internal IntPtr Process, Thread; internal int ProcessId, ThreadId; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string application, StringBuilder commandLine, IntPtr processSecurity, IntPtr threadSecurity,
        bool inherit, int flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInformation process);
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int id);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr process, out int code);

    // Runs this program again on a new desktop; false when Windows refuses one.
    internal static bool Run(out int result)
    {
        result = 1;
        string name = "HopperDrawTests" + Process.GetCurrentProcess().Id;
        var startup = new StartupInfo
        {
            Size = Marshal.SizeOf(typeof(StartupInfo)), Desktop = name, Flags = 0x100, // use the handles below
            Input = GetStdHandle(-10), Output = GetStdHandle(-11), Error = GetStdHandle(-12)
        };
        string program = Process.GetCurrentProcess().MainModule.FileName;
        if (CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero) == IntPtr.Zero ||
            !CreateProcess(program, new StringBuilder("\"" + program + "\" here"), IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, ref startup, out var child))
        {
            Console.WriteLine("No separate desktop (error " + Marshal.GetLastWin32Error() + "): other windows can disturb these tests.");
            return false;
        }
        WaitForSingleObject(child.Process, uint.MaxValue);
        GetExitCodeProcess(child.Process, out result);
        return true;
    }
}
