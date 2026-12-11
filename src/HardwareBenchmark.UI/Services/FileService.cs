using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace HardwareBenchmark.UI.Services;

/// <summary>File and folder pickers of the platform (desktop dialogs, Android Storage Access Framework, iOS document picker).</summary>
public sealed class FileService
{
    private TopLevel? _topLevel;

    public static FilePickerFileType JsonType { get; } = new("JSON") { Patterns = ["*.json"], MimeTypes = ["application/json"], AppleUniformTypeIdentifiers = ["public.json"] };

    /// <summary>Called by the application once the main view is attached to its window or activity.</summary>
    public void Attach(TopLevel topLevel) => _topLevel = topLevel;

    public bool CanSave => _topLevel?.StorageProvider.CanSave == true;

    public bool CanOpen => _topLevel?.StorageProvider.CanOpen == true;

    public bool CanPickFolder => _topLevel?.StorageProvider.CanPickFolder == true;

    /// <summary>Asks where to save and writes the file. Returns the saved name or path, or null when the user cancelled.</summary>
    public async Task<string?> SaveAsync(string title, string suggestedName, FilePickerFileType type, string extension, Func<Stream, Task> write)
    {
        var provider = _topLevel?.StorageProvider;
        if (provider is not { CanSave: true })
        {
            throw new NotSupportedException("Saving files is not supported on this platform.");
        }

        var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = extension,
            FileTypeChoices = [type],
            ShowOverwritePrompt = true,
        }).ConfigureAwait(true);
        if (file is null)
        {
            return null;
        }

        using (file)
        {
            await using var stream = await file.OpenWriteAsync().ConfigureAwait(true);
            if (stream.CanSeek)
            {
                // Replacing a longer file must not leave its tail behind.
                stream.SetLength(0);
            }

            await write(stream).ConfigureAwait(true);
            return file.TryGetLocalPath() ?? file.Name;
        }
    }

    /// <summary>Lets the user pick files and returns their names and contents (read into memory, files are small reports).</summary>
    public async Task<IReadOnlyList<(string Name, byte[] Content)>> OpenAsync(string title, FilePickerFileType type, bool allowMultiple, long maxBytes)
    {
        var provider = _topLevel?.StorageProvider;
        if (provider is not { CanOpen: true })
        {
            throw new NotSupportedException("Opening files is not supported on this platform.");
        }

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = allowMultiple, FileTypeFilter = [type] }).ConfigureAwait(true);
        var result = new List<(string, byte[])>();
        foreach (var file in files)
        {
            using (file)
            {
                await using var stream = await file.OpenReadAsync().ConfigureAwait(true);
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(chunk).ConfigureAwait(true)) > 0)
                {
                    if (buffer.Length + read > maxBytes)
                    {
                        throw new InvalidDataException($"{file.Name} is larger than {maxBytes / (1024 * 1024)} MiB.");
                    }

                    buffer.Write(chunk, 0, read);
                }

                result.Add((file.Name, buffer.ToArray()));
            }
        }

        return result;
    }

    /// <summary>Picks a folder and returns its local path, or null (cancelled, or a location without a file-system path).</summary>
    public async Task<string?> PickFolderAsync(string title)
    {
        var provider = _topLevel?.StorageProvider;
        if (provider is not { CanPickFolder: true })
        {
            return null;
        }

        var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false }).ConfigureAwait(true);
        if (folders.Count == 0)
        {
            return null;
        }

        using var folder = folders[0];
        return folder.TryGetLocalPath();
    }

    /// <summary>Opens a folder in the system file manager. Returns false when the platform cannot.</summary>
    public async Task<bool> OpenFolderAsync(string path)
    {
        if (_topLevel?.Launcher is not { } launcher || !Directory.Exists(path))
        {
            return false;
        }

        return await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path)).ConfigureAwait(true);
    }

    public async Task<bool> OpenUriAsync(Uri uri) => _topLevel?.Launcher is { } launcher && await launcher.LaunchUriAsync(uri).ConfigureAwait(true);
}
