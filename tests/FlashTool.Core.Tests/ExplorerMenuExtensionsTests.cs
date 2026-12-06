using FlashTool.Core.Containers;
using FlashTool.Core.Shell;

namespace FlashTool.Core.Tests;

public class ExplorerMenuExtensionsTests
{
    [Fact]
    public void DefaultsCoverEveryContainerFormat()
    {
        foreach (var extension in ContainerRegistry.Default.Handlers.SelectMany(h => h.Extensions))
        {
            Assert.Contains(extension, ExplorerMenuExtensions.Defaults);
        }
    }

    [Fact]
    public void DefaultTextParsesBackToDefaults()
    {
        Assert.True(ExplorerMenuExtensions.TryParse(ExplorerMenuExtensions.DefaultText, out var list, out _));
        Assert.Equal(ExplorerMenuExtensions.Defaults, list);
    }

    [Fact]
    public void ParsesMixedSeparatorsAndPrefixes()
    {
        Assert.True(ExplorerMenuExtensions.TryParse(" IMG, .iso;*.xz  zst\r\nimg ", out var list, out var invalid));
        Assert.Null(invalid);
        Assert.Equal([".img", ".iso", ".xz", ".zst"], list);
        Assert.Equal("img, iso, xz, zst", ExplorerMenuExtensions.Format(list));
    }

    [Theory]
    [InlineData("img, ra*w", "ra*w")]
    [InlineData("img, .", ".")]
    [InlineData("img/xz", "img/xz")]
    [InlineData("образ", "образ")]
    public void RejectsWhatIsNotAnExtension(string text, string expectedInvalid)
    {
        Assert.False(ExplorerMenuExtensions.TryParse(text, out var list, out var invalid));
        Assert.Empty(list);
        Assert.Equal(expectedInvalid, invalid);
    }

    [Fact]
    public void RejectsTooLongExtension()
    {
        var name = new string('a', ExplorerMenuExtensions.MaxLength + 1);
        Assert.False(ExplorerMenuExtensions.TryParse(name, out _, out var invalid));
        Assert.Equal(name, invalid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ; ")]
    public void EmptyListIsNotValid(string? text)
    {
        Assert.False(ExplorerMenuExtensions.TryParse(text, out var list, out var invalid));
        Assert.Empty(list);
        Assert.Null(invalid);
    }
}
