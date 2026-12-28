using Temoto.Protocol;

namespace Temoto.Host;

/// <summary>The apps with windows open, as on the taskbar. Used from one thread at a time.</summary>
public interface IOpenApps
{
    /// <summary>What's open now, in the order it came; an app keeps its number for as long as this object lives.</summary>
    Message.Apps List();
    /// <summary>An app's icon, a PNG; empty if there's none.</summary>
    byte[] Icon(ushort app);
    /// <summary>Brings a window to the front, or if it is there already, minimizes it; if it's one that was listed.</summary>
    void Show(uint window);
}
