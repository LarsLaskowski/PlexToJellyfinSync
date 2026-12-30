using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using PlexToJellyfinSync.Core.Abstractions;
using PlexToJellyfinSync.Core.Enums;
using PlexToJellyfinSync.Core.Models;
using PlexToJellyfinSync.Core.Options;

namespace PlexToJellyfinSync.Service;

/// <summary>
/// Creates or updates Jellyfin NFO files for media items
/// </summary>
public sealed class NfoWriter : INfoWriter
{
    #region Constants

    /// <summary>
    /// Largest existing NFO file, in bytes as stored, that is read and updated
    /// </summary>
    private const int MaxExistingFileBytes = 1_048_576;

    #endregion // Constants

    #region Fields

    private static readonly UTF8Encoding _utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly NfoOptions _nfoOptions;
    private readonly SyncOptions _syncOptions;
    private readonly IReadOnlyList<PathMapping> _pathMappings;
    private readonly ILogger<NfoWriter> _logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _targetLocks = new(StringComparer.Ordinal);

    #endregion // Fields

    #region Constructors

    /// <summary>
    /// Constructor
    /// </summary>
    /// <param name="nfoOptions">NFO options</param>
    /// <param name="syncOptions">Sync options</param>
    /// <param name="pathMappings">Configured path mappings, used to confirm a resolved write target stays under a mapped local root</param>
    /// <param name="logger">Logging interface</param>
    public NfoWriter(IOptions<NfoOptions> nfoOptions, IOptions<SyncOptions> syncOptions, IOptions<List<PathMapping>> pathMappings, ILogger<NfoWriter> logger)
    {
        _nfoOptions = nfoOptions.Value;
        _syncOptions = syncOptions.Value;
        _pathMappings = pathMappings.Value ?? [];
        _logger = logger;
    }

    #endregion // Constructors

    #region Static methods

    /// <summary>
    /// Get the NFO root element name for a media kind
    /// </summary>
    /// <param name="kind">Media kind</param>
    /// <returns>Root element name</returns>
    private static string GetRootName(MediaKind kind)
    {
        switch (kind)
        {
            case MediaKind.Movie:
                {
                    return "movie";
                }

            case MediaKind.Episode:
                {
                    return "episodedetails";
                }

            case MediaKind.Season:
                {
                    return "season";
                }

            case MediaKind.Series:
                {
                    return "tvshow";
                }

            default:
                {
                    return "movie";
                }
        }
    }

    /// <summary>
    /// Set or add a child element and report whether a change occurred
    /// </summary>
    /// <param name="root">Root element</param>
    /// <param name="name">Child element name</param>
    /// <param name="value">Value to set</param>
    /// <returns>True if the element was added or changed</returns>
    private static bool SetChild(XElement root, string name, string value)
    {
        var element = root.Element(name);

        if (element is null)
        {
            root.Add(new XElement(name, value));

            return true;
        }

        if (string.Equals(element.Value, value, StringComparison.Ordinal))
        {
            return false;
        }

        element.Value = value;

        return true;
    }

    /// <summary>
    /// Remove a child element if present and report whether a change occurred
    /// </summary>
    /// <param name="root">Root element</param>
    /// <param name="name">Child element name</param>
    /// <returns>True if the element was removed</returns>
    private static bool RemoveChild(XElement root, string name)
    {
        var element = root.Element(name);

        if (element is null)
        {
            return false;
        }

        if (element.PreviousNode is XText precedingWhitespace && string.IsNullOrWhiteSpace(precedingWhitespace.Value))
        {
            precedingWhitespace.Remove();
        }

        element.Remove();

        return true;
    }

    /// <summary>
    /// Add a child element when the value is not empty
    /// </summary>
    /// <param name="root">Root element</param>
    /// <param name="name">Child element name</param>
    /// <param name="value">Value to add</param>
    private static void AddIfNotEmpty(XElement root, string name, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) == false)
        {
            root.Add(new XElement(name, value));
        }
    }

    /// <summary>
    /// Add a uniqueid element for every provider id of an item
    /// </summary>
    /// <param name="root">Root element</param>
    /// <param name="uniqueIds">Provider ids of the item</param>
    private static void AddUniqueIds(XElement root, IEnumerable<Core.Models.UniqueId> uniqueIds)
    {
        foreach (var uniqueId in uniqueIds)
        {
            var element = new XElement("uniqueid", uniqueId.Value);

            element.SetAttributeValue("type", uniqueId.Type);

            if (uniqueId.IsDefault)
            {
                element.SetAttributeValue("default", "true");
            }

            root.Add(element);
        }
    }

    /// <summary>
    /// Parse an existing NFO file's content with a reader that prohibits document type declarations and resolves nothing
    /// </summary>
    /// <param name="xml">Existing NFO file content</param>
    /// <returns>Parsed document, whitespace preserved</returns>
    private static XDocument ParseExisting(string xml)
    {
        var settings = new XmlReaderSettings
                       {
                           DtdProcessing = DtdProcessing.Prohibit,
                           XmlResolver = null
                       };

        using var stringReader = new StringReader(xml);
        using var reader = XmlReader.Create(stringReader, settings);

        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    #endregion // Static methods

    #region Methods

    /// <summary>
    /// Read an existing NFO file's text content along with the encoding actually used on disk, so a
    /// later save can re-emit the same byte order mark instead of always falling back to UTF-8 without one
    /// </summary>
    /// <param name="path">Existing NFO file path</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>File content and the encoding detected from its byte order mark, if any; null when the file is larger than the size bound</returns>
    private static async Task<(string Content, Encoding Encoding)?> ReadExistingAsync(string path, CancellationToken cancellationToken)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        await using (stream.ConfigureAwait(false))
        {
            var buffer = ArrayPool<byte>.Shared.Rent(MaxExistingFileBytes + 1);

            try
            {
                var bytesRead = await stream.ReadAtLeastAsync(buffer.AsMemory(0, MaxExistingFileBytes + 1), MaxExistingFileBytes + 1, throwOnEndOfStream: false, cancellationToken)
                                            .ConfigureAwait(false);

                if (bytesRead > MaxExistingFileBytes)
                {
                    return null;
                }

                using var content = new MemoryStream(buffer, 0, bytesRead, writable: false);
                using var reader = new StreamReader(content, _utf8NoBom, detectEncodingFromByteOrderMarks: true);

                var text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);

                return (text, reader.CurrentEncoding);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
    }

    /// <summary>
    /// Serialize an NFO document to disk, replacing the target atomically
    /// </summary>
    /// <param name="document">Document to serialize</param>
    /// <param name="path">Target path</param>
    /// <param name="indent">Whether to indent the output</param>
    /// <param name="encoding">Encoding to serialize with, including its byte order mark</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Task</returns>
    private static async Task SaveAsync(XDocument document, string path, bool indent, Encoding encoding, CancellationToken cancellationToken)
    {
        var settings = new XmlWriterSettings
                       {
                           Async = true,
                           Encoding = encoding,
                           Indent = indent,
                           NewLineHandling = NewLineHandling.None,
                           OmitXmlDeclaration = false
                       };

        var tempPath = path + ".tmp";

        try
        {
            await WriteTempFileAsync(document, tempPath, settings, cancellationToken).ConfigureAwait(false);

            PreserveFileMode(tempPath, path);

            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            TryDeleteTempFile(tempPath);

            throw;
        }
    }

    /// <summary>
    /// Serialize an NFO document to the temp file, after removing any entry already at its path
    /// </summary>
    /// <param name="document">Document to serialize</param>
    /// <param name="tempPath">Temp file path</param>
    /// <param name="settings">XML writer settings, including encoding and indentation</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Task</returns>
    private static async Task WriteTempFileAsync(XDocument document, string tempPath, XmlWriterSettings settings, CancellationToken cancellationToken)
    {
        // An existing entry is removed, never opened: a FIFO would block and a link would redirect the write.
        // CreateNew refuses one that appears between the two calls.
        File.Delete(tempPath);

        var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        await using (stream.ConfigureAwait(false))
        {
            var writer = XmlWriter.Create(stream, settings);

            await using (writer.ConfigureAwait(false))
            {
                await document.SaveAsync(writer, cancellationToken).ConfigureAwait(false);
                await writer.FlushAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Copy the target file's Unix file mode onto the temp file so an atomic replace does not
    /// reset permissions on a shared media volume
    /// </summary>
    /// <param name="tempPath">Temp file path</param>
    /// <param name="path">Target path</param>
    private static void PreserveFileMode(string tempPath, string path)
    {
        if (OperatingSystem.IsWindows() || File.Exists(path) == false)
        {
            return;
        }

        File.SetUnixFileMode(tempPath, File.GetUnixFileMode(path));
    }

    /// <summary>
    /// Delete a leftover temp file without masking the write failure that triggered the cleanup
    /// </summary>
    /// <param name="tempPath">Temp file path</param>
    private static void TryDeleteTempFile(string tempPath)
    {
        try
        {
            File.Delete(tempPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup; the write failure that triggered it is what the caller sees.
        }
    }

    /// <summary>
    /// Determine whether a canonical path is equal to, or nested under, a mapped local root
    /// </summary>
    /// <param name="path">Canonical path to test</param>
    /// <param name="mappingLocal">Configured <see cref="PathMapping.Local"/> value to compare against</param>
    /// <returns>True if the path stays under the root</returns>
    private static bool IsWithinRoot(string path, string mappingLocal)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(mappingLocal));
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;

        return path.Equals(root, StringComparison.Ordinal)
               || path.StartsWith(prefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// Resolve the target NFO file path for an item
    /// </summary>
    /// <param name="item">Media item</param>
    /// <param name="localPath">Local media file path or directory</param>
    /// <returns>Target NFO file path, and whether the file was found to exist; false means not checked or missing</returns>
    private (string Path, bool KnownToExist) ResolveTargetPath(MediaItem item, string localPath)
    {
        switch (item.Kind)
        {
            case MediaKind.Movie:
                {
                    return ResolveMoviePath(localPath);
                }

            case MediaKind.Episode:
                {
                    return (Path.ChangeExtension(localPath, ".nfo"), false);
                }

            case MediaKind.Season:
                {
                    return (Path.Combine(localPath, "season.nfo"), false);
                }

            case MediaKind.Series:
                {
                    return (Path.Combine(localPath, "tvshow.nfo"), false);
                }

            default:
                {
                    return (Path.ChangeExtension(localPath, ".nfo"), false);
                }
        }
    }

    /// <summary>
    /// Get the lock guarding writes to a resolved target path, so two writers whose items resolve to the same
    /// NFO file - for example the same folder shared by two Plex libraries - never race on its temp file
    /// </summary>
    /// <param name="targetPath">Resolved target NFO file path</param>
    /// <returns>The lock for the given target path</returns>
    private SemaphoreSlim GetTargetLock(string targetPath)
    {
        return _targetLocks.GetOrAdd(targetPath, static _ => new SemaphoreSlim(1, 1));
    }

    /// <summary>
    /// Determine whether the given path falls under any configured local root
    /// </summary>
    /// <param name="path">Canonical path to test</param>
    /// <returns>True if a configured <see cref="PathMapping.Local"/> root contains the path</returns>
    private bool IsUnderMappedLocalRoot(string path)
    {
        return _pathMappings.Any(mapping => string.IsNullOrWhiteSpace(mapping.Local) == false && IsWithinRoot(path, mapping.Local));
    }

    /// <summary>
    /// Resolve the NFO file path for a movie based on the configured strategy
    /// </summary>
    /// <param name="localPath">Local media file path</param>
    /// <returns>Target NFO file path, and whether the file was found to exist; false means not checked or missing</returns>
    private (string Path, bool KnownToExist) ResolveMoviePath(string localPath)
    {
        var directory = Path.GetDirectoryName(localPath) ?? string.Empty;
        var movieNfo = Path.Combine(directory, "movie.nfo");
        var videoNfo = Path.ChangeExtension(localPath, ".nfo");

        switch (_nfoOptions.MovieFilenameStrategy)
        {
            case MovieNfoFilenameStrategy.MovieNfo:
                {
                    return (movieNfo, false);
                }

            case MovieNfoFilenameStrategy.VideoFileName:
                {
                    return (videoNfo, false);
                }

            default:
                {
                    if (File.Exists(movieNfo))
                    {
                        return (movieNfo, true);
                    }

                    return (videoNfo, false);
                }
        }
    }

    /// <summary>
    /// Apply the watch state to a root element
    /// </summary>
    /// <param name="root">Root element</param>
    /// <param name="watch">Watch state</param>
    /// <returns>True if any value changed</returns>
    private bool ApplyWatchState(XElement root, WatchInfo watch)
    {
        var changed = SetChild(root, "watched", watch.Watched ? "true" : "false");
        changed |= SetChild(root, "playcount", watch.PlayCount.ToString(CultureInfo.InvariantCulture));

        if (watch.LastPlayed.HasValue)
        {
            changed |= SetChild(root, "lastplayed", watch.LastPlayed.Value.LocalDateTime.ToString(_nfoOptions.DateTimeFormat, CultureInfo.InvariantCulture));
        }
        else
        {
            changed |= RemoveChild(root, "lastplayed");
        }

        return changed;
    }

    /// <summary>
    /// Build a complete NFO document for an item
    /// </summary>
    /// <param name="item">Media item</param>
    /// <returns>NFO document</returns>
    private XDocument BuildDocument(MediaItem item)
    {
        var root = new XElement(GetRootName(item.Kind));

        AddIfNotEmpty(root, "title", item.Title);
        AddIfNotEmpty(root, "originaltitle", item.OriginalTitle);
        AddIfNotEmpty(root, "sorttitle", item.SortTitle);

        if (item.Kind == MediaKind.Episode)
        {
            if (item.SeasonNumber.HasValue)
            {
                root.Add(new XElement("season", item.SeasonNumber.Value.ToString(CultureInfo.InvariantCulture)));
            }

            if (item.EpisodeNumber.HasValue)
            {
                root.Add(new XElement("episode", item.EpisodeNumber.Value.ToString(CultureInfo.InvariantCulture)));
            }
        }

        if (item.Kind == MediaKind.Season && item.SeasonNumber.HasValue)
        {
            root.Add(new XElement("seasonnumber", item.SeasonNumber.Value.ToString(CultureInfo.InvariantCulture)));
        }

        if (item.Year.HasValue)
        {
            root.Add(new XElement("year", item.Year.Value.ToString(CultureInfo.InvariantCulture)));
        }

        AddIfNotEmpty(root, "plot", item.Plot);

        if (item.RuntimeMinutes.HasValue)
        {
            root.Add(new XElement("runtime", item.RuntimeMinutes.Value.ToString(CultureInfo.InvariantCulture)));
        }

        foreach (var genre in item.Genres)
        {
            AddIfNotEmpty(root, "genre", genre);
        }

        AddIfNotEmpty(root, "studio", item.Studio);

        if (item.Premiered.HasValue)
        {
            var formatted = item.Premiered.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            root.Add(new XElement(item.Kind == MediaKind.Episode ? "aired" : "premiered", formatted));
        }

        AddUniqueIds(root, item.UniqueIds);

        if (item.Kind == MediaKind.Movie && item.DateAdded.HasValue)
        {
            root.Add(new XElement("dateadded", item.DateAdded.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)));
        }

        ApplyWatchState(root, item.Watch);

        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    /// <summary>
    /// Update the watch state of an existing NFO file; a target that is not a regular file, is oversized or is malformed is skipped
    /// </summary>
    /// <param name="item">Media item</param>
    /// <param name="targetPath">Full path of the NFO file</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Returns the outcome of the write</returns>
    private async Task<NfoWriteOutcome> UpdateExistingAsync(MediaItem item, string targetPath, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsLinux() && NativeMethods.IsRegularFile(targetPath) == false)
        {
            NfoWriterLog.NonRegularNfoSkipped(_logger, targetPath);

            return NfoWriteOutcome.Skipped;
        }

        var existing = await ReadExistingAsync(targetPath, cancellationToken).ConfigureAwait(false);

        if (existing is null)
        {
            NfoWriterLog.OversizedNfoSkipped(_logger, targetPath, MaxExistingFileBytes);

            return NfoWriteOutcome.Skipped;
        }

        var (xml, encoding) = existing.Value;

        XDocument document;

        try
        {
            document = ParseExisting(xml);
        }
        catch (XmlException exception)
        {
            NfoWriterLog.MalformedNfoSkipped(_logger, exception, targetPath);

            return NfoWriteOutcome.Skipped;
        }

        var root = document.Root!;
        var changed = ApplyWatchState(root, item.Watch);

        if (changed == false)
        {
            return NfoWriteOutcome.Skipped;
        }

        await SaveAsync(document, targetPath, indent: false, encoding, cancellationToken).ConfigureAwait(false);

        NfoWriterLog.WatchStateUpdated(_logger, targetPath);

        return NfoWriteOutcome.Updated;
    }

    #endregion // Methods

    #region INfoWriter

    /// <inheritdoc/>
    public async Task<NfoWriteOutcome> WriteAsync(MediaItem item, string localPath, CancellationToken cancellationToken)
    {
        var (resolvedPath, knownToExist) = ResolveTargetPath(item, localPath);

        var targetPath = Path.GetFullPath(resolvedPath);

        if (IsUnderMappedLocalRoot(targetPath) == false)
        {
            NfoWriterLog.TargetOutsideMappedRoots(_logger, localPath, targetPath);

            return NfoWriteOutcome.Skipped;
        }

        var targetLock = GetTargetLock(targetPath);

        await targetLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            // Only "exists" is reused: the answer predates the lock, so a missing file may have been created by an earlier writer
            if (knownToExist || File.Exists(targetPath))
            {
                return await UpdateExistingAsync(item, targetPath, cancellationToken).ConfigureAwait(false);
            }

            if (_syncOptions.CreateMissingNfo == false)
            {
                return NfoWriteOutcome.Skipped;
            }

            var directory = Path.GetDirectoryName(targetPath);

            if (string.IsNullOrEmpty(directory) == false && Directory.Exists(directory) == false)
            {
                Directory.CreateDirectory(directory);
            }

            var newDocument = BuildDocument(item);

            await SaveAsync(newDocument, targetPath, indent: true, _utf8NoBom, cancellationToken).ConfigureAwait(false);

            NfoWriterLog.NfoCreated(_logger, targetPath);

            return NfoWriteOutcome.Created;
        }
        finally
        {
            targetLock.Release();
        }
    }

    #endregion // INfoWriter
}