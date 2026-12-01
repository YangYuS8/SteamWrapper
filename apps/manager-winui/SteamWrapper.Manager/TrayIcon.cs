using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using SteamWrapper.Application.Localization;
using SteamWrapper.Application.Services;

namespace SteamWrapper.Manager;

internal sealed class TrayIcon : IDisposable
{
    private const uint Callback = 0x8000 + 73;
    private readonly nint window, icon;
    private readonly WindowProc proc;
    private readonly Action[] actions;
    private readonly Localizer strings;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly uint taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
    private bool disposed, reading;
    private string tip = "SteamWrapper";

    public TrayIcon(Window owner, Localizer strings, Action open, Action history, Action logs, Action exit, string directory)
    {
        this.strings = strings;
        actions = [open, history, logs, exit];
        window = WinRT.Interop.WindowNative.GetWindowHandle(owner);
        icon = LoadImageW(0, Path.Combine(AppContext.BaseDirectory, "Assets", "steamwrapper.ico"), 1, 0, 0, 0x10 | 0x40);
        proc = Handle;
        if (icon == 0 || !SetWindowSubclass(window, proc, 73, 0) || !Notify(0))
        {
            Dispose();
            throw new IOException("Windows notification area unavailable.");
        }
        var reader = new PlayHistoryReader(directory);
        timer.Tick += async (_, _) =>
        {
            if (reading) return;
            reading = true;
            try
            {
                var sessions = await Task.Run(reader.Read);
                var current = sessions.FirstOrDefault(s => s.IsLive(DateTimeOffset.UtcNow));
                tip = current is null ? "SteamWrapper" : $"{current.Name} · {TimeSpan.FromMilliseconds(current.Last-current.Start):hh\\:mm\\:ss} · PID {string.Join(", ",current.Active)}";
                if (!disposed) Notify(1);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            finally { reading = false; }
        };
        timer.Start();
    }

    private bool Notify(uint operation)
    {
        var data = new NotifyData { Size = (uint)Marshal.SizeOf<NotifyData>(), Window = window, Id = 73,
            Flags = 7, Message = Callback, Icon = icon, Tip = tip[..Math.Min(127, tip.Length)], Info = "", Title = "" };
        return Shell_NotifyIconW(operation, ref data);
    }

    private nint Handle(nint hwnd, uint message, nuint w, nint l, nuint id, nuint data)
    {
        if (message == taskbarCreated) Notify(0);
        if (message == Callback)
        {
            if ((uint)l == 0x203) actions[0]();
            if ((uint)l == 0x205 && GetCursorPos(out var point))
            {
                var menu = CreatePopupMenu();
                if (menu != 0)
                {
                    try
                    {
                        string[] labels = ["OpenManager", "PlayHistory", "OpenLogs", "TrayExit"];
                        for (int i = 0; i < labels.Length; i++) AppendMenuW(menu, 0, (nuint)(i + 1), strings[labels[i]]);
                        SetForegroundWindow(window);
                        var command = TrackPopupMenu(menu, 0x102, point.X, point.Y, 0, window, 0);
                        if (command is >= 1 and <= 4)
                            Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().TryEnqueue(() => actions[command - 1]());
                    }
                    finally { DestroyMenu(menu); }
                }
            }
            return 0;
        }
        return DefSubclassProc(hwnd, message, w, l);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        Notify(2);
        RemoveWindowSubclass(window, proc, 73);
        if (icon != 0) DestroyIcon(icon);
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Message;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint Balloon;
    }
    private delegate nint WindowProc(nint hwnd, uint message, nuint w, nint l, nuint id, nuint data);
    [DllImport("comctl32")] private static extern bool SetWindowSubclass(nint h, WindowProc proc, nuint id, nuint data);
    [DllImport("comctl32")] private static extern bool RemoveWindowSubclass(nint h, WindowProc proc, nuint id);
    [DllImport("comctl32")] private static extern nint DefSubclassProc(nint h, uint msg, nuint w, nint l);
    [DllImport("shell32", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint op, ref NotifyData data);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint LoadImageW(nint h, string file, uint type, int x, int y, uint flags);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32")] private static extern bool DestroyIcon(nint h);
    [DllImport("user32")] private static extern nint CreatePopupMenu();
    [DllImport("user32")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint m, uint flags, nuint id, string text);
    [DllImport("user32")] private static extern int TrackPopupMenu(nint m, uint flags, int x, int y, int res, nint wnd, nint rect);
    [DllImport("user32")] private static extern bool GetCursorPos(out Point p);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint h);
}
