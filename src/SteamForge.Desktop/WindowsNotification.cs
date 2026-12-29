using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Threading;
using SteamForge.Core;

namespace SteamForge.Desktop;

/// <summary>
/// Notifications on Windows. The app has no installer that could register it for the newer notification service, so this
/// uses the icon next to the clock, whose message Windows shows as a normal notification. The icon is there only until
/// the user comes back to the window.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsNotification
{
    private const uint CallbackMessage = 0x8000 + 77; // WM_APP + n
    private const int LeftButtonUp = 0x0202, NotificationClicked = 0x0405;
    private const uint Add = 0, Modify = 1, Delete = 2;
    private const uint HasMessage = 0x01, HasIcon = 0x02, HasTip = 0x04, HasInfo = 0x10;

    private readonly Window _window;
    private bool _shown;

    public WindowsNotification(Window window)
    {
        _window = window;
        Win32Properties.AddWndProcHookCallback(window, OnWindowMessage);
        window.Activated += (_, _) => Hide();
        window.Closed += (_, _) => Hide();
    }

    /// <summary>Does nothing while the window is in front: the message is shown inside the app then.</summary>
    public void Show(string title, string message) => Dispatcher.UIThread.Post(() =>
    {
        if (!_window.IsActive) ShowNow(title, message);
    });

    internal bool ShowNow(string title, string message)
    {
        var data = Create();
        data.Flags = HasMessage | HasIcon | HasTip | HasInfo;
        data.Icon = SendMessage(data.Window, 0x007F /* WM_GETICON */, 2, 0) is var icon and not 0 ? icon : LoadIcon(0, 32512);
        data.Tip = AppInfo.Name;
        data.InfoTitle = Shorten(title, 63);
        data.Info = Shorten(message, 255);
        var ok = Shell_NotifyIcon(_shown ? Modify : Add, ref data);
        _shown |= ok;
        return ok;
    }

    internal void Hide()
    {
        if (!_shown) return;
        _shown = false;
        var data = Create();
        Shell_NotifyIcon(Delete, ref data);
    }

    private IntPtr OnWindowMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != CallbackMessage) return 0;
        handled = true;
        if (((long)lParam & 0xFFFF) is LeftButtonUp or NotificationClicked)
        {
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
            Hide();
        }
        return 0;
    }

    private NotifyIconData Create() => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        Window = _window.TryGetPlatformHandle()?.Handle ?? 0,
        Id = 1,
        Callback = CallbackMessage,
        Tip = "", Info = "", InfoTitle = "",
    };

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint Callback;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Item;
        public IntPtr BalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);
}
