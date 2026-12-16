namespace ED.Assistant.Application.Path;

public static class PlatformPathResolverFactory
{
    public static IPlatformPathResolver Create()
    {
        if (OperatingSystem.IsWindows())
            return new WindowsPathResolver();

        return OperatingSystem.IsLinux()
            ? new LinuxPathResolver()
            : throw new PlatformNotSupportedException("Unsupported OS");
    }
}