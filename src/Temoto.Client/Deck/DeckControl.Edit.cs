using Avalonia;
using Avalonia.Media;
using Temoto.Client.Theme;

namespace Temoto.Client.Deck;

// Choosing what the layout has, on the deck itself: every card can be dragged by any part of it or taken out, and the strip offers the rest.
public sealed partial class DeckControl
{
    private const double EditMs = 60, Dimmed = 0.3;
    private const long HoldToEditMs = 450;

    /// <summary>How far everything but the cards has dimmed.</summary>
    private double _dim;

    public bool IsEditing { get; private set; }

    public void Edit()
    {
        if (IsEditing)
            return;
        CancelTouches();
        _swapArmedUntil = null;
        IsEditing = true;
        Rearrange(animate: true);
    }

    public void EndEdit()
    {
        if (!IsEditing)
            return;
        CancelTouches();
        IsEditing = false;
        Rearrange(animate: true);
    }

    /// <summary>The quick way in: a tap on it moves things as well.</summary>
    private void HoldSwap(Touch touch, long now)
    {
        if (now - touch.Began < HoldToEditMs)
            return;
        if (_settings.Haptics)
            _platform.Haptic();
        Edit();
    }

    /// <summary>While editing, a card is all handle.</summary>
    private Element? EditAt(Point at)
    {
        if (_drag is not null)
            return null;
        var button = _elements.Where(e => e.Place.Part is Part.RemoveButton or Part.AddButton or Part.DoneButton).MinBy(e => Distance(e.Place.Bounds, at));
        if (button is not null && Distance(button.Place.Bounds, at) <= 5)
            return button;
        var card = _elements.Find(e => e.Place.Part == Part.Card && e.Place.Bounds.Contains(at));
        return card is null ? null : _elements.Find(e => e.Place.Part == Part.Handle && card.Place.Bounds.Contains(e.Place.Bounds.Center));
    }

    /// <summary>What a tap on one of the buttons does.</summary>
    private void TapEdit(Placement place)
    {
        if (place.Part == Part.DoneButton)
        {
            EndEdit();
            return;
        }
        if (place.Group is not { } group)
            return;
        var side = Side.Showing(group, place.Part == Part.AddButton);
        if (place.Part == Part.AddButton && Arrangement.IsLater(group))
        {
            side = side with
            {
                Arrangement = Arrangement.With(side.Arrangement, group, IsPortrait),
                SplitArrangement = side.SplitArrangement is { } split ? Arrangement.With(split, group, IsPortrait, isSplit: true) : null,
            };
        }
        if (IsPortrait)
            _settings.Portrait = side;
        else
            _settings.Landscape = side;
    }

    private bool MoveEdit(double passed)
    {
        double to = IsEditing ? 1 : 0;
        if (_dim == to)
            return false;
        _dim = Math.Abs(to - _dim) < 0.01 ? to : _dim + (to - _dim) * Ease.Toward(passed, EditMs);
        return true;
    }

    private double OpacityOf(Element e) => Math.Clamp((Now - e.BornAt) / BornMs, 0, 1)
        * (e.Place.Part is Part.Card or Part.Handle or Part.RemoveButton or Part.AddButton or Part.DoneButton or Part.Status ? 1 : 1 - _dim * (1 - Dimmed));

    /// <summary>What each card is, over what's dimmed on it.</summary>
    private void DrawNames(DrawingContext context, DeckGroup? dragged, Vector offset)
    {
        if (_dim < 0.05)
            return;
        foreach (var e in _elements.Where(e => e.Place.Part == Part.Card))
        {
            var center = e.Now.Center + (e.Place.Group == dragged ? offset : default);
            using (context.PushTransform(Matrix.CreateRotation(Matrix.ToRadians(e.Now.Angle)) * Matrix.CreateTranslation(center.X, center.Y)))
            using (context.PushOpacity(_dim * OpacityOf(e)))
                Write(context, NameOf(e.Place.Group!.Value), new Point(0, 9), 17, _palette.Text, e.Now.Size.Width - 8);
        }
    }

    private static string NameOf(DeckGroup group) => group switch { DeckGroup.KeyboardRight => nameof(DeckGroup.Keyboard), DeckGroup.Typed => "Text bar", _ => group.ToString() };

    private void DrawRemove(DrawingContext context, Rect r, double heat, double swell)
    {
        var size = 26 * swell;
        context.DrawEllipse(Brush(Palette.Mix(Palette.Mix(_palette.Key, _palette.Text, 0.25), _palette.Accent, heat)), null, r.Center, size / 2, size / 2);
        DrawIcon(context, Icon.Close, r.Center, 17 * swell, Palette.Mix(_palette.Text, _palette.OnAccent, heat));
    }

    private void DrawAdd(DrawingContext context, DeckGroup group, Rect r, double heat, double swell)
    {
        Fill(context, Palette.Mix(_palette.Key, _palette.Accent, heat), r, 10);
        var front = Palette.Mix(_palette.Text, _palette.OnAccent, Math.Round(heat * 6) / 6);
        var icon = group switch { DeckGroup.Keyboard => Icon.Keyboard, DeckGroup.Pad => Icon.Pad, DeckGroup.Buttons => Icon.Mouse, DeckGroup.Wheel => Icon.Wheel, DeckGroup.Typed => Icon.Minus, DeckGroup.Shortcuts => Icon.Bolt, DeckGroup.Volume => Icon.Speaker, _ => Icon.Apps };
        DrawIcon(context, icon, new Point(r.Center.X + 6, r.Y + 19), 21 * swell, front);
        if (group == DeckGroup.Buttons)
            DrawIcon(context, Icon.MouseLeft, new Point(r.Center.X + 6, r.Y + 19), 21 * swell, front);
        DrawIcon(context, Icon.Plus, new Point(r.Center.X - 13, r.Y + 19), 14 * swell, Palette.Mix(_palette.Accent, _palette.OnAccent, heat));
        Write(context, NameOf(group), new Point(r.Center.X, r.Bottom - 12), 12, front, r.Width - 4);
    }

    private void DrawDone(DrawingContext context, Rect r, double heat, double swell)
    {
        Fill(context, Palette.Mix(_palette.Accent, _palette.Text, heat * 0.25), r, 10);
        Write(context, "Done", r.Center, 15 * swell, _palette.OnAccent, r.Width - 8);
    }
}
