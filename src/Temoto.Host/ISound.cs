using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>The volume of what Windows plays on, and its microphone. Used from one thread at a time.</summary>
public interface ISound
{
    Message.Sound Read();
    void SetVolume(int percent);
    void SetMuted(bool isMicrophone, bool muted);
}
