using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;

namespace Temoto.Host;

public sealed record PhoneRow(string Fingerprint, string Name, string Detail);

public sealed partial class MainViewModel : ObservableObject
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "Temoto";

    private readonly HostSettings _settings;
    private readonly HostServer _server;

    private readonly string _logPath;

    public MainViewModel(HostSettings settings, HostServer server, string logPath, string? problem)
    {
        (_settings, _server, _logPath, Problem) = (settings, server, logPath, problem);
        settings.Changed += () => Dispatcher.UIThread.Post(Refresh);
        server.ConnectedChanged += () => Dispatcher.UIThread.Post(Refresh);
        Refresh();
    }

    public string? Problem { get; }
    public string PcName { get; } = System.Net.Dns.GetHostName(); // whole, where MachineName stops at 15 letters
    public ObservableCollection<PhoneRow> Phones { get; } = [];
    public bool HasNoPhones => Phones.Count == 0;

    /// <summary>What to enter on the phone if it doesn't find the PC by itself.</summary>
    [ObservableProperty]
    public partial string Addresses { get; private set; } = "";

    public bool AllowNewPhones
    {
        get => _settings.AllowNewPhones;
        set => _settings.AllowNewPhones = value;
    }

    public bool AllowView
    {
        get => _settings.AllowView;
        set => _settings.AllowView = value;
    }

    public bool AllowApps
    {
        get => _settings.AllowApps;
        set => _settings.AllowApps = value;
    }

    public bool AllowClips
    {
        get => _settings.AllowClips;
        set => _settings.AllowClips = value;
    }

    public bool StartWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunName) is not null;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value)
                key.SetValue(RunName, $"\"{Environment.ProcessPath}\" --hidden");
            else
                key.DeleteValue(RunName, throwOnMissingValue: false);
            OnPropertyChanged();
        }
    }

    public bool IsNotAdministrator { get; } = !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public void Refresh()
    {
        Addresses = string.Join("   ", LocalAddresses());
        var connected = _server.ConnectedFingerprints;
        Phones.Clear();
        foreach (var phone in _settings.Phones)
            Phones.Add(new(phone.Fingerprint, phone.Name, connected.Contains(phone.Fingerprint) ? "Connected" : $"Paired {phone.PairedAt:yyyy-MM-dd}"));
        OnPropertyChanged(nameof(HasNoPhones));
    }

    [RelayCommand]
    private void Remove(PhoneRow phone)
    {
        _settings.Remove(phone.Fingerprint);
        _server.Disconnect(phone.Fingerprint);
    }

    [RelayCommand]
    private void OpenLog()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_logPath) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception)
        {
            // Gone, or nothing opens it.
        }
    }

    [RelayCommand]
    private void RestartAsAdministrator()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--restarted", "--data", Program.DataFolder]) { UseShellExecute = true, Verb = "runas" });
        }
        catch (Win32Exception)
        {
            return; // said no to Windows' question
        }
        (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }

    // Those with a way out, so not the virtual networks of emulators and VMs.
    private static IEnumerable<string> LocalAddresses() =>
        from network in NetworkInterface.GetAllNetworkInterfaces()
        where network.OperationalStatus == OperationalStatus.Up && network.NetworkInterfaceType != NetworkInterfaceType.Loopback
        let ip = network.GetIPProperties()
        where ip.GatewayAddresses.Count > 0
        from address in ip.UnicastAddresses
        where address.Address.AddressFamily == AddressFamily.InterNetwork
        select address.Address.ToString();
}
