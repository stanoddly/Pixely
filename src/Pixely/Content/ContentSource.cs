using System.Diagnostics.CodeAnalysis;

namespace Pixely.Content;

public abstract class ContentFile
{
    public abstract string Path { get; }
    public abstract Stream Open();

    // Tells a file's kind before the file is loaded, so it must not cost as much as loading it.
    internal virtual bool StartsWith(ReadOnlySpan<byte> bytes)
    {
        using Stream stream = Open();
        return StartsWith(stream, bytes);
    }

    private protected static bool StartsWith(Stream stream, ReadOnlySpan<byte> bytes)
    {
        Span<byte> start = stackalloc byte[bytes.Length];
        int length = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        return start[..length].SequenceEqual(bytes);
    }
}

public abstract class ContentSource : IDisposable
{
    public abstract bool TryGetFiles(ReadOnlySpan<char> path, out ReadOnlySpan<ContentFile> result);
    public abstract bool TryGetDirectories(ReadOnlySpan<char> path, out ReadOnlySpan<string> result);
    public abstract bool TryGetFile(ReadOnlySpan<char> path, [NotNullWhen(true)] out ContentFile? file);

    public ReadOnlySpan<ContentFile> GetFiles(ReadOnlySpan<char> path)
    {
        if (TryGetFiles(path, out ReadOnlySpan<ContentFile> files))
        {
            return files;
        }

        throw new DirectoryNotFoundException(path.ToString());
    }

    public ReadOnlySpan<string> GetDirectories(ReadOnlySpan<char> path)
    {
        if (TryGetDirectories(path, out ReadOnlySpan<string> directories))
        {
            return directories;
        }

        throw new DirectoryNotFoundException(path.ToString());
    }

    public ContentFile GetFile(ReadOnlySpan<char> path)
    {
        if (TryGetFile(path, out ContentFile? contentFile))
        {
            return contentFile;
        }

        throw new FileNotFoundException(path.ToString());
    }

    public Stream OpenStream(ReadOnlySpan<char> path)
    {
        return GetFile(path).Open();
    }

    // TODO: dispose pattern https://learn.microsoft.com/en-us/dotnet/standard/design-guidelines/dispose-pattern
    public virtual void Dispose()
    {
    }
}
