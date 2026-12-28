using System.Runtime.InteropServices;
using Temoto.Host;

namespace Temoto.Tests;

/// <summary>Which key types a character, on this PC's own layout (any with Latin letters). Nothing is sent.</summary>
public sealed partial class KeyMappingTests
{
    [LibraryImport("user32.dll")] private static partial nint GetKeyboardLayout(uint thread);
    private static readonly nint Layout = GetKeyboardLayout(0);

    [Fact]
    public void Letters_are_their_own_keys()
    {
        Assert.Equal(((ushort)'A', false), WindowsInput.KeyFor('a', Layout, capsLock: false, asShortcut: false));
        Assert.Equal(((ushort)'A', true), WindowsInput.KeyFor('A', Layout, capsLock: false, asShortcut: false));
    }

    [Fact]
    public void With_the_PCs_caps_lock_on_text_goes_as_characters_but_shortcuts_stay_keys()
    {
        Assert.Null(WindowsInput.KeyFor('a', Layout, capsLock: true, asShortcut: false));
        Assert.Equal(((ushort)'C', false), WindowsInput.KeyFor('c', Layout, capsLock: true, asShortcut: true));
    }

    [Fact]
    public void What_no_key_types_goes_as_a_character() => Assert.Null(WindowsInput.KeyFor('✓', Layout, capsLock: false, asShortcut: false));
}
