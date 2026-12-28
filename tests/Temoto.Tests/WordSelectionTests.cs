using System.Runtime.InteropServices;
using Temoto.Client.Input;
using Temoto.Protocol;

namespace Temoto.Tests;

/// <summary>Selecting words, against Windows' own text boxes: hidden ones, given the keys directly.</summary>
public sealed class WordSelectionTests
{
    /// <summary>Real edit controls take Shift and Ctrl from their thread's keyboard state, so nothing goes through the PC's input.</summary>
    private sealed class TextBox : IDisposable
    {
        private const uint KeyDown = 0x100, Char = 0x102, SetSel = 0xB1, GetSel = 0xB0;
        private readonly nint _window;
        private readonly bool _isRich;
        private readonly byte[] _state = new byte[256];

        public TextBox(string kind, string text)
        {
            _isRich = kind != "EDIT";
            if (_isRich)
                LoadLibrary("Msftedit.dll");
            _window = CreateWindowEx(0, kind, text, 0x80000000 | 0x4 | 0x40, 0, 0, 900, 300, 0, 0, 0, 0); // a popup, never shown; many lines
            Assert.NotEqual(0, _window);
            SendMessage(_window, SetSel, 100_000, 100_000);
        }

        public void Take(Message message)
        {
            switch (message)
            {
                case Message.Key { Which: PcKey.Shift or PcKey.Ctrl } k:
                    _state[k.Which == PcKey.Shift ? 0x10 : 0x11] = (byte)(k.Down ? 0x80 : 0);
                    SetKeyboardState(_state);
                    break;
                case Message.Key { Which: PcKey.Backspace, Down: true }:
                    SendMessage(_window, _isRich ? KeyDown : Char, 8, 0);
                    break;
                case Message.Key { Down: true } k:
                    SendMessage(_window, KeyDown, k.Which == PcKey.Left ? 0x25 : 0x27, 0);
                    break;
                case Message.Text t:
                    foreach (var c in t.Value)
                        SendMessage(_window, Char, c, 0);
                    break;
            }
        }

        public unsafe string Text
        {
            get
            {
                var text = stackalloc char[500];
                return new string(text, 0, GetWindowText(_window, text, 500));
            }
        }

        public string Selected
        {
            get
            {
                var at = SendMessage(_window, GetSel, 0, 0);
                return Text[(int)(at & 0xFFFF)..(int)(at >> 16 & 0xFFFF)];
            }
        }

        public void Dispose()
        {
            SetKeyboardState(new byte[256]);
            DestroyWindow(_window);
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint LoadLibrary(string name);
        [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
        private static extern nint CreateWindowEx(uint ex, string kind, string text, uint style, int x, int y, int w, int h, nint parent, nint menu, nint module, nint data);
        [DllImport("user32", EntryPoint = "SendMessageW")] private static extern nint SendMessage(nint window, uint message, nint w, nint l);
        [DllImport("user32", EntryPoint = "GetWindowTextW")] private static extern unsafe int GetWindowText(nint window, char* text, int most);
        [DllImport("user32")] private static extern int SetKeyboardState(byte[] state);
        [DllImport("user32")] private static extern int DestroyWindow(nint window);
    }

    [Theory, InlineData("EDIT"), InlineData("RICHEDIT50W")]
    public void Words_are_selected_let_go_of_and_deleted(string kind)
    {
        using var box = new TextBox(kind, "From long before ");
        var line = new TypedLine();
        void Type(Message m)
        {
            box.Take(m);
            line.Observe(m);
        }
        void Tap(PcKey key)
        {
            Type(new Message.Key(key, true));
            Type(new Message.Key(key, false));
        }
        Type(new Message.Text("See you, Friday after work"));
        Assert.Equal("From long before See you, Friday after work", box.Text);

        var words = new WordSelection(box.Take, line);
        (int, string)[] steps =
        [
            (1, "work"), (3, "Friday after work"), (2, "after work"), (4, "you, Friday after work"),
            (5, "See you, Friday after work"), (6, "before See you, Friday after work"), (7, "long before See you, Friday after work"),
            (6, "before See you, Friday after work"), (5, "See you, Friday after work"), (7, "long before See you, Friday after work"),
            (3, "Friday after work"), (0, ""), (3, "Friday after work"),
        ];
        foreach (var (count, selected) in steps)
        {
            Assert.True(words.SelectTo(count));
            Assert.Equal(selected, box.Selected);
        }
        Assert.False(words.SelectTo(3));
        Tap(PcKey.Backspace);
        Assert.Equal(("From long before See you, ", "See you, "), (box.Text, line.Text));
        Assert.False(line.HasSelection);

        // What's typed over a selection takes its place, on both sides.
        new WordSelection(box.Take, line).SelectTo(1);
        Type(new Message.Text("me"));
        Assert.Equal(("From long before See me", "See me"), (box.Text, line.Text));

        // Let go of, the caret's back where it was.
        new WordSelection(box.Take, line).SelectTo(1);
        WordSelection.LetGo(box.Take, line);
        Tap(PcKey.Left);
        Tap(PcKey.Left);
        Type(new Message.Text("k"));
        Assert.Equal(("From long before See kme", "See kme", 5), (box.Text, line.Text, line.Caret));
        new WordSelection(box.Take, line).SelectTo(1);
        WordSelection.LetGo(box.Take, line);
        Type(new Message.Text("o"));
        Assert.Equal(("From long before See kome", "See kome"), (box.Text, line.Text));

        // Past all that was typed here.
        new WordSelection(box.Take, line).SelectTo(3);
        Assert.Equal((6, 1), (line.Selected, line.Beyond));
        Tap(PcKey.Backspace);
        Assert.Equal(("From long me", "me"), (box.Text, line.Text));
    }

    [Theory, InlineData("EDIT"), InlineData("RICHEDIT50W")]
    public void Taking_nothing_after_all_leaves_the_caret_where_it_was(string kind)
    {
        using var box = new TextBox(kind, "one two three");
        var words = new WordSelection(box.Take, new TypedLine());
        words.SelectTo(2);
        words.SelectTo(0);
        box.Take(new Message.Text("!"));
        Assert.Equal("one two three!", box.Text);
    }

    [Fact]
    public void Not_past_a_tab_and_not_by_text_thats_elsewhere()
    {
        var line = new TypedLine();
        line.Observe(new Message.Text("name"));
        line.Observe(new Message.Key(PcKey.Tab, true));
        line.Observe(new Message.Text("two words"));
        var sent = new List<Message>();
        var words = new WordSelection(sent.Add, line);
        Assert.Equal(2, words.Most);
        words.SelectTo(99);
        Assert.Equal((9, 0), (line.Selected, line.Beyond));

        line.Observe(new Message.Button(MouseButton.Left, true)); // clicked somewhere
        Assert.False(line.HasSelection);
        words = new WordSelection(sent.Add, line);
        Assert.NotEmpty(line.Text); // only looking at it doesn't lose it
        words.SelectTo(2);
        Assert.Equal(("", 0, 2), (line.Text, line.Selected, line.Beyond));
    }

    [Fact]
    public void Copying_keeps_a_selection_and_cutting_takes_it()
    {
        var line = new TypedLine();
        void Shortcut(string letter)
        {
            line.Observe(new Message.Key(PcKey.Ctrl, true));
            line.Observe(new Message.Text(letter));
            line.Observe(new Message.Key(PcKey.Ctrl, false));
        }
        line.Observe(new Message.Text("one two"));
        new WordSelection(_ => { }, line).SelectTo(1);
        Shortcut("c");
        Assert.True(line.HasSelection);
        Shortcut("x");
        Assert.Equal(("one ", "Ctrl+X", false), (line.Text, line.LastKey, line.IsStale));
        Shortcut("v"); // back where it was
        Assert.Equal(("one two", 7, false), (line.Text, line.Caret, line.IsStale));
        Shortcut("v"); // and again
        line.Observe(new Message.Text("!"));
        Assert.Equal("one twotwo!", line.Text);

        line.Observe(new Message.Button(MouseButton.Left, true)); // to another spot
        Shortcut("v");
        Assert.Equal(("two", false), (line.Text, line.IsStale));

        // Pasted over a selection, it takes its place.
        line.Observe(new Message.Text(" six"));
        new WordSelection(_ => { }, line).SelectTo(1);
        Shortcut("v");
        Assert.Equal("two two", line.Text);

        // What was copied from before all this text, or by the PC's own menu, isn't known.
        new WordSelection(_ => { }, line).SelectTo(3);
        Shortcut("c");
        Shortcut("v");
        Assert.True(line.IsStale);
        line.Observe(new Message.Text("new"));
        new WordSelection(_ => { }, line).SelectTo(1);
        Shortcut("c");
        line.Observe(new Message.Button(MouseButton.Right, true));
        Shortcut("v");
        Assert.True(line.IsStale);
    }
}
