using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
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
    public static readonly IValueConverter HasBackdrop = new FuncValueConverter<BackdropKind, bool>(kind => kind != BackdropKind.None);
    public static readonly IValueConverter IsPage = new FuncValueConverter<SettingsPage, SettingsPage, bool>((page, wanted) => page == wanted);
}
