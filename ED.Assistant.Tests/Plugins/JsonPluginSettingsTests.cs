using ED.Assistant.Application.Plugins;

namespace ED.Assistant.Tests.Plugins;

public sealed class JsonPluginSettingsTests : IDisposable
{
    public sealed record TestSettings
    {
        public string Name { get; init; } = "default";
        public int Count { get; init; }
    }

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-settings-");

    private string FilePath => Path.Combine(_folder.FullName, "settings.json");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void Current_WithoutFile_ReturnsDefaults()
    {
        var settings = new JsonPluginSettings<TestSettings>(FilePath);

        Assert.Equal(new TestSettings(), settings.Current);
        Assert.Same(settings.Current, settings.Current);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    public void Current_WithUnreadableFile_ReturnsDefaults(string content)
    {
        File.WriteAllText(FilePath, content);

        var settings = new JsonPluginSettings<TestSettings>(FilePath);

        Assert.Equal(new TestSettings(), settings.Current);
    }

    [Fact]
    public async Task SaveAsync_PersistsAndUpdatesCurrent()
    {
        var settings = new JsonPluginSettings<TestSettings>(FilePath);
        var value = new TestSettings { Name = "saved", Count = 3 };

        await settings.SaveAsync(value);

        Assert.Same(value, settings.Current);
        Assert.False(File.Exists(FilePath + ".tmp"));

        // A fresh instance reads what was written
        var reloaded = new JsonPluginSettings<TestSettings>(FilePath);
        Assert.Equal(value, reloaded.Current);
    }

    [Fact]
    public async Task SaveAsync_OverwritesPreviousValue()
    {
        var settings = new JsonPluginSettings<TestSettings>(FilePath);

        await settings.SaveAsync(new TestSettings { Count = 1 });
        await settings.SaveAsync(new TestSettings { Count = 2 });

        Assert.Equal(2, new JsonPluginSettings<TestSettings>(FilePath).Current.Count);
    }

    [Fact]
    public async Task SaveAsync_RejectsNull()
    {
        var settings = new JsonPluginSettings<TestSettings>(FilePath);

        await Assert.ThrowsAsync<ArgumentNullException>(() => settings.SaveAsync(null!));
    }

    [Fact]
    public async Task SaveAsync_RaisesChanged_EvenIfAHandlerThrows()
    {
        var settings = new JsonPluginSettings<TestSettings>(FilePath);
        var received = new List<TestSettings>();
        settings.Changed += (_, _) => throw new InvalidOperationException("subscriber bug");
        settings.Changed += (_, v) => received.Add(v);

        var value = new TestSettings { Name = "x" };
        await settings.SaveAsync(value);

        Assert.Same(value, Assert.Single(received));
        Assert.Same(value, settings.Current);
    }

    [Fact]
    public async Task SaveAsync_ConcurrentSaves_LeaveAValidFile()
    {
        var settings = new JsonPluginSettings<TestSettings>(FilePath);

        await Task.WhenAll(Enumerable.Range(1, 20)
            .Select(i => Task.Run(() => settings.SaveAsync(new TestSettings { Count = i }))));

        var persisted = new JsonPluginSettings<TestSettings>(FilePath).Current;
        Assert.InRange(persisted.Count, 1, 20);
        Assert.Equal(persisted, settings.Current);
    }
}
