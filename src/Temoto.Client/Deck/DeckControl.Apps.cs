using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Temoto.Client.Theme;
using Temoto.Protocol;

namespace Temoto.Client.Deck;

// The PC's open apps, as on its taskbar: a tap switches to one, again to its next window, or if it has but one minimizes that, and holding lists its windows.
public sealed partial class DeckControl
{
    private const double AppCell = 48, AppIconSize = 32, AppsDecayMs = 325, AppsStill = 0.02;
    private const double RowHeight = 46, LeastRowHeight = 32, ListWidth = 330;

    private sealed class AppTouch(Touch touch, int index, double offset)
    {
        public readonly Touch Touch = touch;
        public readonly int Index = index;
        public double Offset = offset;
        public bool IsScrolling;
        /// <summary>The app whose windows are listed, as it was then: the list doesn't change under the finger.</summary>
        public Message.App? Listed;
        public int Choice = -1;
        public double Along;
        public long MovedAt;
    }

    private Message.Apps? _apps;
    private readonly Dictionary<ushort, Bitmap> _appIcons = [];
    private bool _isWatchingApps;
    private AppTouch? _appTouch;
    private int _litApp = -1;
    /// <summary>How far the row is scrolled, in DIP, and how fast it still glides, in DIP a millisecond.</summary>
    private double _appsOffset, _appsSpeed;

    /// <summary>The open apps, or an app's icon, from any thread.</summary>
    public void ShowApps(Message news)
    {
        Bitmap? icon = null;
        if (news is Message.AppIcon { Image.Length: > 0 } drawn)
        {
            try
            {
                icon = new Bitmap(new MemoryStream(drawn.Image));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                return; // its letter will do
            }
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (news is Message.AppIcon { Id: var id } && icon is not null)
            {
                if (_appIcons.Remove(id, out var old))
                    old.Dispose();
                _appIcons[id] = icon;
            }
            else if (news is Message.Apps apps && _isWatchingApps)
            {
                _apps = apps;
            }
            Wake();
            InvalidateVisual();
        });
    }

    /// <summary>Tells the PC whether the apps are in sight, if that changed.</summary>
    private void WatchApps()
    {
        var isWanted = _status is { IsConnected: true, HasApps: true } && !IsCovered && Side.Shows(DeckGroup.Apps);
        if (isWanted == _isWatchingApps)
            return;
        _isWatchingApps = isWanted;
        if (_status.IsConnected)
            _send(new Message.WatchApps(isWanted));
    }

    private void ForgetApps()
    {
        (_apps, _isWatchingApps, _appsOffset, _appsSpeed) = (null, false, 0, 0);
        foreach (var icon in _appIcons.Values)
            icon.Dispose();
        _appIcons.Clear(); // the next connection numbers them anew
    }

    private int AppCount => _apps?.Open.Count ?? 0;

    private static double Length(Rect r) => IsLying(r) ? r.Width : r.Height;

    private double MostOffset(Rect r) => Math.Max(0, AppCount * AppCell - Length(r));

    private Rect AppCellAt(Rect r, int index)
    {
        // In the middle while they all fit.
        var from = Math.Max(0, (Length(r) - AppCount * AppCell) / 2) - Math.Min(_appsOffset, MostOffset(r)) + index * AppCell;
        return IsLying(r) ? new Rect(r.X + from, r.Y, AppCell, r.Height) : new Rect(r.X, r.Y + from, r.Width, AppCell);
    }

    private void PressApps(Touch touch, long now)
    {
        if (_appTouch is not null)
        {
            touch.IsDone = true;
            return;
        }
        var r = touch.On.Place.Bounds;
        var wasGliding = Math.Abs(_appsSpeed) > AppsStill;
        _appsSpeed = 0;
        _appsOffset = Math.Min(_appsOffset, MostOffset(r));
        // Stopping it is all that a touch on a gliding row does.
        var index = wasGliding ? -1 : Enumerable.Range(0, AppCount).Where(i => Distance(AppCellAt(r, i), touch.Start) < 1).DefaultIfEmpty(-1).First();
        _appTouch = new AppTouch(touch, index, _appsOffset) { MovedAt = now, Along = Along(r, touch.Start) };
        _litApp = index;
        if (index >= 0 && _settings.Haptics)
            _platform.Haptic();
    }

    private static double Along(Rect r, Point at) => IsLying(r) ? at.X : at.Y;

    private void SlideApps(Touch touch, long now)
    {
        if (_appTouch is not { } mine || mine.Touch != touch)
            return;
        var r = touch.On.Place.Bounds;
        if (mine.Listed is not null)
        {
            var rows = AppRows(mine);
            var choice = Array.FindIndex(rows, row => row.Inflate(new Thickness(24, 0)).Contains(touch.Last));
            if (choice != mine.Choice && choice >= 0 && _settings.Haptics)
                _platform.Haptic();
            mine.Choice = choice;
        }
        else
        {
            var along = Along(r, touch.Last);
            if (!mine.IsScrolling && Math.Abs(along - Along(r, touch.Start)) > SlideOff)
                (mine.IsScrolling, mine.Along, _litApp) = (true, along, -1);
            if (!mine.IsScrolling)
                return;
            var by = mine.Along - along;
            _appsSpeed = _appsSpeed * 0.6 + by / Math.Max(1, now - mine.MovedAt) * 0.4;
            (mine.Along, mine.MovedAt) = (along, now);
            _appsOffset = Math.Clamp(_appsOffset + by, 0, MostOffset(r));
        }
        Wake();
        InvalidateVisual();
    }

    private void HoldApps(Touch touch, long now)
    {
        if (_appTouch is not { IsScrolling: false, Listed: null, Index: >= 0 } mine || mine.Touch != touch || now - touch.Began < HoldMs || mine.Index >= AppCount)
            return;
        mine.Listed = _apps!.Open[mine.Index];
        touch.PoppedAt = now;
        if (_settings.Haptics)
            _platform.Haptic();
        SlideApps(touch, now);
    }

    private void ReleaseApps(Touch touch, bool isMeant, bool isOver, long now)
    {
        if (_appTouch is not { } mine || mine.Touch != touch)
            return;
        _appTouch = null;
        if (mine.IsScrolling)
        {
            if (!isMeant || now - mine.MovedAt > 60)
                _appsSpeed = 0;
            return;
        }
        _appsSpeed = 0;
        if (!isMeant)
            return;
        if (mine.Listed is { } listed)
        {
            if (mine.Choice >= 0)
                SwitchTo(listed.Windows[mine.Choice].Id);
        }
        else if (isOver && mine.Index >= 0 && mine.Index < AppCount)
        {
            var app = _apps!.Open[mine.Index];
            var at = app.Windows.ToList().FindIndex(w => w.Id == _apps.Active);
            if (at < 0)
                SwitchTo(app.Latest);
            else
                SwitchTo(app.Windows[(at + 1) % app.Windows.Count].Id);
        }
    }

    private void SwitchTo(uint window)
    {
        _send(new Message.ShowWindow(window));
        // Until the PC says. The one in front already it minimizes, unless that one won't, and then says which is in front now.
        _apps = _apps! with { Active = window };
        InvalidateVisual();
    }

    private bool MoveApps(double passed)
    {
        var isPopping = _appTouch is { Listed: not null } mine && Now - mine.Touch.PoppedAt < BubbleMs + 40;
        if (_appTouch is not null || Math.Abs(_appsSpeed) < AppsStill || _elements.Find(e => e.Place.Part == Part.Apps) is not { } row)
            return isPopping;
        var before = _appsOffset;
        _appsOffset = Math.Clamp(_appsOffset + _appsSpeed * passed, 0, MostOffset(row.Place.Bounds));
        _appsSpeed = _appsOffset == before && passed > 0 ? 0 : _appsSpeed * Math.Exp(-passed / AppsDecayMs);
        return true;
    }

    private void DrawApps(DrawingContext context, Rect r, double heat)
    {
        Fill(context, See(_palette.Pad, 0.6), r, 12);
        var problem = !_status.IsConnected ? "Connect to a PC to see its apps" : !_status.HasApps ? "Update Temoto on the PC to see its apps"
            : _apps is null ? "" : !_apps.IsAllowed ? "Turned off in Temoto on the PC" : AppCount == 0 ? "Nothing is open" : null;
        if (problem is not null)
        {
            using (context.PushTransform(Matrix.CreateRotation(IsLying(r) ? 0 : -Math.PI / 2) * Matrix.CreateTranslation(r.Center.X, r.Center.Y)))
                Write(context, problem, default, 13, _palette.Muted, Length(r) - 12);
            return;
        }
        using var clip = context.PushClip(new RoundedRect(r, 12));
        using var smooth = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality });
        for (var i = 0; i < AppCount; i++)
        {
            var cell = AppCellAt(r, i);
            if (!cell.Intersects(r))
                continue;
            var app = _apps!.Open[i];
            var isActive = app.Windows.Any(w => w.Id == _apps.Active);
            var isListed = _appTouch?.Listed?.Id == app.Id;
            if (isActive || isListed || (i == _litApp && heat > 0))
                Fill(context, Palette.Mix(WithAlpha(_palette.Key, isActive ? 1 : 0), _palette.Accent, isListed ? 0.6 : i == _litApp ? heat * 0.6 : 0), cell.Deflate(2), 10);
            var icon = new Rect(cell.Center.X - AppIconSize / 2, cell.Center.Y - AppIconSize / 2, AppIconSize, AppIconSize).Translate(IsLying(r) ? new Vector(0, -2) : new Vector(2, 0));
            if (_appIcons.TryGetValue(app.Id, out var image))
            {
                context.DrawImage(image, icon);
            }
            else
            {
                Fill(context, _palette.SpecialKey, icon, 8);
                Write(context, app.Name.Length > 0 ? app.Name[..1].ToUpperInvariant() : "?", icon.Center, 17, _palette.Text, AppIconSize);
            }
            // Under each a mark, longer for the one in front, two for more than one window.
            var color = isActive ? _palette.Accent : WithAlpha(_palette.Muted, 0.7);
            double[] marks = app.Windows.Count > 1 ? [isActive ? 12 : 5, 5] : [isActive ? 16 : 5];
            var at = -(marks.Sum() + (marks.Length - 1) * 3) / 2;
            foreach (var mark in marks)
            {
                Fill(context, color, IsLying(r) ? new Rect(cell.Center.X + at, cell.Bottom - 6, mark, 3) : new Rect(cell.X + 3, cell.Center.Y + at, 3, mark), 1.5);
                at += mark + 3;
            }
        }
    }

    /// <summary>Where the listed windows go: over the row, or beside it if it's upright, clear of the finger if there's room.</summary>
    private Rect[] AppRows(AppTouch mine)
    {
        var r = mine.Touch.On.Place.Bounds;
        var cell = AppCellAt(r, mine.Index);
        const double edge = 8, gap = 12;
        var room = Canvas.Height - 2 * edge;
        if (IsLying(r))
            room = Math.Max(r.Y - gap, Canvas.Height - r.Bottom - gap) - edge;
        var height = Math.Clamp(room / mine.Listed!.Windows.Count, LeastRowHeight, RowHeight);
        var count = Math.Max(1, Math.Min(mine.Listed.Windows.Count, (int)(room / height)));
        var (width, total) = (Math.Min(ListWidth, Canvas.Width - 2 * edge - (IsLying(r) ? 0 : r.Width + gap)), height * count);
        double x, y;
        if (IsLying(r))
        {
            x = cell.Center.X - width / 2;
            y = r.Y - gap - total >= edge ? r.Y - gap - total : r.Bottom + gap;
        }
        else
        {
            x = r.Center.X > Canvas.Width / 2 ? r.X - gap - width : r.Right + gap;
            y = cell.Center.Y - total / 2;
        }
        x = Math.Clamp(x, edge, Math.Max(edge, Canvas.Width - width - edge));
        y = Math.Clamp(y, edge, Math.Max(edge, Canvas.Height - total - edge));
        return [.. Enumerable.Range(0, count).Select(i => new Rect(x, y + i * height, width, height))];
    }

    private void DrawAppList(DrawingContext context)
    {
        if (_appTouch is not { Listed: { } app } mine)
            return;
        var rows = AppRows(mine);
        using var pop = Pop(context, mine.Touch, AppCellAt(mine.Touch.On.Place.Bounds, mine.Index).Center);
        Bubble(context, rows.Aggregate((a, b) => a.Union(b)).Inflate(5));
        for (var i = 0; i < rows.Length; i++)
        {
            var isChosen = i == mine.Choice;
            if (isChosen)
                Fill(context, _palette.Accent, rows[i], 8);
            if (app.Windows[i].Id == _apps?.Active)
                Fill(context, isChosen ? _palette.OnAccent : _palette.Accent, new Rect(rows[i].X + 6, rows[i].Center.Y - 8, 3, 16), 1.5);
            var title = app.Windows[i].Title is { Length: > 0 } said ? said : app.Name;
            var text = Text(title, 14, isChosen ? _palette.OnAccent : _palette.Text, rows[i].Width - 30);
            context.DrawText(text, new Point(rows[i].X + 17, rows[i].Center.Y - text.Height / 2));
        }
    }
}
