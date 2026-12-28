using Temoto.Protocol;

namespace Temoto.Client.Input;

public enum LatchState { Off, Once, Locked }

/// <summary>One of Shift, Ctrl, Alt and Win.</summary>
public sealed class Latch(PcKey key)
{
    public PcKey Key { get; } = key;
    public LatchState State { get; internal set; }
    /// <summary>A finger is on it.</summary>
    public bool IsHeld { get; internal set; }
    public bool IsActive => IsHeld || State != LatchState.Off;

    internal bool Used;
    internal bool IsDownOnPc;
    internal long LastTap = long.MinValue / 2;
}

/// <summary>
/// Shift, Ctrl, Alt and Win as a phone does shift: tap for the next key only, double-tap to lock, or hold while
/// pressing others. Win doesn't lock: a second tap presses it alone, for the Start menu.
/// Locked shift is caps lock: it changes letters, and leaves keys such as Enter alone.
/// </summary>
public sealed class ModifierKeys(Action<Message> send)
{
    public const int DoubleTapMs = 350;

    private readonly Latch[] _all = [new(PcKey.Shift), new(PcKey.Ctrl), new(PcKey.Alt), new(PcKey.Win)];

    public event Action? Changed;

    public Latch this[PcKey key] => _all.First(l => l.Key == key);
    private Latch Shift => _all[0];
    public bool IsShifted => Shift.IsActive;
    public bool HasShortcut => _all.Skip(1).Any(l => l.IsActive);

    public void Press(PcKey key)
    {
        var latch = this[key];
        latch.IsHeld = true;
        latch.Used = false;
        Changed?.Invoke();
    }

    public void Release(PcKey key, long now)
    {
        var latch = this[key];
        if (!latch.IsHeld)
            return;
        latch.IsHeld = false;
        if (latch.Used)
        {
            latch.State = LatchState.Off;
        }
        else
        {
            var isDouble = now - latch.LastTap < DoubleTapMs;
            latch.LastTap = now;
            if (key == PcKey.Win && latch.State == LatchState.Once)
            {
                Tap(PcKey.Win);
                latch.State = LatchState.Off;
            }
            else
            {
                latch.State = latch.State switch
                {
                    LatchState.Off => LatchState.Once,
                    LatchState.Once when isDouble => LatchState.Locked,
                    _ => LatchState.Off,
                };
            }
        }
        // A locked Ctrl or Alt is really held, so Alt+Tab, Tab and Ctrl+scrolling work.
        SetDown(latch, latch.State == LatchState.Locked && key != PcKey.Shift);
        Changed?.Invoke();
    }

    /// <summary>Types text with whatever is active.</summary>
    public void Type(string text)
    {
        // Shift has already chosen the letter; for others in a shortcut (Ctrl+Shift+1) it must be pressed.
        Begin(withShift: HasShortcut && text.ToUpperInvariant() == text.ToLowerInvariant());
        send(new Message.Text(text));
        End();
    }

    public void Tap(PcKey key)
    {
        send(new Message.Key(key, true));
        send(new Message.Key(key, false));
    }

    /// <summary>Puts the active modifiers down on the PC, for a key, click or scroll about to come.</summary>
    public void Begin(bool withShift = true)
    {
        foreach (var latch in _all)
        {
            if (!latch.IsActive)
                continue;
            latch.Used = true;
            if (latch.Key != PcKey.Shift || (withShift && (latch.IsHeld || latch.State == LatchState.Once)))
                SetDown(latch, true);
        }
    }

    /// <summary>After what <see cref="Begin"/> was for: those meant for one key are done.</summary>
    public void End()
    {
        foreach (var latch in _all)
        {
            if (latch.IsHeld || latch.State == LatchState.Locked)
                continue;
            latch.State = LatchState.Off;
            SetDown(latch, false);
        }
        Changed?.Invoke();
    }

    /// <summary>Everything off, as when the connection went.</summary>
    public void Reset()
    {
        foreach (var latch in _all)
        {
            latch.IsHeld = false;
            latch.State = LatchState.Off;
            SetDown(latch, false);
        }
        Changed?.Invoke();
    }

    private void SetDown(Latch latch, bool down)
    {
        if (latch.IsDownOnPc == down)
            return;
        latch.IsDownOnPc = down;
        send(new Message.Key(latch.Key, down));
    }
}
