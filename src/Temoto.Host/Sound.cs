using System.Runtime.InteropServices;
using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>
/// Windows' volume (Core Audio). The device is looked up each time, as plugging in headphones changes it, and anything
/// that fails counts as there being none: it may be unplugged in between.
/// </summary>
public sealed class Sound : ISound
{
    private const int Speakers = 0, Microphones = 1, ForAnything = 0, ForCalls = 2, AnyContext = 23;

    private readonly IDevices? _devices;
    private static Guid _none;

    public Sound()
    {
        try
        {
            _devices = (IDevices)new Devices();
        }
        catch (COMException)
        {
            // No audio service.
        }
    }

    public Message.Sound Read()
    {
        byte? percent = null;
        var muted = false;
        Use(Speakers, ForAnything, device =>
        {
            if (device.GetVolume(out var volume) != 0 || device.GetMuted(out muted) != 0)
                return;
            percent = (byte)Math.Clamp((int)Math.Round(volume * 100), 0, 100);
        });
        var microphone = Microphone.None;
        Use(Microphones, ForCalls, device =>
        {
            if (device.GetMuted(out var isMuted) == 0)
                microphone = isMuted ? Microphone.Muted : Microphone.On;
        });
        return new(percent, muted, microphone);
    }

    public void SetVolume(int percent) => Use(Speakers, ForAnything, device =>
    {
        device.SetVolume(Math.Clamp(percent, 0, 100) / 100f, ref _none);
        if (percent > 0)
            device.SetMuted(false, ref _none); // as Windows' own slider does
    });

    public void SetMuted(bool isMicrophone, bool muted)
    {
        void Mute(IVolume device) => device.SetMuted(muted, ref _none);
        Use(isMicrophone ? Microphones : Speakers, ForAnything, Mute);
        if (isMicrophone)
            Use(Microphones, ForCalls, Mute); // which may be another one
    }

    private void Use(int kind, int purpose, Action<IVolume> use)
    {
        IDevice? device = null;
        object? volume = null;
        try
        {
            var id = typeof(IVolume).GUID;
            if (_devices?.GetDefault(kind, purpose, out device) == 0 && device!.Activate(ref id, AnyContext, 0, out volume) == 0)
                use((IVolume)volume!);
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
        }
        finally
        {
            if (volume is not null)
                Marshal.ReleaseComObject(volume);
            if (device is not null)
                Marshal.ReleaseComObject(device);
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class Devices;

    // Each has the methods before those used here, as COM goes by their order.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevices
    {
        void EnumAudioEndpoints();
        [PreserveSig] int GetDefault(int kind, int purpose, out IDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid id, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object? made);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVolume
    {
        void RegisterControlChangeNotify();
        void UnregisterControlChangeNotify();
        void GetChannelCount();
        void SetMasterVolumeLevel();
        [PreserveSig] int SetVolume(float volume, ref Guid cause);
        void GetMasterVolumeLevel();
        [PreserveSig] int GetVolume(out float volume);
        void SetChannelVolumeLevel();
        void SetChannelVolumeLevelScalar();
        void GetChannelVolumeLevel();
        void GetChannelVolumeLevelScalar();
        [PreserveSig] int SetMuted([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid cause);
        [PreserveSig] int GetMuted([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}
