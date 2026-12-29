using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Temoto.Client.Input;
using Temoto.Client.Settings;
using Temoto.Client.Theme;
using Temoto.Protocol;
using MouseButton = Temoto.Protocol.MouseButton;

namespace Temoto.Client.Deck;

/// <summary>
/// The keyboard, the mouse and the strip under them: one control that draws and hit-tests every piece itself,
/// so each can glide and turn on its own to where a rotation or a swap puts it.
/// </summary>
public sealed partial class DeckControl : Control
{
    private const double MoveMs = 380, PaletteMs = 250;
    private const long HoldMs = 320, RepeatAfterMs = 400, RepeatEveryMs = 45, ArmedMs = 2500;
    private const double PopMs = 260, BornMs = 260;
    private const double NearEnough = 14, SlideOff = 10, RoundSlideOff = 4, RestWithin = 6, SpaceSlop = 14, SpaceStep = 13;
    private const double ChoiceWidth = 42;
    private const double DragSlop = 6, DragStick = 16;
    private const double HeatMs = 28, CoolMs = 110, SpringPace = 0.034, SpringDamping = 0.42, MostGrowth = 0.1, GrowBy = 7;
    private const double BubbleMs = 150;
    private const double DotWidth = 28, DotHeight = 58, DotMargin = 8, DotBorder = 3;

    private readonly record struct Pose(Point Center, Size Size, double Angle);

    private sealed class Element(string id)
    {
        public string Id { get; } = id;
        public Placement Place;
        public Pose From, To, Now;
        /// <summary>When it came, if that was while everything glides: it fades in.</summary>
        public long BornAt = -10_000;
        /// <summary>Just pressed, and still to light up: even the quickest tap does, before it fades.</summary>
        public bool IsRising;
        /// <summary>How far it's lit in the accent, 0 to 1, and how far it's grown under a finger, on a spring to 1.</summary>
        public double Heat, Growth, GrowthSpeed;
    }

    private sealed class Touch(Element on, Point at, long began)
    {
        public Element On = on;
        public Point Start = at, Last = at;
        public long Began = began;
        /// <summary>Its character is typed, or its work is otherwise over: lifting does nothing more.</summary>
        public bool IsDone;
        public bool IsChoosing;
        public int Choice;
        /// <summary>Where the mark on the choice is, on its way to it.</summary>
        public double Mark;
        /// <summary>When its bubble came up.</summary>
        public long PoppedAt = began;
        public bool IsSwiping;
        public long? RepeatAt;
        /// <summary>A Backspace not sent yet, as holding it opens the slider.</summary>
        public bool IsWaiting;
        /// <summary>As it was pressed: the element under the finger may become another layer's key.</summary>
        public KeyDef? Key = on.Place.Key;
    }

    /// <summary>A group on its way somewhere else: everywhere it could go, by where its handle would be.</summary>
    private sealed class Drag(DeckGroup group, List<(string Arrangement, Point Handle)> spots, string current, Vector grab)
    {
        public readonly DeckGroup Group = group;
        public readonly List<(string Arrangement, Point Handle)> Spots = spots;
        public string Current = current;
        /// <summary>From the handle to where it was taken hold of.</summary>
        public readonly Vector Grab = grab;
        public Point Finger;
    }

    private readonly ClientSettings _settings;
    /// <summary>To the PC; the second without the typed text taking notice.</summary>
    private readonly Action<Message> _send, _sendUnseen;
    private readonly IPlatform _platform;
    private readonly ModifierKeys _modifiers;
    private readonly Trackpad _trackpad;
    private readonly ScrollStick _bar;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<int, Touch> _touches = [];
    private readonly TypedLine _typed = new();
    private readonly TypedBar _typedBar;
    private Drag? _drag;
    private readonly Dictionary<(string, double, Color), FormattedText> _texts = [];

    private List<Element> _elements = [];
    private Layer _layer;
    private int _angle;
    private Palette _palette, _paletteFrom, _paletteTo;
    private long _paletteAt = -10_000, _moveAt = -10_000;
    private long? _swapArmedUntil, _clearArmedUntil;
    private long _clearAt = -10_000;
    private bool _isBlinkDue;
    private bool _isTicking;
    private long _tickedAt;
    private (string Text, bool IsConnected, Viewing Viewing, bool HasApps, bool HasClips, bool HasSound) _status = ("", false, Viewing.None, false, false, false);

    public DeckControl(ClientSettings settings, IPlatform platform, Action<Message> send, Palette palette)
    {
        (_settings, _platform) = (settings, platform);
        _sendUnseen = send;
        _send = send = Observed(send);
        _typedBar = new TypedBar(_typed);
        _palette = _paletteFrom = _paletteTo = palette;
        _modifiers = new ModifierKeys(send);
        _modifiers.Changed += () => Wake();
        _trackpad = new Trackpad(send, _modifiers, settings);
        _bar = new ScrollStick(send, settings);
        ClipToBounds = true;
        _thumbAt = _shownAt = ZoomAt;
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ClientSettings.Portrait) or nameof(ClientSettings.Landscape) or nameof(ClientSettings.ShowView) or nameof(ClientSettings.Shortcuts))
                Rearrange(animate: true);
            else if (e.PropertyName is nameof(ClientSettings.ViewZoom) or nameof(ClientSettings.SmoothView) or nameof(ClientSettings.ViewSmoothness))
            {
                Watch();
                Wake();
            }
        };
        platform.SafeInsetsChanged += () => Rearrange(animate: false);
    }

    /// <summary>The settings, or just the PC's page of them.</summary>
    public event Action<bool>? SettingsRequested;

    /// <summary>How far the content is turned in the window; setting it turns everything there.</summary>
    public int Angle
    {
        get => _angle;
        set
        {
            if (_angle == value)
                return;
            Face(value, animate: true);
        }
    }

    /// <summary>Turns to an angle, at once if the window itself turned.</summary>
    public void Face(int angle, bool animate)
    {
        CancelTouches();
        _angle = angle;
        Rearrange(animate);
    }

    public void SetPalette(Palette palette)
    {
        (_paletteFrom, _paletteTo, _paletteAt) = (_palette, palette, Now);
        Wake();
    }

    public void SetStatus(string text, bool isConnected, Viewing viewing = Viewing.None, bool hasApps = false, bool hasClips = false, bool hasSound = false)
    {
        if (_status.IsConnected && !isConnected)
        {
            CancelTouches();
            ForgetApps();
            ForgetClips();
            ForgetSound();
        }
        _status = (text, isConnected, viewing, hasApps, hasClips, hasSound);
        Watch();
        WatchApps();
        WatchClips();
        WatchSound();
        InvalidateVisual();
    }

    /// <summary>Lets go of everything, as when the settings open over it or the connection goes.</summary>
    public void CancelTouches()
    {
        foreach (var touch in _touches.Values.Where(t => !t.IsDone))
            LetGo(touch);
        EndSlide(isMeant: false, Now);
        CloseActions();
        _touches.Clear();
        _trackpad.Cancel();
        _bar.LetGo();
        Wake();
        _modifiers.Reset();
        InvalidateVisual();
    }

    private long Now => _clock.ElapsedMilliseconds;
    private Size Canvas => Turn.Canvas(Bounds.Size, _angle);

    // ---- Where things are ----

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Rearrange(animate: false);
    }

    private void Rearrange(bool animate)
    {
        var window = Bounds.Size;
        if (window.Width <= 0 || window.Height <= 0)
            return;
        var toWindow = Turn.ToWindow(window, _angle);
        var places = Layout(_drag?.Current ?? SavedArrangement);
        var before = _elements.ToDictionary(e => e.Id);
        _elements = places.ConvertAll(place =>
        {
            var to = new Pose(toWindow.Transform(place.Bounds.Center), place.Bounds.Size, _angle);
            if (!before.TryGetValue(place.Id, out var element))
                return new Element(place.Id) { Place = place, From = to, To = to, Now = to, BornAt = animate ? Now : -10_000 };
            element.Place = place;
            element.From = element.Now;
            element.To = to with { Angle = element.Now.Angle + Turn.Shortest(element.Now.Angle, _angle) };
            if (!animate)
                element.Now = element.From = element.To;
            return element;
        });
        _moveAt = animate ? Now : _moveAt;
        Watch();
        WatchApps();
        WatchClips();
        WatchSound();
        Wake();
        InvalidateVisual();
    }

    private bool IsPortrait => Canvas.Height >= Canvas.Width;

    private string? SavedArrangement
    {
        get => IsSplit ? Side.SplitArrangement ?? Arrangement.Split(Side.Arrangement) : Side.Arrangement;
        set
        {
            if (IsPortrait)
                _settings.Portrait = Side with { Arrangement = value };
            else
                _settings.Landscape = IsSplit ? Side with { SplitArrangement = value } : Side with { Arrangement = value };
        }
    }

    /// <summary>The layout in use, this way up.</summary>
    private LayoutSide Side => IsPortrait ? _settings.Portrait : _settings.Landscape;

    private List<Placement> Layout(string? arrangement) => DeckLayout.Compute(Canvas, Turn.Insets(_platform.SafeInsets, _angle), new DeckOptions(
        arrangement, Side.KeyboardShare / 100, KeyboardLayers.Rows(_layer, Side.NumberRow, IsSplit), Side.ShowTyped, _settings.ShowView, Side.Shows, IsEditing, IsSplit,
        Side.RadialKeyboard ? KeyboardLayers.Radial(_layer == Layer.Numbers ? Layer.Symbols : _layer, Side.NumberRow) : null, ShowsClips, _layer == Layer.Numbers,
        Side.ShortcutLines ?? (IsPortrait ? 2 : 1)));

    private bool IsSplit => Side.SplitKeyboard && !IsPortrait;

    internal TypedLine Typed => _typed;
    internal int Arriving => _typedBar.Arriving(Now);

    /// <summary>A second finger, which headless input hasn't got. For tests.</summary>
    internal void HoldForTest(string id, int finger)
    {
        var element = _elements.First(e => e.Id == id);
        PressKey(_touches[finger] = new Touch(element, element.Place.Bounds.Center, Now), Now);
    }

    internal void LiftForTest(int finger)
    {
        if (_touches.Remove(finger, out var touch))
            LetGo(touch);
    }

    /// <summary>How lit and how big a thing is. For tests.</summary>
    internal (double Heat, double Scale) Press(string id) => _elements.First(e => e.Id == id) is var e ? (e.Heat, ScaleOf(e)) : default;

    /// <summary>The quickest tap there could be, without its effect. For tests.</summary>
    internal void TapLight(string id) => _elements.First(e => e.Id == id).IsRising = true;

    /// <summary>One frame of the presses, however busy the PC is. For tests.</summary>
    internal void PressFrame(double ms) => Press(Now, ms);

    /// <summary>Where a thing is, in the window. For tests.</summary>
    internal Point? Find(string id) => _elements.FirstOrDefault(e => e.Id == id)?.To.Center;

    private Element? At(Point canvas)
    {
        if (IsEditing)
            return EditAt(canvas);
        // Gaps belong to whatever is nearest.
        var nearest = _elements.Where(e => e.Place.Part is not (Part.Card or Part.Dial)).MinBy(e => Distance(e.Place, canvas));
        return nearest is not null && Distance(nearest.Place, canvas) <= NearEnough ? nearest : null;
    }

    private static double Distance(Placement place, Point p) => !place.IsRound ? Distance(place.Bounds, p)
        : Math.Max(0, ((Vector)(p - place.Bounds.Center)).Length - place.Bounds.Width / 2);

    private static double Distance(Rect r, Point p) =>
        new Vector(Math.Max(0, Math.Max(r.X - p.X, p.X - r.Right)), Math.Max(0, Math.Max(r.Y - p.Y, p.Y - r.Bottom))).Length;

    private Point ToCanvas(PointerEventArgs e) => Turn.ToWindow(Bounds.Size, _angle).Invert().Transform(e.GetPosition(this));

    // ---- Frames, only while something moves or is held ----

    /// <param name="isStill">Only waiting (on a held key, say): by a timer, as no frames come while nothing is redrawn.</param>
    private void Wake(bool isStill = false)
    {
        if (_isTicking || TopLevel.GetTopLevel(this) is not { } top)
            return;
        _isTicking = true;
        if (isStill)
            DispatcherTimer.RunOnce(Tick, TimeSpan.FromMilliseconds(15));
        else
            top.RequestAnimationFrame(_ => Tick());
    }

    private void Tick()
    {
        _isTicking = false;
        var now = Now;
        var passed = Math.Clamp(now - _tickedAt, 0, 33);
        _tickedAt = now;
        var isMoving = Move(now) | Press(now, passed) | MoveView(now, passed) | MoveSight(passed) | MoveSlide(now, passed) | MoveSwitcher(now, passed) | MoveEdit(passed) | MoveApps(passed) | MoveClips(now, passed) | MoveSound(now, passed) | MoveShortcuts(passed);
        var wasScrolling = _bar.IsActive;
        _bar.Tick(now);
        _trackpad.Tick(now);
        foreach (var touch in _touches.Values.ToList())
            Hold(touch, now);
        var disarmed = _swapArmedUntil <= now;
        if (disarmed)
            _swapArmedUntil = null;

        if (_clearArmedUntil <= now)
        {
            (_clearArmedUntil, _clearAt) = (null, now);
            disarmed = true;
        }
        isMoving |= _typedBar.Tick(now) | now - _clearAt < PopMs + 40;

        if (isMoving || wasScrolling || disarmed)
            InvalidateVisual();
        if (isMoving || _bar.IsActive)
            Wake();
        else if (_touches.Count > 0 || _trackpad.NeedsTicks || _swapArmedUntil is not null || _clearArmedUntil is not null || _notice is not null)
            Wake(isStill: true);
        AwaitBlink(now);
    }

    // The caret flashes twice a second: a timer to the next change, rather than frames all the while.
    private void AwaitBlink(long now)
    {
        if (_isBlinkDue || !Side.ShowTyped || !Side.Shows(DeckGroup.Keyboard) || _typedBar.UntilBlink(now) is not { } wait)
            return;
        _isBlinkDue = true;
        DispatcherTimer.RunOnce(() =>
        {
            _isBlinkDue = false;
            InvalidateVisual();
            Wake();
        }, TimeSpan.FromMilliseconds(Math.Max(wait, 1)));
    }

    private bool Move(long now)
    {
        var recolor = Math.Clamp((now - _paletteAt) / PaletteMs, 0, 1);
        var isRecoloring = !ReferenceEquals(_palette, _paletteTo);
        if (isRecoloring)
            _palette = Palette.Lerp(_paletteFrom, _paletteTo, recolor);

        var t = Math.Clamp((now - _moveAt) / MoveMs, 0, 1);
        var isMoving = false;
        var eased = t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
        foreach (var e in _elements)
        {
            isMoving |= now - e.BornAt < BornMs + 40;
            if (e.Now == e.To)
                continue;
            isMoving = true;
            e.Now = t >= 1 ? e.To : new Pose(
                e.From.Center + (e.To.Center - e.From.Center) * eased,
                new Size(Mix(e.From.Size.Width, e.To.Size.Width), Mix(e.From.Size.Height, e.To.Size.Height)),
                Mix(e.From.Angle, e.To.Angle));
        }
        return isMoving || isRecoloring;

        double Mix(double a, double b) => a + (b - a) * eased;
    }

    /// <summary>Lights up and grows what's pressed, and lets go of what isn't.</summary>
    private bool Press(long now, double passed)
    {
        var isMoving = false;
        foreach (var e in _elements)
        {
            var isPressed = e.IsRising || _touches.Values.Any(t => !t.IsDone && t.On.Id == e.Id && t != _slide?.Touch); // the slider covers its key
            var heat = isPressed ? 1 : Lit(e);
            var growth = isPressed ? 1 : 0;
            if (e.Heat == heat && e.Growth == growth && e.GrowthSpeed == 0)
            {
                e.IsRising = false;
                continue;
            }
            isMoving = true;
            e.Heat += (heat - e.Heat) * Ease.Toward(passed, heat > e.Heat ? HeatMs : CoolMs);
            if (Math.Abs(heat - e.Heat) < 0.01)
                e.Heat = heat;
            e.IsRising &= e.Heat < 0.9;
            // In small steps, or a late frame would throw the spring.
            const double step = 3;
            for (var left = passed; left > 0; left -= step)
            {
                var ms = Math.Min(step, left);
                e.GrowthSpeed += (SpringPace * SpringPace * (growth - e.Growth) - 2 * SpringDamping * SpringPace * e.GrowthSpeed) * ms;
                e.Growth += e.GrowthSpeed * ms;
            }
            if (Math.Abs(growth - e.Growth) < 0.01 && Math.Abs(e.GrowthSpeed) < 0.0005)
                (e.Growth, e.GrowthSpeed) = (growth, 0);
        }
        foreach (var touch in _touches.Values.Where(t => t is { IsDone: false, Key.Kind: KeyKind.Character }))
        {
            isMoving |= now - touch.PoppedAt < BubbleMs + 40;
            if (!touch.IsChoosing || touch.Mark == touch.Choice)
                continue;
            touch.Mark = Math.Abs(touch.Choice - touch.Mark) < 0.01 ? touch.Choice : touch.Mark + (touch.Choice - touch.Mark) * Ease.Toward(passed, 45);
            isMoving = true;
        }
        return isMoving;
    }

    /// <summary>How far a thing is lit without a finger on it.</summary>
    private double Lit(Element element) => element.Place switch
    {
        { Part: Part.Key, Key: { Kind: KeyKind.Modifier } key } when _modifiers[key.Pc] is { IsActive: true } latch =>
            // Shift shows a single tap by its filled arrow, as on Gboard; the others have no arrow, so by a tint.
            latch.State == LatchState.Locked ? 1 : latch.Key == PcKey.Shift ? 0 : 0.45,
        { Part: Part.SwapButton } when _swapArmedUntil is not null => 1,
        { Part: Part.ClearButton } when _clearArmedUntil is not null => 1,
        _ => 0,
    };

    private static bool Grows(Part part) => part is Part.Key or Part.LeftButton or Part.MiddleButton or Part.RightButton
        or Part.ClearButton or Part.SettingsButton or Part.SwapButton or Part.ViewButton or Part.ProfilesButton or Part.ClipsButton
        or Part.RemoveButton or Part.AddButton or Part.DoneButton or Part.MuteButton or Part.MicrophoneButton;

    /// <summary>By a tenth, or for anything big by a few DIP.</summary>
    private static double ScaleOf(Element e) => !Grows(e.Place.Part) ? 1
        : 1 + e.Growth * Math.Min(MostGrowth, GrowBy / Math.Max(1, Math.Max(e.Now.Size.Width, e.Now.Size.Height)));

    // ---- Touch ----

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = ToCanvas(e);
        if (_touches.ContainsKey(e.Pointer.Id))
            return;
        if (IsSliding)
        {
            e.Handled = true; // one thing at a time: a click or a letter now would put the selection somewhere else
            return;
        }
        var now = Now;
        if (_actionsAt is not null && ActionBar.Contains(at))
        {
            e.Pointer.Capture(this);
            e.Handled = true;
            var cells = ActionCells();
            _action = (e.Pointer.Id, Enumerable.Range(0, cells.Length).MinBy(i => Distance(cells[i], at)));
            if (_settings.Haptics)
                _platform.Haptic();
            InvalidateVisual();
            return;
        }
        if (At(at) is not { } element)
            return;
        e.Pointer.Capture(this);
        e.Handled = true;
        foreach (var earlier in _touches.Values.Where(t => t.IsWaiting))
            SendWaiting(earlier);
        if (element.Place.Part == Part.Key)
            CloseActions();
        if (element.Place.Part == Part.Key)
        {
            // Fast typing: the next finger lands before the last one lifts, and the order pressed is the order typed.
            foreach (var earlier in _touches.Values.Where(t => t is { IsDone: false, IsSwiping: false, Key.Kind: KeyKind.Character or KeyKind.Space }))
                Commit(earlier);
        }
        var touch = _touches[e.Pointer.Id] = new Touch(element, at, now);
        element.IsRising = true;
        if (element.Place.Part is not (Part.Pad or Part.ScrollBar or Part.Typed or Part.Status or Part.ZoomBar or Part.Apps or Part.Clips or Part.Shortcuts or Part.VolumeBar) && _settings.Haptics)
            _platform.Haptic();
        switch (element.Place.Part)
        {
            case Part.Key:
                PressKey(touch, now);
                break;
            case Part.Pad:
                _trackpad.Down(e.Pointer.Id, at, now);
                break;
            case Part.ScrollBar:
                _modifiers.Begin();
                _bar.Hold(OnBar(element, at), now);
                break;
            case Part.LeftButton or Part.MiddleButton or Part.RightButton:
                _modifiers.Begin();
                _send(new Message.Button(ButtonOf(element), true));
                break;
            case Part.Apps:
                PressApps(touch, now);
                break;
            case Part.Clips:
                PressClips(touch, now);
                break;
            case Part.Shortcuts:
                PressShortcuts(touch, now);
                break;
            case Part.VolumeBar:
                PressVolume(touch);
                break;
            case Part.ZoomBar:
                PressZoom(touch);
                break;
        }
        Wake();
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_touches.TryGetValue(e.Pointer.Id, out var touch) || touch.IsDone)
            return;
        var at = ToCanvas(e);
        touch.Last = at;
        var now = Now;
        switch (touch.On.Place.Part)
        {
            case Part.Pad:
                _trackpad.Move(e.Pointer.Id, at, now);
                if (!_settings.ShowView)
                {
                    InvalidateVisual(); // its pattern lights up around the finger
                    Wake();
                }
                break;
            case Part.ScrollBar:
                _bar.Hold(OnBar(touch.On, at), now);
                break;
            case Part.Handle:
                DragGroup(touch);
                break;
            case Part.Apps:
                SlideApps(touch, now);
                break;
            case Part.Clips:
                SlideClips(touch, now);
                break;
            case Part.Shortcuts:
                SlideShortcuts(touch, now);
                break;
            case Part.VolumeBar:
                SlideVolume(touch);
                break;
            case Part.ProfilesButton:
                SlideProfiles(touch, now);
                break;
            case Part.ZoomBar:
                SlideZoom(touch);
                break;
            case Part.Key when touch.IsChoosing:
                Choose(touch);
                break;
            case Part.Key when touch.IsWaiting && touch.Start.X - at.X > SpaceSlop:
                OpenSlide(touch, now); // sliding off at once is meant as well
                break;
            case Part.Key when _slide?.Touch == touch:
                Wake();
                InvalidateVisual();
                break;
            case Part.Typed:
            case Part.Key when touch.Key!.Kind == KeyKind.Space:
                SlideCaret(touch);
                break;
            case Part.Key when touch.Key!.Kind == KeyKind.Character
                && Distance(touch.On.Place, at) > (touch.On.Place.IsRound ? RoundSlideOff : SlideOff) && At(at) is { Place.Key.Kind: KeyKind.Character } other && other != touch.On:
                (touch.On, touch.Key, touch.Began, touch.PoppedAt) = (other, other.Place.Key, now, now); // slid onto the key that was meant
                other.IsRising = true;
                touch.Start = at;
                Wake();
                InvalidateVisual();
                break;
            case Part.Key when touch.On.Place.IsRound && ((Vector)(at - touch.Start)).Length > RestWithin:
                (touch.Start, touch.Began) = (at, now); // on its way to another: that isn't holding this one
                break;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_action is { } action && action.Finger == e.Pointer.Id)
        {
            e.Handled = true;
            _action = null;
            if (Distance(ActionCells()[action.Action], ToCanvas(e)) <= NearEnough)
                Do(action.Action);
            InvalidateVisual();
            Wake();
            return;
        }
        if (!_touches.Remove(e.Pointer.Id, out var touch))
            return;
        e.Handled = true;
        Wake();
        InvalidateVisual();
        if (touch.IsDone)
            return;
        var now = Now;
        var isOver = Distance(touch.On.Place.Bounds, ToCanvas(e)) <= NearEnough;
        switch (touch.On.Place.Part)
        {
            case Part.Key when touch.IsWaiting:
                SendWaiting(touch);
                break;
            case Part.Key when _slide?.Touch == touch:
                touch.Last = ToCanvas(e);
                EndSlide(isMeant: true, now);
                break;
            case Part.Key when touch.Key!.Kind is KeyKind.Character or KeyKind.Space && !touch.IsSwiping:
                Commit(touch);
                break;
            case Part.Key when touch.Key!.Kind == KeyKind.Modifier:
                _modifiers.Release(touch.Key.Pc, now);
                break;
            case Part.Pad:
                _trackpad.Up(e.Pointer.Id, now);
                Wake();
                break;
            case Part.ScrollBar:
                _bar.LetGo();
                _modifiers.End();
                Wake();
                break;
            case Part.Apps:
                ReleaseApps(touch, isMeant: true, isOver, now);
                break;
            case Part.Clips:
                ReleaseClips(touch, isMeant: true, isOver, now);
                break;
            case Part.Shortcuts:
                ReleaseShortcuts(touch, isMeant: true, isOver, now);
                break;
            case Part.VolumeBar:
                EndVolume(touch);
                break;
            case Part.MuteButton or Part.MicrophoneButton:
                if (isOver)
                    ToggleMute(touch.On.Place.Part == Part.MicrophoneButton);
                break;
            case Part.ClipsButton:
                if (isOver)
                    ToggleClips();
                break;
            case Part.RemoveButton or Part.AddButton or Part.DoneButton:
                if (isOver)
                    TapEdit(touch.On.Place);
                break;
            case Part.SettingsButton or Part.Status:
                if (isOver)
                    SettingsRequested?.Invoke(touch.On.Place.Part == Part.Status);
                break;
            case Part.ProfilesButton when _switcher == touch:
                CloseSwitcher(isMeant: true, now);
                break;
            case Part.ProfilesButton:
                if (isOver)
                    ProfilesRequested?.Invoke();
                break;
            case Part.Handle:
                Drop(keep: true);
                break;
            case Part.Typed when touch.IsSwiping:
                LetGo(touch);
                break;
            case Part.Typed:
                if (isOver)
                    MoveCaret(ToCanvas(e).X - touch.On.Place.Bounds.Center.X);
                break;
            case Part.ClearButton:
                if (isOver)
                    TapClear(now);
                break;
            case Part.ViewButton:
                if (isOver)
                    _settings.ShowView = !_settings.ShowView;
                break;
            case Part.SwapButton:
                if (isOver)
                    TapSwap(now);
                break;
            default:
                LetGo(touch);
                break;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_action?.Finger == e.Pointer.Id)
        {
            _action = null;
            InvalidateVisual();
        }
        // Also comes after an ordinary release, which has removed it by then. Otherwise Android took the touch.
        if (!_touches.Remove(e.Pointer.Id, out var touch) || touch.IsDone)
            return;
        LetGo(touch);
        InvalidateVisual();
    }

    /// <summary>Ends a touch without it typing anything, undoing what it holds down.</summary>
    private void LetGo(Touch touch)
    {
        touch.IsDone = true;
        switch (touch.On.Place.Part)
        {
            case Part.ProfilesButton when _switcher == touch:
                CloseSwitcher(isMeant: false, Now);
                break;
            case Part.Handle:
                Drop(keep: false);
                break;
            case Part.Apps:
                ReleaseApps(touch, isMeant: false, isOver: false, Now);
                break;
            case Part.Clips:
                ReleaseClips(touch, isMeant: false, isOver: false, Now);
                break;
            case Part.Shortcuts:
                ReleaseShortcuts(touch, isMeant: false, isOver: false, Now);
                break;
            case Part.VolumeBar:
                EndVolume(touch);
                break;
            case Part.Pad:
                _trackpad.Cancel();
                break;
            case Part.ScrollBar:
                _bar.LetGo();
                Wake();
                _modifiers.End();
                break;
            case Part.LeftButton or Part.MiddleButton or Part.RightButton:
                _send(new Message.Button(ButtonOf(touch.On), false));
                _modifiers.End();
                break;
            case Part.Key when touch.IsWaiting:
                touch.IsWaiting = false;
                break;
            case Part.Key when _slide?.Touch == touch:
                EndSlide(isMeant: false, Now);
                break;
            case Part.Key when touch.Key!.Kind == KeyKind.Pc:
                _send(new Message.Key(touch.Key.Pc, false));
                _modifiers.End();
                break;
            case Part.Key when touch.Key!.Kind == KeyKind.Modifier:
                _modifiers.Release(touch.Key.Pc, Now);
                break;
            case Part.Typed or Part.Key when touch.IsSwiping:
                _modifiers.End();
                break;
        }
    }

    /// <summary>Where on the bar the dot goes for a finger there: -1 at the top, 1 at the bottom. Lying down, left is up.</summary>
    private static double OnBar(Element bar, Point at)
    {
        var from = at - bar.Place.Bounds.Center;
        return (IsLying(bar.Place.Bounds) ? from.X : from.Y) / DotTravel(bar.Place.Bounds);
    }

    private static bool IsLying(Rect bar) => bar.Width > bar.Height;
    private static double DotTravel(Rect bar) => Math.Max(1, Math.Max(bar.Width, bar.Height) / 2 - DotHeight / 2 - DotMargin);

    private void PressKey(Touch touch, long now)
    {
        var key = touch.Key!;
        switch (key.Kind)
        {
            case KeyKind.Pc when OpensSlide(key):
                touch.IsWaiting = true;
                break;
            case KeyKind.Pc:
                _modifiers.Begin();
                _send(new Message.Key(key.Pc, true));
                touch.RepeatAt = key.Repeats ? now + RepeatAfterMs : null;
                break;
            case KeyKind.Modifier:
                _modifiers.Press(key.Pc);
                break;
            case KeyKind.Layer:
                _layer = key.Target;
                touch.IsDone = true;
                Rearrange(animate: false);
                break;
        }
    }

    /// <summary>What time does to a finger resting on a key.</summary>
    private void Hold(Touch touch, long now)
    {
        if (!touch.IsDone && touch.On.Place.Part == Part.ProfilesButton)
            HoldProfiles(touch, now);
        if (!touch.IsDone && touch.On.Place.Part == Part.Apps)
            HoldApps(touch, now);
        if (!touch.IsDone && touch.On.Place.Part == Part.Clips)
            HoldClips(touch, now);
        if (!touch.IsDone && touch.On.Place.Part == Part.Shortcuts)
            HoldShortcuts(touch, now);
        if (!touch.IsDone && touch.On.Place.Part == Part.SwapButton)
            HoldSwap(touch, now);
        if (touch.IsDone || touch.Key is not { } key)
            return;
        if (touch.IsWaiting)
        {
            if (now - touch.Began >= HoldMs)
                OpenSlide(touch, now);
        }
        else if (touch.RepeatAt <= now)
        {
            _send(new Message.Key(key.Pc, true));
            touch.RepeatAt = now + RepeatEveryMs;
        }
        else if (key.Alternates.Count > 0 && !touch.IsChoosing && now - touch.Began >= HoldMs)
        {
            touch.IsChoosing = true;
            touch.PoppedAt = now;
            if (_settings.Haptics)
                _platform.Haptic();
            Choose(touch);
            InvalidateVisual();
        }
    }

    private void Choose(Touch touch)
    {
        var cells = ChoiceCells(touch);
        var choice = Enumerable.Range(0, cells.Length).MinBy(i => Math.Abs(cells[i].Center.X - touch.Last.X));
        if (choice == touch.Choice)
            return;
        touch.Choice = choice;
        Wake();
        InvalidateVisual();
    }

    /// <summary>Sliding along the space bar or the typed text: the PC's caret goes along.</summary>
    private void SlideCaret(Touch touch)
    {
        var moved = touch.Last.X - touch.Start.X;
        if (!touch.IsSwiping)
        {
            if (Math.Abs(moved) < SpaceSlop)
                return;
            touch.IsSwiping = true;
            touch.Start = touch.Last;
            _modifiers.Begin(); // so Shift selects and Ctrl goes by words
            InvalidateVisual();
            return;
        }
        for (; Math.Abs(moved) >= SpaceStep; moved = touch.Last.X - touch.Start.X)
        {
            var step = Math.Sign(moved);
            touch.Start += new Vector(step * SpaceStep, 0);
            _modifiers.Tap(step < 0 ? PcKey.Left : PcKey.Right);
        }
    }

    /// <summary>It was only a tap of Backspace.</summary>
    private void SendWaiting(Touch touch)
    {
        (touch.IsWaiting, touch.IsDone) = (false, true);
        _modifiers.Tap(PcKey.Backspace);
    }

    private void Commit(Touch touch)
    {
        touch.IsDone = true;
        var key = touch.Key!;
        _modifiers.Type(key.Kind == KeyKind.Space ? " " : Cased(touch.IsChoosing ? key.Alternates[touch.Choice] : key.Label));
        InvalidateVisual();
    }

    private bool HasTyped => _typed.Text.Length > 0 || _typed.LastKey is not null;

    private void TapClear(long now)
    {
        if (!HasTyped)
            return;
        _clearAt = now;
        if (_clearArmedUntil is null)
        {
            _clearArmedUntil = now + ArmedMs;
        }
        else
        {
            _clearArmedUntil = null;
            _typed.Clear();
            _typedBar.Sync(now);
        }
        Wake();
    }

    /// <summary>Moves the PC's caret, by arrow keys, to where the typed text was tapped.</summary>
    private void MoveCaret(double fromCaret)
    {
        var place = _typedBar.CaretAt(fromCaret) - _typed.Beyond;
        WordSelection.LetGo(_sendUnseen, _typed); // back to one caret
        var steps = _status.IsConnected ? _typed.StepsTo(place) : 0;
        if (steps == 0)
            return;
        if (_settings.Haptics)
            _platform.Haptic();
        for (var i = 0; i < Math.Abs(steps); i++)
            _modifiers.Tap(steps < 0 ? PcKey.Left : PcKey.Right);
    }

    private void TapSwap(long now)
    {
        if (_swapArmedUntil is null)
        {
            _swapArmedUntil = now + ArmedMs;
            Wake();
            return;
        }
        _swapArmedUntil = null;
        CancelTouches();
        SavedArrangement = Arrangement.Swap(SavedArrangement, IsPortrait, Side.Shows(DeckGroup.Keyboard), IsSplit);
    }

    private void DragGroup(Touch touch)
    {
        if (_drag is null)
        {
            if (((Vector)(touch.Last - touch.Start)).Length < DragSlop || touch.On.Place.Group is not { } group)
                return;
            var now = Arrangement.Write(Arrangement.Read(SavedArrangement, IsPortrait, IsSplit));
            var spots = Arrangement.Moves(now, group, IsPortrait, IsSplit)
                .Where(a => a == now || !Side.RadialKeyboard || !Arrangement.IsBesideKeyboard(a, group)) // which is laid out elsewhere, so it isn't a place to put it
                .Select(a => (a, Layout(a).First(p => p.Part == Part.Handle && p.Group == group).Bounds.Center)).ToList();
            _drag = new Drag(group, spots, now, touch.Start - touch.On.Place.Bounds.Center);
        }
        _drag.Finger = touch.Last;
        double Away(Point spot) => ((Vector)(spot + _drag.Grab - _drag.Finger)).Length;
        var best = _drag.Spots.MinBy(s => Away(s.Handle));
        var current = _drag.Spots.First(s => s.Arrangement == _drag.Current);
        // A clear win only, so it doesn't flutter halfway between two.
        if (best.Arrangement != _drag.Current && Away(best.Handle) + DragStick < Away(current.Handle))
        {
            _drag.Current = best.Arrangement;
            if (_settings.Haptics)
                _platform.Haptic();
            Rearrange(animate: true);
        }
        InvalidateVisual();
    }

    private void Drop(bool keep)
    {
        if (_drag is not { } drag)
            return;
        // From under the finger, it glides into place.
        var offset = DragOffset();
        foreach (var e in _elements.Where(e => e.Place.Group == drag.Group))
            e.Now = e.Now with { Center = e.Now.Center + offset };
        _drag = null;
        if (keep)
            SavedArrangement = drag.Current;
        Rearrange(animate: true);
    }

    /// <summary>What brings the dragged group's handle under the finger, in the window.</summary>
    private Vector DragOffset()
    {
        if (_drag is null || _elements.FirstOrDefault(e => e.Place.Part == Part.Handle && e.Place.Group == _drag.Group) is not { } handle)
            return default;
        return Turn.ToWindow(Bounds.Size, _angle).Transform(_drag.Finger - _drag.Grab) - handle.Now.Center;
    }

    private Action<Message> Observed(Action<Message> send) => message =>
    {
        send(message);
        // Not while disconnected: it would show typing that went nowhere.
        if (!_status.IsConnected || !_typed.Observe(message))
            return;
        SyncTyped(Now);
        if (_actionsAt is not null && !_typed.HasSelection && !_hasCopied)
            CloseActions(); // clicked away
    };

    private static MouseButton ButtonOf(Element element) => element.Place.Part switch
    {
        Part.LeftButton => MouseButton.Left,
        Part.RightButton => MouseButton.Right,
        _ => MouseButton.Middle,
    };

    // ß has no single capital, and √ no case at all.
    private string Cased(string text) => _modifiers.IsShifted && text.ToUpperInvariant() is { Length: 1 } upper ? upper : text;

    // ---- Drawing ----

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brush(See(_palette.Background, 1)), new Rect(Bounds.Size)); // even if clear, or touches would fall through
        var held = _touches.Values.Where(t => !t.IsDone).ToList();
        // The big surfaces first, so the keys stay in sight when they cross.
        // A dragged group goes over everything, under the finger.
        var dragged = _drag?.Group;
        var offset = DragOffset();
        foreach (var e in _elements.OrderBy(e => dragged is not null && e.Place.Group == dragged).ThenBy(e => e.Place.Part == Part.RemoveButton).ThenByDescending(e => e.Now.Size.Width * e.Now.Size.Height))
        {
            var center = dragged is not null && e.Place.Group == dragged ? e.Now.Center + offset : e.Now.Center;
            var scale = ScaleOf(e);
            var pose = Matrix.CreateScale(scale, scale) * Matrix.CreateRotation(Matrix.ToRadians(e.Now.Angle)) * Matrix.CreateTranslation(center.X, center.Y);
            using (context.PushTransform(pose))
            using (context.PushOpacity(OpacityOf(e)))
                Draw(context, e, new Rect(e.Now.Size).Translate(new Vector(-e.Now.Size.Width / 2, -e.Now.Size.Height / 2)));
        }
        DrawNames(context, dragged, offset);
        using (context.PushTransform(Turn.ToWindow(Bounds.Size, _angle)))
        {
            foreach (var touch in held.Where(t => t.Key?.Kind == KeyKind.Character))
            {
                if (touch.IsChoosing)
                    DrawChoices(context, touch);
                else if (_settings.KeyPreview)
                    DrawPreview(context, touch);
            }
            DrawActions(context);
            DrawSlide(context);
            DrawSwitcher(context);
            DrawAppList(context);
        }
    }

    private void Draw(DrawingContext context, Element element, Rect r)
    {
        var heat = element.Heat;
        // What's on a button grows a little more than it.
        var swell = 1 + 0.12 * element.Growth;
        switch (element.Place.Part)
        {
            case Part.Card:
                var isDragged = _drag?.Group == element.Place.Group;
                context.DrawRectangle(Brush(See(Palette.Mix(_palette.Background, _palette.Pad, isDragged ? 1 : 0.55), isDragged ? 0.2 : 0.72)),
                    isDragged ? new Pen(Brush(_palette.Accent), 1.5) : null, r, 16, 16);
                break;
            case Part.Handle:
                var grip = new Rect(r.Center.X - 20, r.Center.Y - 2, 40, 4);
                Fill(context, Palette.Mix(WithAlpha(_palette.Muted, 0.55), _palette.Accent, heat), grip, 2);
                break;
            case Part.Typed:
                Fill(context, See(_palette.Pad, 0.5), r, 8);
                _typedBar.Draw(context, r, _palette, Now);
                break;
            case Part.ClearButton:
                DrawClear(context, r, heat, swell);
                break;
            case Part.Key:
                DrawKey(context, element.Place.Key!, r, heat, swell, element.Place.IsRound);
                break;
            case Part.Pad:
                Fill(context, See(_palette.Pad, 0.8), r, 14);
                if (_settings.ShowView)
                    DrawView(context, r);
                else
                    DrawPattern(context, r, element);
                break;
            case Part.ZoomBar:
                DrawZoom(context, r, element);
                break;
            case Part.ViewButton:
                Fill(context, WithAlpha(_palette.SpecialKey, heat), r, 10);
                DrawIcon(context, Icon.Eye, r.Center, 24 * swell, _settings.ShowView ? _palette.Accent : _palette.Muted);
                break;
            case Part.LeftButton or Part.MiddleButton or Part.RightButton:
                Fill(context, Palette.Mix(See(_palette.Key, 0.35), _palette.Accent, heat), r, 10);
                var part = ButtonOf(element) switch { MouseButton.Left => Icon.MouseLeft, MouseButton.Right => Icon.MouseRight, _ => Icon.MouseMiddle };
                DrawIcon(context, Icon.Mouse, r.Center, 30 * swell, Palette.Mix(_palette.Muted, _palette.OnAccent, heat));
                DrawIcon(context, part, r.Center, 30 * swell, Palette.Mix(_palette.Accent, _palette.OnAccent, heat));
                break;
            case Part.ScrollBar:
                DrawScrollBar(context, r, heat);
                break;
            case Part.SettingsButton:
                Fill(context, WithAlpha(_palette.SpecialKey, heat), r, 10);
                DrawIcon(context, Icon.Settings, r.Center, 24 * swell, _palette.Muted);
                break;
            case Part.ProfilesButton:
                Fill(context, WithAlpha(_palette.SpecialKey, heat), r, 10);
                DrawIcon(context, Icon.Profiles, r.Center, 24 * swell, _switcher is null ? _palette.Muted : _palette.Accent);
                break;
            case Part.SwapButton:
                Fill(context, WithAlpha(_palette.Accent, heat), r, 10);
                // The arrows point the way the sections will go.
                using (context.PushTransform(Matrix.CreateRotation(Canvas.Height > Canvas.Width ? Math.PI / 2 : 0)))
                    DrawIcon(context, Icon.Swap, r.Center, 26 * swell, Palette.Mix(_palette.Muted, _palette.OnAccent, heat));
                break;
            case Part.Status:
                DrawStatus(context, r);
                break;
            case Part.Dial:
                context.DrawEllipse(Brush(See(_palette.Pad, 0.6)), null, r.Center, r.Width / 2, r.Height / 2);
                break;
            case Part.Clips:
                DrawClips(context, r, heat);
                break;
            case Part.ClipsButton:
                // By the text bar it looks like the bin at its other end.
                if (element.Place.Group is null)
                    Fill(context, WithAlpha(_palette.SpecialKey, heat), r, 10);
                else
                    Fill(context, Palette.Mix(See(_palette.Pad, 0.5), _palette.SpecialKey, heat), r, 8);
                DrawIcon(context, Icon.Clipboard, r.Center, 22 * swell, HasClipsOpen ? _palette.Accent : _palette.Muted);
                break;
            case Part.Apps:
                DrawApps(context, r, heat);
                break;
            case Part.Shortcuts:
                DrawShortcuts(context, r, element);
                break;
            case Part.VolumeBar:
                DrawVolume(context, r);
                break;
            case Part.MuteButton or Part.MicrophoneButton:
                DrawMute(context, r, element.Place.Part == Part.MicrophoneButton, heat, swell);
                break;
            case Part.RemoveButton:
                DrawRemove(context, r, heat, swell);
                break;
            case Part.AddButton:
                DrawAdd(context, element.Place.Group!.Value, r, heat, swell);
                break;
            case Part.DoneButton:
                DrawDone(context, r, heat, swell);
                break;
        }
    }

    private void DrawKey(DrawingContext context, KeyDef key, Rect r, double heat, double swell, bool isRound)
    {
        var latch = key.Kind == KeyKind.Modifier ? _modifiers[key.Pc] : null;
        var isLocked = latch?.State == LatchState.Locked;
        var isShift = latch?.Key == PcKey.Shift;
        Fill(context, Palette.Mix(See(key.IsSpecial ? _palette.SpecialKey : _palette.Key, key.IsSpecial ? 0.45 : 0.32), _palette.Accent, heat), r, isRound ? r.Width / 2 : 7);

        // In steps, so that the shapes of the text can be kept, and only once the key is more accent than not.
        var front = Palette.Mix(_palette.Text, _palette.OnAccent, Math.Round(Math.Clamp((heat - 0.5) * 2.5, 0, 1) * 6) / 6);
        if (key.Kind == KeyKind.Space)
        {
            foreach (var (icon, side) in new[] { (Icon.Left, -1), (Icon.Right, 1) })
                DrawIcon(context, icon, r.Center + new Vector(side * r.Width * (isRound ? 0.24 : 0.38), 0), isRound ? 10 : 13, WithAlpha(_palette.Muted, 0.6));
            return;
        }
        if (key.Icon != Icon.None)
        {
            DrawIcon(context, isShift && latch!.IsActive ? Icon.ShiftFilled : key.Icon, r.Center, Math.Min(22, r.Height * 0.55) * swell, front);
            if (isShift && isLocked)
                context.FillRectangle(Brush(front), new Rect(r.Center.X - 6, r.Center.Y + Math.Min(13, r.Height * 0.34), 12, 2));
            return;
        }
        var isCharacter = key.Kind == KeyKind.Character;
        var size = isCharacter ? Math.Min(23, r.Height * 0.52) : Math.Min(14, r.Height * 0.36);
        var hasHint = key.Alternates.Count > 0 && r.Height > 30;
        Write(context, isCharacter ? Cased(key.Label) : key.Label, r.Center + new Vector(0, hasHint ? 2 : 0), size, front, isRound ? r.Width * 0.84 : r.Width - 2);
        if (hasHint)
            Write(context, key.Alternates[0], isRound ? r.Center + new Vector(r.Width * 0.27, -r.Width * 0.27) : r.TopRight + new Vector(-7, 8), isRound ? 9 : 10, _palette.Muted, 14);
    }

    private void DrawScrollBar(DrawingContext context, Rect r, double heat)
    {
        if (IsLying(r))
        {
            // The same bar on its side, its top to the left.
            var upright = new Rect(-r.Height / 2, -r.Width / 2, r.Height, r.Width);
            using (context.PushTransform(Matrix.CreateRotation(-Math.PI / 2) * Matrix.CreateTranslation(r.Center.X, r.Center.Y)))
                DrawScrollBar(context, upright, heat);
            return;
        }
        Fill(context, See(_palette.SpecialKey, 0.5), r, 14);
        var dot = new Rect(r.Center.X - DotWidth / 2, r.Center.Y + _bar.Position * DotTravel(r) - DotHeight / 2, DotWidth, DotHeight);
        // Ridges like a wheel's, moving with the scrolling and fading toward the ends.
        const double spacing = 16;
        var travelled = (_bar.Travelled * spacing % spacing + spacing) % spacing;
        // They stop short of the dot, leaving a border around it that's just the bar.
        using (context.PushGeometryClip(Around(r, dot.Inflate(DotBorder))))
        {
            for (var y = r.Y + travelled; y < r.Bottom; y += spacing)
            {
                var fromMiddle = Math.Abs(y - r.Center.Y) / (r.Height / 2);
                if (fromMiddle < 0.92)
                    Fill(context, WithAlpha(_palette.Muted, 0.45 * (1 - fromMiddle * fromMiddle)), new Rect(r.Center.X - 11, y - 1.5, 22, 3), 1.5);
            }
        }
        Fill(context, Palette.Mix(Palette.Mix(_palette.SpecialKey, _palette.Text, 0.6), _palette.Accent, heat), dot, DotWidth / 2);
    }

    /// <summary>All of one rectangle but an upright pill in it.</summary>
    private static StreamGeometry Around(Rect all, Rect pill)
    {
        var geometry = new StreamGeometry();
        using var pen = geometry.Open();
        pen.SetFillRule(FillRule.EvenOdd);
        pen.BeginFigure(all.TopLeft, isFilled: true);
        pen.LineTo(all.TopRight);
        pen.LineTo(all.BottomRight);
        pen.LineTo(all.BottomLeft);
        pen.EndFigure(isClosed: true);
        var radius = pill.Width / 2;
        var end = new Size(radius, radius);
        pen.BeginFigure(new Point(pill.X, pill.Y + radius), isFilled: true);
        pen.ArcTo(new Point(pill.Right, pill.Y + radius), end, 0, false, SweepDirection.Clockwise);
        pen.LineTo(new Point(pill.Right, pill.Bottom - radius));
        pen.ArcTo(new Point(pill.X, pill.Bottom - radius), end, 0, false, SweepDirection.Clockwise);
        pen.EndFigure(isClosed: true);
        return geometry;
    }

    private void DrawStatus(DrawingContext context, Rect r)
    {
        if (IsEditing)
        {
            Write(context, "Drag to move, or × to remove", r.Center, 13, _palette.Muted, r.Width - 8);
            return;
        }
        var text = _swapArmedUntil is not null ? "Tap again to swap" : _notice ?? _status.Text;
        var layout = Text(text, 13, _palette.Muted, Math.Max(20, r.Width - 24));
        var left = r.Center.X - layout.Width / 2;
        context.DrawText(layout, new Point(left + 7, r.Center.Y - layout.Height / 2));
        if (_swapArmedUntil is null && _notice is null)
            context.DrawEllipse(Brush(_status.IsConnected ? Color.Parse("#3DB56C") : WithAlpha(_palette.Muted, 0.5)), null, new Point(left - 4, r.Center.Y), 4, 4);
    }

    private void DrawClear(DrawingContext context, Rect r, double heat, double swell)
    {
        var isArmed = _clearArmedUntil is not null;
        Fill(context, Palette.Mix(See(_palette.Pad, 0.5), _palette.Accent, heat), r, 8);
        // The new icon pops in whenever it changes.
        var pop = Ease.OutBack(Math.Clamp((Now - _clearAt) / PopMs, 0, 1)) * swell;
        var color = Palette.Mix(WithAlpha(_palette.Muted, HasTyped ? 1 : 0.4), _palette.OnAccent, heat);
        DrawIcon(context, isArmed ? Icon.Check : Icon.Trash, r.Center, Math.Max(1, 21 * pop), color);
    }

    private void DrawPreview(DrawingContext context, Touch touch)
    {
        var key = touch.On.Place.Bounds;
        var width = Math.Max(key.Width + 10, 40);
        var x = Math.Clamp(key.Center.X - width / 2, 2, Math.Max(2, Canvas.Width - width - 2));
        var bubble = new Rect(x, Math.Max(2, key.Y - 56), width, 52);
        using var pop = Pop(context, touch, new Point(key.Center.X, bubble.Bottom));
        Bubble(context, bubble);
        Write(context, Cased(touch.Key!.Label), bubble.Center, 28, _palette.Text, width);
    }

    /// <summary>Grows a bubble out of its key.</summary>
    private DrawingContext.PushedState Pop(DrawingContext context, Touch touch, Point from)
    {
        var scale = 0.5 + 0.5 * Ease.OutBack(Math.Clamp((Now - touch.PoppedAt) / BubbleMs, 0, 1));
        return context.PushTransform(Matrix.CreateTranslation(-from.X, -from.Y) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(from.X, from.Y));
    }

    private void DrawChoices(DrawingContext context, Touch touch)
    {
        var cells = ChoiceCells(touch);
        using var pop = Pop(context, touch, new Point(touch.On.Place.Bounds.Center.X, cells[0].Bottom));
        Bubble(context, cells.Aggregate((a, b) => a.Union(b)).Inflate(4));
        var step = cells.Length > 1 ? cells[1].X - cells[0].X : 0;
        Fill(context, _palette.Accent, cells[0].Translate(new Vector(step * touch.Mark, 0)), 8);
        for (var i = 0; i < cells.Length; i++)
        {
            var isChosen = i == touch.Choice;
            Write(context, Cased(touch.Key!.Alternates[i]), cells[i].Center, 22, isChosen ? _palette.OnAccent : _palette.Text, ChoiceWidth);
        }
    }

    // The first is right over the key, the rest to its right, or to its left near the edge.
    private Rect[] ChoiceCells(Touch touch)
    {
        var key = touch.On.Place.Bounds;
        var count = touch.Key!.Alternates.Count;
        var first = Math.Clamp(key.Center.X - ChoiceWidth / 2, 6, Math.Max(6, Canvas.Width - ChoiceWidth - 6));
        var toRight = first + count * ChoiceWidth <= Canvas.Width - 6;
        var y = Math.Max(6, key.Y - 58);
        return [.. Enumerable.Range(0, count).Select(i => new Rect(first + (toRight ? i : -i) * ChoiceWidth, y, ChoiceWidth, 48))];
    }

    private void Bubble(DrawingContext context, Rect r) =>
        context.DrawRectangle(Brush(_palette.Key), new Pen(Brush(WithAlpha(_palette.Muted, 0.35))), r, 10, 10, BoxShadows.Parse("0 3 10 0 #50000000"));

    private void Fill(DrawingContext context, Color color, Rect r, double radius) => context.DrawRectangle(Brush(color), null, r, radius, radius);

    private void DrawIcon(DrawingContext context, Icon icon, Point center, double size, Color color) => DrawShape(context, Icons.Shape(icon), center, size, color);

    /// <summary>Something on a 24 by 24 grid.</summary>
    private static void DrawShape(DrawingContext context, Geometry shape, Point center, double size, Color color)
    {
        using (context.PushTransform(Matrix.CreateTranslation(-12, -12) * Matrix.CreateScale(size / 24, size / 24) * Matrix.CreateTranslation(center.X, center.Y)))
            context.DrawGeometry(Brush(color), null, shape);
    }

    private void Write(DrawingContext context, string text, Point center, double size, Color color, double width)
    {
        var layout = Text(text, size, color, double.PositiveInfinity);
        if (layout.Width > width)
            layout = Text(text, Math.Max(7, size * width / layout.Width), color, double.PositiveInfinity);
        context.DrawText(layout, new Point(center.X - layout.Width / 2, center.Y - layout.Height / 2));
    }

    private FormattedText Text(string text, double size, Color color, double maxWidth)
    {
        size = Math.Round(size, 1);
        if (_texts.TryGetValue((text, size, color), out var made) && double.IsPositiveInfinity(maxWidth))
            return made;
        made = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, Brush(color));
        if (!double.IsPositiveInfinity(maxWidth))
        {
            (made.MaxTextWidth, made.MaxLineCount, made.Trimming) = (maxWidth, 1, TextTrimming.CharacterEllipsis);
            return made;
        }
        if (_texts.Count > 1500)
            _texts.Clear(); // a change of palette passes through many colors
        return _texts[(text, size, color)] = made;
    }

    /// <summary>A surface's color, letting this much of a backdrop through if there is one.</summary>
    private Color See(Color color, double through) => WithAlpha(color, 1 - through * _palette.Glass);

    private static Color WithAlpha(Color color, double alpha) => new((byte)(color.A * Math.Clamp(alpha, 0, 1)), color.R, color.G, color.B);
    private static IImmutableSolidColorBrush Brush(Color color) => new Avalonia.Media.Immutable.ImmutableSolidColorBrush(color);
}
