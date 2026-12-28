using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>One phone's input: remembers what it holds down, to let go of it all when the phone goes away.</summary>
public sealed class PhoneInput(IInputInjector injector)
{
    private readonly HashSet<PcKey> _keys = [];
    private readonly HashSet<MouseButton> _buttons = [];

    public void Apply(Message message)
    {
        switch (message)
        {
            case Message.Move m:
                injector.Move(m.Dx, m.Dy);
                break;
            case Message.Wheel m:
                injector.Wheel(m.Dx, m.Dy);
                break;
            case Message.Text m:
                injector.Text(m.Value, _keys.Contains(PcKey.Ctrl) || _keys.Contains(PcKey.Alt) || _keys.Contains(PcKey.Win));
                break;
            case Message.Button m:
                if (m.Down ? _buttons.Add(m.Which) : _buttons.Remove(m.Which))
                    injector.Button(m.Which, m.Down);
                break;
            case Message.Key { Down: true } m:
                _keys.Add(m.Which);
                injector.Key(m.Which, true); // again while held is a repeat
                break;
            case Message.Key m:
                if (_keys.Remove(m.Which))
                    injector.Key(m.Which, false);
                break;
        }
    }

    public void ReleaseAll()
    {
        foreach (var button in _buttons)
            injector.Button(button, false);
        foreach (var key in _keys)
            injector.Key(key, false);
        _buttons.Clear();
        _keys.Clear();
    }
}
