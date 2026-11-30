using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Onda;

static class Native
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

    const int GWL_EXSTYLE = -20;
    const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    static readonly IntPtr HWND_TOPMOST = new(-1);

    public static void DarkTitleBar(Window w)
    {
        try
        {
            var h = new WindowInteropHelper(w).Handle;
            int on = 1;
            DwmSetWindowAttribute(h, 20, ref on, 4);
            DwmSetWindowAttribute(h, 19, ref on, 4);
        }
        catch { }
    }

    /// <summary>Janela que nunca rouba o foco e não aparece no Alt+Tab.</summary>
    public static void MakeOverlay(Window w)
    {
        var h = new WindowInteropHelper(w).Handle;
        SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    public static void KeepTopmost(Window w)
    {
        try
        {
            var h = new WindowInteropHelper(w).Handle;
            if (h != IntPtr.Zero) SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }
        catch { }
    }

    // ---- Teclas de mídia globais
    static HwndSource? _hotSource;
    public static void RegisterMediaKeys(Action playPause, Action next, Action prev, Action stop)
    {
        var p = new HwndSourceParameters("OndaHotkeys") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 };
        _hotSource = new HwndSource(p);
        _hotSource.AddHook((IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled) =>
        {
            if (msg == 0x0312)
            {
                switch (wp.ToInt32())
                {
                    case 1: playPause(); break;
                    case 2: next(); break;
                    case 3: prev(); break;
                    case 4: stop(); break;
                }
                handled = true;
            }
            return IntPtr.Zero;
        });
        RegisterHotKey(_hotSource.Handle, 1, 0, 0xB3);
        RegisterHotKey(_hotSource.Handle, 2, 0, 0xB0);
        RegisterHotKey(_hotSource.Handle, 3, 0, 0xB1);
        RegisterHotKey(_hotSource.Handle, 4, 0, 0xB2);
    }

    public static void UnregisterMediaKeys()
    {
        if (_hotSource == null) return;
        for (int i = 1; i <= 4; i++) UnregisterHotKey(_hotSource.Handle, i);
        _hotSource.Dispose();
        _hotSource = null;
    }

    // ---- Memória
    static DispatcherTimer? _trimTimer;
    public static void TrimMemory()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect();
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch { }
    }

    public static void ScheduleTrim(int ms = 1500)
    {
        _trimTimer ??= new DispatcherTimer();
        _trimTimer.Stop();
        _trimTimer.Interval = TimeSpan.FromMilliseconds(ms);
        _trimTimer.Tick -= OnTrim;
        _trimTimer.Tick += OnTrim;
        _trimTimer.Start();
    }

    static void OnTrim(object? s, EventArgs e)
    {
        _trimTimer?.Stop();
        TrimMemory();
    }

    // ---- Iniciar com o Windows
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static void SetAutostart(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (k == null) return;
            if (on) k.SetValue("Onda", "\"" + Environment.ProcessPath + "\" --minimized");
            else k.DeleteValue("Onda", false);
        }
        catch { }
    }
}
