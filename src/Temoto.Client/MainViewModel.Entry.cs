using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Temoto.Client.Settings;
using Temoto.Protocol;

namespace Temoto.Client;

// Typing something into the settings: a page of its own, as the window turns for Android's keyboard while it's there.
public sealed partial class MainViewModel
{
    /// <param name="Finish">What to do with the text.</param>
    /// <param name="IsLong">It may have several lines.</param>
    private sealed record Entry(string Title, string Note, string Button, int Longest, Func<string, bool> IsGood, Action<string> Finish, bool IsLong = false);

    private Entry? _entry;

    public bool IsTyping => _entry is not null;
    public bool IsBrowsing => !IsTyping;
    public string? EntryNote => _entry?.Note;
    public string? EntryButton => _entry?.Button;
    public int EntryLongest => _entry?.Longest ?? 0;
    public bool IsEntryLong => _entry?.IsLong == true;
    public bool IsEntryNumeric => _entry?.Longest == AddressLength;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveEntryCommand))]
    public partial string? EntryText { get; set; } = "";

    private const int AddressLength = 15;

    private void Ask(Entry? entry, string text = "")
    {
        if (entry is null && _entry is null)
            return;
        _entry = entry;
        foreach (var name in new[] { nameof(EntryNote), nameof(EntryButton), nameof(EntryLongest), nameof(IsEntryNumeric), nameof(IsEntryLong), nameof(PageTitle) })
            OnPropertyChanged(name);
        EntryText = text;
        OnPropertyChanged(nameof(IsBrowsing));
        OnPropertyChanged(nameof(IsTyping)); // last: this shows the keyboard
        SaveEntryCommand.NotifyCanExecuteChanged();
    }

    private bool IsEntryGood => _entry?.IsGood(EntryText ?? "") == true;

    [RelayCommand(CanExecute = nameof(IsEntryGood))]
    private void SaveEntry()
    {
        var (entry, text) = (_entry!, EntryText ?? "");
        Ask(null);
        entry.Finish(text);
    }

    [RelayCommand]
    private void CancelEntry() => Ask(null);

    [RelayCommand]
    private void EnterAddress() => Ask(new("Enter the PC's address", "The PC shows it in the Temoto window.", "Connect", AddressLength,
        text => text.Trim().Split('.') is { Length: 4 } parts && parts.All(p => byte.TryParse(p, out _)),
        text =>
        {
            _closeOnceConnected = true;
            _link.Pair(text.Trim(), Discovery.TcpPort, null);
        }));

    private void AskName(string title, string button, string name, Action<string> finish) =>
        Ask(new(title, "", button, ClientSettings.LongestName, text => text.Trim().Length > 0, finish), name);
}
