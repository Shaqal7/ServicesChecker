using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ServicesChecker.TestHelper;

/// <summary>
/// A visible one-pixel main window outside the screen and its message loop: a program that can be asked to close.
/// </summary>
internal static class TestWindow
{
    private const uint WmClose = 0x0010;
    private const uint Popup = 0x80000000;
    private const uint Visible = 0x10000000;
    private const uint NoActivate = 0x08000000;
    private const uint ToolWindow = 0x00000080;

    /// <summary>Prints READY; returns after a request to close, or never when it ignores them.</summary>
    public static void Run(bool ignoreClose)
    {
        var window = CreateWindowEx(
            NoActivate | ToolWindow, "STATIC", "ServicesChecker test window", Popup | Visible,
            -32000, -32000, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (window == IntPtr.Zero)
            throw new Win32Exception();

        Console.WriteLine("READY");
        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.Id == WmClose)
            {
                Console.WriteLine(ignoreClose ? "IGNORED" : "CLOSING");
                if (!ignoreClose)
                    return;
                continue;
            }

            DispatchMessage(in message);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr Window;
        public uint Id;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr CreateWindowEx(
        uint extendedStyle, string className, string title, uint style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

    [DllImport("user32.dll", EntryPoint = "GetMessageW", ExactSpelling = true)]
    private static extern int GetMessage(out Message message, IntPtr window, uint first, uint last);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW", ExactSpelling = true)]
    private static extern IntPtr DispatchMessage(in Message message);
}
