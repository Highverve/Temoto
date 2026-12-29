using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Temoto.Client.Theme;

namespace Temoto.Client;

public sealed partial class SettingsView : UserControl
{
    private static readonly TimeSpan SlideTime = TimeSpan.FromMilliseconds(220);
    private readonly PanScroll _scroll;
    private MainViewModel? _model;

    public SettingsView()
    {
        InitializeComponent();
        _scroll = new PanScroll(Page);
        foreach (var list in new[] { ProfileList, ShortcutList })
        {
            list.AddHandler(PointerPressedEvent, GripPressed);
            list.AddHandler(PointerMovedEvent, GripMoved);
            list.AddHandler(PointerReleasedEvent, (_, e) => DropRow(e.Pointer, isMeant: true));
            list.AddHandler(PointerCaptureLostEvent, (_, e) => DropRow(e.Pointer, isMeant: false));
        }
    }

    /// <summary>Puts the caret in the box for typing, which brings up the keyboard.</summary>
    public void FocusEntry()
    {
        if (_model is not { IsTyping: true } || EntryBox.IsFocused)
            return;
        TextInputOptions.SetContentType(EntryBox, _model.IsEntryNumeric ? TextInputContentType.Number : TextInputContentType.Normal);
        TextInputOptions.SetReturnKeyType(EntryBox, _model.IsEntryLong ? TextInputReturnKeyType.Return : TextInputReturnKeyType.Done);
        TextInputOptions.SetMultiline(EntryBox, _model.IsEntryLong);
        TextInputOptions.SetAutoCapitalization(EntryBox, true);
        EntryBox.Focus();
        if (_model.IsEntryLong)
            EntryBox.CaretIndex = EntryBox.Text?.Length ?? 0;
        else
            EntryBox.SelectAll();
    }

    private void OnEntryKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _model?.IsEntryLong == true || _model?.SaveEntryCommand.CanExecute(null) != true)
            return;
        e.Handled = true;
        _model.SaveEntryCommand.Execute(null);
    }

    // ---- Dragging a layout or a shortcut to another place in its list ----

    private sealed record DraggedRow(ItemsControl List, IPointer Pointer, int From, double StartY, List<Control> Rows)
    {
        public int To { get; set; } = From;
    }

    private DraggedRow? _dragged;

    private void GripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_dragged is not null || (e.Source as Visual)?.GetSelfAndVisualAncestors().Any(v => v is Control { Tag: "grip" }) != true)
            return;
        var list = (ItemsControl)sender!;
        var rows = Enumerable.Range(0, list.ItemCount).Select(list.ContainerFromIndex).OfType<Control>().ToList();
        var y = e.GetPosition(list).Y;
        var from = rows.FindIndex(r => y >= r.Bounds.Top && y < r.Bounds.Bottom);
        if (from < 0)
            return;
        _dragged = new DraggedRow(list, e.Pointer, from, y, rows);
        e.Pointer.Capture(list);
        e.Handled = true;
        rows[from].ZIndex = 1;
        foreach (var row in rows.Where((_, i) => i != from))
            row.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(140), Easing = new CubicEaseOut() }];
    }

    private void GripMoved(object? sender, PointerEventArgs e)
    {
        if (_dragged is not { } drag || drag.Pointer != e.Pointer)
            return;
        var rows = drag.Rows;
        var own = rows[drag.From].Bounds;
        var by = Math.Clamp(e.GetPosition(drag.List).Y - drag.StartY, rows[0].Bounds.Top - own.Top, rows[^1].Bounds.Bottom - own.Bottom);
        rows[drag.From].RenderTransform = Shifted(by);
        // Halfway over another, that one makes way.
        var middle = own.Center.Y + by;
        drag.To = rows.Where((r, i) => i < drag.From ? r.Bounds.Center.Y + own.Height / 2 < middle : i > drag.From && r.Bounds.Center.Y - own.Height / 2 < middle).Count();
        for (var i = 0; i < rows.Count; i++)
        {
            if (i != drag.From)
                rows[i].RenderTransform = Shifted(i > drag.From && i <= drag.To ? -own.Height : i < drag.From && i >= drag.To ? own.Height : 0);
        }
        e.Handled = true;

        static TransformOperations Shifted(double y) => TransformOperations.Parse(FormattableString.Invariant($"translateY({y:0.#}px)"));
    }

    private void DropRow(IPointer pointer, bool isMeant)
    {
        if (_dragged is not { } drag || drag.Pointer != pointer)
            return;
        _dragged = null;
        pointer.Capture(null);
        foreach (var row in drag.Rows)
            (row.Transitions, row.RenderTransform, row.ZIndex) = (null, null, 0);
        if (!isMeant)
            return;
        if (drag.List == ProfileList)
            _model?.MoveProfile(drag.From, drag.To);
        else if (drag.From != drag.To)
            _model?.MoveShortcut(drag.From, drag.To);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
            _model.PropertyChanged -= OnModelChanged;
        _model = DataContext as MainViewModel;
        if (_model is not null)
            _model.PropertyChanged += OnModelChanged;
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsTyping))
            _scroll.Reset();
        if (e.PropertyName != nameof(MainViewModel.Page))
            return;
        _scroll.Reset();
        // In from the right going deeper, from the left coming back.
        Sheet.Transitions = null;
        Sheet.Opacity = 0;
        Sheet.RenderTransform = TransformOperations.Parse($"translateX({(_model!.IsHome ? -28 : 28)}px)");
        Dispatcher.UIThread.Post(() =>
        {
            Sheet.Transitions =
            [
                new DoubleTransition { Property = OpacityProperty, Duration = SlideTime },
                new TransformOperationsTransition { Property = RenderTransformProperty, Duration = SlideTime, Easing = new CubicEaseOut() },
            ];
            Sheet.Opacity = 1;
            Sheet.RenderTransform = TransformOperations.Parse("translateX(0px)");
        }, DispatcherPriority.Background);
    }
}

public static class Converters
{
    public static readonly IValueConverter ConnectOrPair = new FuncValueConverter<bool, string>(isKnown => isKnown ? "Connect" : "Pair");
    public static readonly IValueConverter ResetSide = new FuncValueConverter<int, string>(side => side == 1 ? "Reset landscape" : "Reset portrait");
    public static readonly IValueConverter HasBackdrop = new FuncValueConverter<BackdropKind, bool>(kind => kind != BackdropKind.None);
    public static readonly IValueConverter IsPage = new FuncValueConverter<SettingsPage, SettingsPage, bool>((page, wanted) => page == wanted);
}
