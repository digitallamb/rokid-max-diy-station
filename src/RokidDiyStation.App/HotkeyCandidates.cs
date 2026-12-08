// SPDX-License-Identifier: MIT
//
// The candidate combinations the tray tries, in order, per action.
//
// WHY THIS IS A TABLE AND NOT LABELS
// ---------------------------------
// The first candidate is the combination the documentation names, but
// it is not necessarily the one that ends up bound: RegisterHotKey
// fails when another application (or Windows itself) already owns it.
// Measured on the machine this was developed on,
// Ctrl+Shift+Win+Alt+Space is owned, so "pin panel here" falls back to
// Ctrl+Shift+Win+Alt+F1.
//
// That is why a candidate carries the virtual-key code and nothing
// else: the code is exactly what RegisterHotKey is given, so the text
// the user sees (built in <see cref="HotkeyText"/>) is derived from
// the same number rather than maintained beside it.
using static RokidDiyStation.App.HotkeyNativeMethods;

namespace RokidDiyStation.App;

internal static class HotkeyCandidates
{
    /// <summary>
    /// The four modifiers every action uses.  See
    /// <c>TrayApplicationContext.RegisterHotkeys</c> for why Fn cannot
    /// be used and why the most-modified combination is the right one.
    /// </summary>
    internal const uint All = MOD_CTRL | MOD_SHIFT | MOD_ALT | MOD_WIN;

    // "Pin panel here" is the action the user reaches for most, so it
    // gets the most fallbacks.  The alternates are function keys
    // deliberately: the letter combinations are spoken for by the
    // other actions, and two actions cannot share one combination.
    internal static readonly (uint Modifiers, uint Key)[] PinPanel =
    {
        (All, 0x20u),   // Space - owned by Windows on this machine
        (All, 0x70u),   // F1
        (All, 0x71u),   // F2
    };

    internal static readonly (uint Modifiers, uint Key)[] ForgetPanel =
    {
        (All, 0x52u),   // R
        (All, 0x72u),   // F3
    };

    internal static readonly (uint Modifiers, uint Key)[] Recenter =
    {
        (All, 0x43u),   // C
        (All, 0x73u),   // F4
    };

    // Re-learning the gyro bias is the action a user reaches for when
    // the panel has begun to slide away, so it gets its own key rather
    // than living only in the tray menu.
    internal static readonly (uint Modifiers, uint Key)[] CalibrateGyro =
    {
        (All, 0x4Bu),   // K
        (All, 0x76u),   // F7
    };

    internal static readonly (uint Modifiers, uint Key)[] ShowHide =
    {
        (All, 0x48u),   // H
        (All, 0x74u),   // F5
        (All, 0x53u),   // S
    };

    // The recovery action, so it gets the easiest-to-reach combination.
    // Its last candidate carries MOD_NOREPEAT: holding the combination
    // down would otherwise yank the cursor home over and over.
    internal static readonly (uint Modifiers, uint Key)[] BringMouseBack =
    {
        (All, 0x50u),                       // P
        (All, 0x47u),                       // G
        (All | MOD_NOREPEAT, 0x75u),        // F6
    };

    /// <summary>
    /// Every action with its candidates, for tests and documentation.
    /// </summary>
    internal static readonly (string Action, (uint Modifiers, uint Key)[] Candidates)[] Actions =
    {
        ("pin panel here", PinPanel),
        ("forget the panel", ForgetPanel),
        ("recenter", Recenter),
        ("calibrate the gyro", CalibrateGyro),
        ("show/hide window", ShowHide),
        ("bring the mouse back", BringMouseBack),
    };
}
