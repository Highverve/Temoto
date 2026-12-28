using Avalonia;
using Avalonia.Media;
using Temoto.Client.Theme;

namespace Temoto.Client.Deck;

// The button for the profiles: a tap opens their page, and holding it, or sliding off it at once, offers the ones on either side.
public sealed partial class DeckControl
{
    private const double SwitchAt = 34, SwitcherMs = 180;
    private const long NoticeMs = 1600;

    private Touch? _switcher;
    private long _switcherAt;
    /// <summary>-1 for the one before, 1 for the next, 0 to stay; and where the mark is, on its way there.</summary>
    private int _switchTo;
    private double _switchMark;
    private string? _notice;
    private long _noticeUntil;

    public event Action? ProfilesRequested;

    /// <summary>For tests.</summary>
    internal int? SwitchingTo => _switcher is null ? null : _switchTo;

    private void HoldProfiles(Touch touch, long now)
    {
        if (_switcher is null && now - touch.Began >= HoldMs)
            OpenSwitcher(touch, now);
    }

    private void SlideProfiles(Touch touch, long now)
    {
        var moved = touch.Last.X - touch.Start.X;
        if (_switcher is null && Math.Abs(moved) > SpaceSlop)
            OpenSwitcher(touch, now);
        if (_switcher != touch)
            return;
        var to = _settings.Profiles.Count < 2 || Math.Abs(moved) < SwitchAt ? 0 : Math.Sign(moved);
        if (to == _switchTo)
            return;
        _switchTo = to;
        if (_settings.Haptics)
            _platform.Haptic();
        InvalidateVisual();
        Wake();
    }

    private void OpenSwitcher(Touch touch, long now)
    {
        (_switcher, _switcherAt, _switchTo, _switchMark) = (touch, now, 0, 0);
        if (_settings.Haptics)
            _platform.Haptic();
        InvalidateVisual();
        Wake();
    }

    private void CloseSwitcher(bool isMeant, long now)
    {
        if (_switcher is null)
            return;
        _switcher = null;
        InvalidateVisual();
        if (!isMeant || _switchTo == 0)
            return;
        CancelTouches(); // another finger's key may not be there any more
        _settings.UseProfile(_settings.ProfileBeside(_switchTo));
        (_notice, _noticeUntil) = (_settings.Layout.Name, now + NoticeMs);
        Wake();
    }

    private bool MoveSwitcher(long now, double passed)
    {
        if (_notice is not null && now >= _noticeUntil)
        {
            _notice = null;
            InvalidateVisual();
        }
        if (_switcher is null)
            return false;
        _switchMark = Math.Abs(_switchTo - _switchMark) < 0.01 ? _switchTo : _switchMark + (_switchTo - _switchMark) * Ease.Toward(passed, 45);
        return _switchMark != _switchTo || now - _switcherAt < SwitcherMs + 40;
    }

    private void DrawSwitcher(DrawingContext context)
    {
        if (_switcher is not { } touch)
            return;
        const double height = 58, inset = 5;
        var button = touch.On.Place.Bounds;
        var width = Math.Min(Canvas.Width - 16, 384);
        var bubble = new Rect(Math.Clamp(button.Center.X - width / 2, 8, Math.Max(8, Canvas.Width - width - 8)), button.Y - height - 10, width, height);
        var from = new Point(button.Center.X, bubble.Bottom);
        var scale = 0.6 + 0.4 * Ease.OutBack(Math.Clamp((Now - _switcherAt) / SwitcherMs, 0, 1));
        using var pop = context.PushTransform(Matrix.CreateTranslation(-from.X, -from.Y) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(from.X, from.Y));
        Bubble(context, bubble);
        if (_settings.Profiles.Count < 2)
        {
            Write(context, "Only one profile so far. Tap to add more.", bubble.Center, 14, _palette.Muted, width - 24);
            return;
        }
        var cell = (width - 2 * inset) / 3;
        var middle = new Rect(bubble.X + inset + cell, bubble.Y + inset, cell, height - 2 * inset);
        Fill(context, _palette.Accent, middle.Translate(new Vector(_switchMark * cell, 0)), 8);
        for (var side = -1; side <= 1; side++)
        {
            var r = middle.Translate(new Vector(side * cell, 0));
            var front = Palette.Mix(_palette.Text, _palette.OnAccent, Math.Round(Math.Clamp(1 - Math.Abs(side - _switchMark), 0, 1) * 6) / 6);
            var name = Text(_settings.Profiles[_settings.ProfileBeside(side)].Name, 14, front, cell - (side == 0 ? 10 : 34));
            context.DrawText(name, new Point(r.Center.X + side * -9 - name.Width / 2, r.Center.Y - name.Height / 2));
            if (side != 0)
                DrawIcon(context, side < 0 ? Icon.Left : Icon.Right, new Point(side < 0 ? r.X + 13 : r.Right - 13, r.Center.Y), 16, front);
        }
    }
}
