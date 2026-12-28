using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Temoto.Host;

public sealed partial class PairWindow : Window
{
    private readonly TaskCompletionSource<bool> _answer = new();

    public PairWindow() => InitializeComponent();

    public PairWindow(string phone, string digits) : this()
    {
        Question.Text = $"“{phone}” wants to control this PC.";
        Digits.Text = digits;
        Closed += (_, _) => _answer.TrySetResult(false);
    }

    public async Task<bool> AskAsync(CancellationToken cancel)
    {
        Show();
        await using var left = cancel.Register(() => Dispatcher.UIThread.Post(Close));
        return await _answer.Task;
    }

    private void OnAccept(object? sender, RoutedEventArgs e)
    {
        _answer.TrySetResult(true);
        Close();
    }

    private void OnDeny(object? sender, RoutedEventArgs e) => Close();
}
