using ED.Assistant.Application.Dialog;

namespace ED.Assistant.Tests.Presentation;

/// <summary>The picked folder as a plain path, whatever form the Linux portal answered in.</summary>
public sealed class FolderPickerServiceTests : IDisposable
{
    // Like the journal folder in a Proton prefix: spaces in the path
    private readonly string _folder = Directory.CreateTempSubdirectory("ed-assistant-picker-").FullName;
    private readonly string _journals;

    public FolderPickerServiceTests()
    {
        _journals = Path.Combine(_folder, "Saved Games", "Elite Dangerous");
        Directory.CreateDirectory(_journals);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void PlainPath_IsKept() => Assert.Equal(_journals, FolderPickerService.ToLocalFolder(_journals));

    [Fact]
    public void EscapedPath_IsUnescaped()
        => Assert.Equal(_journals, FolderPickerService.ToLocalFolder(_journals.Replace(" ", "%20")));

    [Fact]
    public void FileUri_IsTheFolderItNames()
        => Assert.Equal(_journals, FolderPickerService.ToLocalFolder(new Uri(_journals).AbsoluteUri));

    [Fact]
    public void FolderNamedWithAPercent_IsKept()
    {
        var folder = Path.Combine(_folder, "100%20done");
        Directory.CreateDirectory(folder);

        Assert.Equal(folder, FolderPickerService.ToLocalFolder(folder));
    }

    [Fact]
    public void MissingFolder_IsReturnedAsGiven()
    {
        var missing = Path.Combine(_folder, "gone%20away");

        Assert.Equal(missing, FolderPickerService.ToLocalFolder(missing));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NoPath_IsReturnedAsGiven(string? path) => Assert.Equal(path, FolderPickerService.ToLocalFolder(path));
}
