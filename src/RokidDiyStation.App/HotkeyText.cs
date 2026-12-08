// SPDX-License-Identifier: MIT
//
// The text a hotkey is called by, built from the numbers that were
// actually registered instead of from a string written next to the
// request.
//
// WHY THIS EXISTS
// ---------------
// The tray menu and the settings window used to name the shortcut
// combinations by hand.  On the machine this was developed on, Windows
// already owns Ctrl+Shift+Win+Alt+Space, so "pin panel here" registers
// Ctrl+Shift+Win+Alt+F1 through the fallback chain - while the menu
// still told the user to press Space, a combination the app does not
// hold.  Any future fallback would desync the same way.
//
// Building the text from the HotkeyBinding that RegisterHotKey
// accepted makes the menu, the settings window and the "bound to" log
// line provably agree, because they all read the same two numbers.
using System.Collections.Generic;

namespace RokidDiyStation.App;

public static class HotkeyText
{
    /// <summary>
    /// What an action's label says when no combination could be
    /// registered.  Claiming a combination here would be a lie: the
    /// key is not held, so pressing it does nothing.
    /// </summary>
    public const string NotRegistered = "not registered";

    /// <summary>
    /// The combination as the user should see it, e.g.
    /// <c>Ctrl+Shift+Win+Alt+F1</c>.
    /// </summary>
    /// <remarks>
    /// MOD_NOREPEAT is not a modifier the user pressed, so it is not
    /// printed; the bit checks below simply ignore it.
    /// </remarks>
    public static string Format(uint modifiers, uint key)
    {
        var parts = new List<string>(5);
        if ((modifiers & HotkeyNativeMethods.MOD_CTRL) != 0) parts.Add("Ctrl");
        if ((modifiers & HotkeyNativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((modifiers & HotkeyNativeMethods.MOD_WIN) != 0) parts.Add("Win");
        if ((modifiers & HotkeyNativeMethods.MOD_ALT) != 0) parts.Add("Alt");
        parts.Add(KeyName(key));
        return string.Join("+", parts);
    }

    /// <summary>The combination, or <see cref="NotRegistered"/>.</summary>
    public static string Describe(uint? modifiers, uint? key)
        => modifiers is null || key is null
            ? NotRegistered
            : Format(modifiers.Value, key.Value);

    /// <summary>The combination, or <see cref="NotRegistered"/>.</summary>
    public static string Describe(HotkeyBinding? binding)
        => binding is null ? NotRegistered : Describe(binding.Modifiers, binding.Key);

    /// <summary>
    /// A menu item's header, naming the combination that was bound.
    /// </summary>
    public static string MenuHeader(string action, uint? modifiers, uint? key)
        => $"{action} ({Describe(modifiers, key)})";

    /// <summary>
    /// A menu item's header, naming the combination that was bound.
    /// </summary>
    public static string MenuHeader(string action, HotkeyBinding? binding)
        => binding is null
            ? MenuHeader(action, null, null)
            : MenuHeader(action, binding.Modifiers, binding.Key);

    private static string KeyName(uint key) => key switch
    {
        >= 0x41 and <= 0x5A => ((char)key).ToString(),   // A-Z
        >= 0x30 and <= 0x39 => ((char)key).ToString(),   // 0-9
        >= 0x70 and <= 0x87 => "F" + (key - 0x6F),       // F1-F24
        0x20 => "Space",
        0x0D => "Enter",
        0x09 => "Tab",
        0x1B => "Escape",
        _ => $"0x{key:X2}",
    };
}

/// <summary>
/// The combination each action ends up on, as a set of labels.
/// </summary>
/// <remarks>
/// One object for the whole app so the tray menu and the settings
/// window cannot show two different answers to "which key is this?".
/// </remarks>
public sealed record HotkeyLabels(
    string PinPanel,
    string ForgetPanel,
    string Recenter,
    string CalibrateGyro,
    string ShowHideWindow,
    string BringMouseBack)
{
    public static HotkeyLabels From(
        HotkeyBinding? pinPanel,
        HotkeyBinding? forgetPanel,
        HotkeyBinding? recenter,
        HotkeyBinding? calibrateGyro,
        HotkeyBinding? showHideWindow,
        HotkeyBinding? bringMouseBack) => new(
            HotkeyText.Describe(pinPanel),
            HotkeyText.Describe(forgetPanel),
            HotkeyText.Describe(recenter),
            HotkeyText.Describe(calibrateGyro),
            HotkeyText.Describe(showHideWindow),
            HotkeyText.Describe(bringMouseBack));
}
