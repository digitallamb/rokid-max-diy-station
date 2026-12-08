// SPDX-License-Identifier: MIT
//
// Tiny global hotkey helper for the tray app.  Wraps the Win32
// RegisterHotKey / UnregisterHotKey API and pumps WM_HOTKEY on a
// hidden message-only window.  H.NotifyIcon.Wpf doesn't ship its
// own hotkey component, and pulling in another NuGet package for
// three hotkeys would be overkill.
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace RokidDiyStation.App;

public sealed class HotkeyBinding : IDisposable
{
    public int Id { get; }
    public uint Modifiers { get; }
    public uint Key { get; }

    /// <summary>
    /// The combination as the user should see it, built from the
    /// numbers this binding was registered with.
    /// </summary>
    /// <remarks>
    /// Everything that names a shortcut - the tray menu, the settings
    /// window, the "bound to" log line - reads this, so a fallback
    /// cannot be described as the combination that was actually lost.
    /// </remarks>
    public string Text => HotkeyText.Format(Modifiers, Key);

    public event Action? Pressed;

    private bool _registered;
    private readonly HwndSource _source;

    /// <summary>
    /// Create a hotkey bound to a key combination.
    /// </summary>
    /// <remarks>
    /// The binding owns a private, message-only window.  It cannot
    /// borrow the settings window's HWND: the app starts minimised by
    /// default, and a WPF <see cref="Window"/> that has never been
    /// shown has no HWND yet, so <c>WindowInteropHelper.Handle</c>
    /// returns zero and every RegisterHotKey call fails with
    /// ERROR_INVALID_WINDOW_HANDLE.
    ///
    /// HWND_MESSAGE (-3) as the parent makes the window invisible and
    /// unreachable from the taskbar or Alt+Tab, which is exactly what
    /// we want for a global hotkey sink.
    /// </remarks>
    public HotkeyBinding(int id, uint modifiers, uint key)
    {
        Id = id;
        Modifiers = modifiers;
        Key = key;

        var parameters = new HwndSourceParameters("RokidDiyStation.HotkeySink")
        {
            // HWND_MESSAGE: a message-only window.
            ParentWindow = new IntPtr(-3),
            WindowStyle = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public bool Register()
    {
        if (_registered) return true;
        _registered = HotkeyNativeMethods.RegisterHotKey(_source.Handle, Id, Modifiers, Key);
        return _registered;
    }

    public void Unregister()
    {
        if (!_registered) return;
        HotkeyNativeMethods.UnregisterHotKey(_source.Handle, Id);
        _registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_HOTKEY = 0x0312;
        if (msg == WM_HOTKEY && wParam.ToInt32() == Id)
        {
            try { Pressed?.Invoke(); }
            catch (Exception ex)
            {
                // Never let a handler exception escape into the WndProc:
                // an exception thrown from a native window procedure
                // terminates the process.  Report it instead.
                System.Diagnostics.Debug.WriteLine(
                    $"Hotkey handler failed: {ex}");
            }
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}

/// <summary>
/// The Win32 calls the hotkey registration needs.
///
/// Named distinctly from <see cref="RokidDiyStation.App.Spatial.NativeMethods"/>
/// so the two do not collide in the compiler's namespace lookup -
/// the parent namespace always wins over a <c>using</c> directive,
/// which silently made the spatial RECT struct unreachable.
/// </summary>
internal static class HotkeyNativeMethods
{
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public const uint MOD_NONE  = 0x0000;
    public const uint MOD_ALT   = 0x0001;
    public const uint MOD_CTRL  = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN   = 0x0008;

    /// <summary>
    /// Deliver the hotkey only once per physical press.
    /// </summary>
    /// <remarks>
    /// Without this, holding the combination down repeats the action
    /// as fast as the keyboard's auto-repeat can fire it - which for
    /// "bring the mouse back" means the cursor is yanked to the
    /// primary display over and over.
    /// </remarks>
    public const uint MOD_NOREPEAT = 0x4000;
}
