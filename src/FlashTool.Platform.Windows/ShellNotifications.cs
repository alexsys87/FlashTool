using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FlashTool.Platform.Windows;

/// <summary>Tells Explorer about changes it would otherwise notice only after a restart.</summary>
[SupportedOSPlatform("windows")]
public static partial class ShellNotifications
{
    private const int ShcneAssocChanged = 0x08000000;

    /// <summary>File associations or context menu verbs changed: open Explorer windows pick them up at once.</summary>
    public static void AssociationsChanged() => SHChangeNotify(ShcneAssocChanged, 0, 0, 0);

    [LibraryImport("shell32.dll")]
    private static partial void SHChangeNotify(int eventId, uint flags, nint item1, nint item2);
}
