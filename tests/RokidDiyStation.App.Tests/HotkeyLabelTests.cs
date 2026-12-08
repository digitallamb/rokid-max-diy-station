// SPDX-License-Identifier: MIT
//
// The tray menu and the settings window must name the combination the
// app ACTUALLY registered.
//
// WHY
// ---
// The labels used to be hardcoded strings kept beside the request.
// On the machine this was developed on Windows owns
// Ctrl+Shift+Win+Alt+Space, so "pin panel here" registers
// Ctrl+Shift+Win+Alt+F1 through the fallback chain - while the menu
// still said Space, a combination the app does not hold.  The fix is
// to build the text from the HotkeyBinding that RegisterHotKey
// accepted (HotkeyText), so the menu, the settings window and the
// "bound to" log line read the same two numbers.
//
// These tests pin that down: a fallback names the fallback key, the
// no-repeat flag is not printed as if the user pressed it, and an
// action with no binding says so instead of claiming a combination.

using Xunit;
using NativeMethods = RokidDiyStation.App.HotkeyNativeMethods;

namespace RokidDiyStation.App.Tests;

public class HotkeyLabelTests
{
    private const uint All =
        NativeMethods.MOD_CTRL | NativeMethods.MOD_SHIFT
        | NativeMethods.MOD_ALT | NativeMethods.MOD_WIN;

    /// <summary>
    /// The combination every working hotkey on this machine carries.
    /// </summary>
    private const string Prefix = "Ctrl+Shift+Win+Alt+";

    [Fact]
    public void A_Fallback_Names_The_Key_That_Was_Bound()
    {
        // "pin panel here" falls back to F1 here, because Windows
        // already owns the Space combination.  The header must name
        // F1, not the combination the app asked for first.
        var header = HotkeyText.MenuHeader("Pin panel here", All, 0x70u);

        Assert.Equal("Pin panel here (Ctrl+Shift+Win+Alt+F1)", header);
        Assert.Contains(HotkeyText.Format(All, 0x70u), header);
    }

    [Fact]
    public void The_First_Candidate_Is_Named_When_It_Is_The_One_Bound()
    {
        var (modifiers, key) = HotkeyCandidates.PinPanel[0];

        Assert.Equal(
            "Pin panel here (Ctrl+Shift+Win+Alt+Space)",
            HotkeyText.MenuHeader("Pin panel here", modifiers, key));
    }

    [Fact]
    public void An_Action_With_No_Binding_Says_So()
    {
        // When every candidate is owned, the item must not claim a
        // combination the app does not hold.
        var header = HotkeyText.MenuHeader("Pin panel here", null, null);

        Assert.Equal($"Pin panel here ({HotkeyText.NotRegistered})", header);
        Assert.DoesNotContain("Ctrl", header);
        Assert.DoesNotContain("Space", header);
    }

    /// <summary>
    /// The binding itself is the text's source, not just its numbers.
    /// </summary>
    /// <remarks>
    /// This is the object the "bound to" log line comes from, so a
    /// label built through it cannot disagree with the log.
    /// </remarks>
    [Fact]
    public void The_Binding_Object_Supplies_The_Key()
    {
        RunOnSta(() =>
        {
            using var binding = new RokidDiyStation.App.HotkeyBinding(
                id: 9610, modifiers: All, key: 0x70u);   // F1

            Assert.Equal(Prefix + "F1", binding.Text);
            Assert.Contains(
                binding.Text,
                HotkeyText.MenuHeader("Pin panel here", binding));
        });
    }

    [Fact]
    public void The_No_Repeat_Flag_Is_Not_Printed_As_A_Modifier()
    {
        // The "bring the mouse back" fallback carries MOD_NOREPEAT.
        // The user never presses it, so it must not appear in the text.
        var (modifiers, key) = HotkeyCandidates.BringMouseBack[2];

        Assert.Equal(Prefix + "F6", HotkeyText.Format(modifiers, key));
    }

    [Fact]
    public void Modifiers_Are_Named_In_A_Fixed_Order()
    {
        Assert.Equal(Prefix + "Space", HotkeyText.Format(All, 0x20u));
        Assert.Equal(
            "Ctrl+Alt+A",
            HotkeyText.Format(NativeMethods.MOD_CTRL | NativeMethods.MOD_ALT, 0x41u));
        Assert.Equal("F12", HotkeyText.Format(0, 0x7Bu));
    }

    /// <summary>
    /// Every candidate in the table must carry all four modifiers.
    /// </summary>
    /// <remarks>
    /// The labels are generated now, so nothing else would catch a
    /// candidate that quietly lost a modifier and started colliding
    /// with other applications' shortcuts.
    /// </remarks>
    [Fact]
    public void Every_Candidate_Keeps_The_Four_Modifiers()
    {
        foreach (var (action, candidates) in HotkeyCandidates.Actions)
        {
            Assert.True(candidates.Length > 0, $"{action} has no candidate at all");
            Assert.All(candidates, candidate =>
                Assert.Equal(All, candidate.Modifiers & All));
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw failure;
    }
}
