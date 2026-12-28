using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>Puts input into the PC, exactly as told; what's held is <see cref="PhoneInput"/>'s to track.</summary>
public interface IInputInjector
{
    void Key(PcKey key, bool down);
    /// <param name="asShortcut">Ctrl, Alt or Win is held, so it must arrive as key presses.</param>
    void Text(string text, bool asShortcut);
    void Move(int dx, int dy);
    void Button(MouseButton button, bool down);
    void Wheel(int dx, int dy);
}
