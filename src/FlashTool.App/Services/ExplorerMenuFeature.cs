using FlashTool.Core.Shell;

namespace FlashTool.App.Services;

/// <summary>
/// The "Open with FlashTool" Explorer context menu item as the settings see it. Whether it is on is not stored in the
/// settings: the registry is the only record of it, as the installer can add or remove it too. The settings keep the
/// extension list typed last, so that turning the item off and on again does not lose it.
/// </summary>
public sealed class ExplorerMenuFeature
{
    private readonly SettingsService _settings;
    private readonly ExplorerMenu? _menu = ExplorerMenu.ForThisProcess();

    public ExplorerMenuFeature(SettingsService settings) => _settings = settings;

    /// <summary>The program runs as FlashTool.exe and can add itself to the Explorer context menu.</summary>
    public bool IsAvailable => _menu is not null;

    /// <summary>The extension list of the settings, as typed ("img, iso, xz").</summary>
    public string ExtensionsText
    {
        get => string.IsNullOrWhiteSpace(_settings.Settings.ExplorerMenuExtensions)
            ? ExplorerMenuExtensions.DefaultText
            : _settings.Settings.ExplorerMenuExtensions;
        set
        {
            _settings.Settings.ExplorerMenuExtensions = value;
            _settings.Save();
        }
    }

    /// <summary>Extensions the item is registered for now; empty when it is off or the registry cannot be read.</summary>
    public IReadOnlyList<string> Registered()
    {
        try
        {
            return _menu?.Registered() ?? [];
        }
        catch (Exception ex) when (ExplorerMenu.IsRegistryError(ex))
        {
            return [];
        }
    }

    /// <summary>Adds or updates the item; throws what the registry throws.</summary>
    public void Register(IReadOnlyList<string> extensions)
    {
        if (_menu is null)
        {
            throw new InvalidOperationException("The Explorer menu is not available for this process.");
        }

        _menu.Register(extensions);
        ExtensionsText = ExplorerMenuExtensions.Format(extensions);
    }

    /// <summary>Removes the item; throws what the registry throws.</summary>
    public void Unregister() => _menu?.Unregister();

    /// <summary>
    /// At startup: points an item whose program was moved at this copy and puts its title in the language of the program.
    /// Failures leave it as it was.
    /// </summary>
    public void Repair()
    {
        try
        {
            _menu?.Repair();
        }
        catch (Exception ex) when (ExplorerMenu.IsRegistryError(ex))
        {
            // The item keeps its old target; the settings page can write it again.
        }
    }

    /// <summary>After a language change: writes the item again, so that its title is in the new language.</summary>
    public void RefreshTitle()
    {
        var registered = Registered();
        if (registered.Count == 0 || _menu is null)
        {
            return;
        }

        try
        {
            _menu.Register(registered);
        }
        catch (Exception ex) when (ExplorerMenu.IsRegistryError(ex))
        {
            // The item keeps its old title.
        }
    }
}
