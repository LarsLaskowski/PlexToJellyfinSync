using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using PlexToJellyfinSync.Core.Abstractions;
using PlexToJellyfinSync.Core.Options;

namespace PlexToJellyfinSync.Service.State;

/// <summary>
/// Persists the synchronization state to a JSON file
/// </summary>
public sealed class StateStore : IStateStore, IDisposable
{
    #region Fields

    private static readonly JsonSerializerOptions _jsonOptions = new()
                                                                 {
                                                                     WriteIndented = true
                                                                 };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ILogger<StateStore> _logger;
    private readonly string _filePath;

    #endregion // Fields

    #region Constructors

    /// <summary>
    /// Constructor
    /// </summary>
    /// <param name="options">State options</param>
    /// <param name="logger">Logging interface</param>
    public StateStore(IOptions<StateOptions> options, ILogger<StateStore> logger)
    {
        _logger = logger;
        _filePath = Path.Combine(options.Value.Directory, "state.json");
    }

    #endregion // Constructors

    #region Methods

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
    /// Copy the target file's Unix file mode onto the temp file so an atomic replace does not
    /// reset permissions an operator set on a shared configuration volume. On Linux the mode of a
    /// target that is not a regular file is not copied
    /// </summary>
    /// <param name="tempPath">Temp file path</param>
    /// <param name="path">Target path</param>
    private static void PreserveFileMode(string tempPath, string path)
    {
        if (OperatingSystem.IsWindows() || File.Exists(path) == false)
        {
            return;
        }

        if (OperatingSystem.IsLinux() && NativeMethods.IsRegularFile(path) == false)
        {
            return;
        }

        File.SetUnixFileMode(tempPath, File.GetUnixFileMode(path));
    }

    /// <summary>
    /// Write the state to the temp file, after removing any entry already at its path
    /// </summary>
    /// <param name="tempPath">Temp file path</param>
    /// <param name="state">State to write</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Task</returns>
    private static async Task WriteTempFileAsync(string tempPath, SyncStateFile state, CancellationToken cancellationToken)
    {
        // An existing entry is removed, never opened: a FIFO would block and a link would redirect the write.
        // CreateNew refuses one that appears between the two calls.
        File.Delete(tempPath);

        var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        await using (stream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(stream, state, _jsonOptions, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Read the persisted state file. On Linux an entry that is not a regular file is not opened
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>The persisted state, or a new instance</returns>
    private async Task<SyncStateFile> ReadAsync(CancellationToken cancellationToken)
    {
        if (File.Exists(_filePath) == false)
        {
            return new SyncStateFile();
        }

        try
        {
            if (OperatingSystem.IsLinux() && NativeMethods.IsRegularFile(_filePath) == false)
            {
                StateStoreLog.NonRegularFileIgnored(_logger, _filePath);

                return new SyncStateFile();
            }

            var state = await DeserializeFileAsync(cancellationToken).ConfigureAwait(false);

            if (state is null)
            {
                return new SyncStateFile();
            }

            if (state.SchemaVersion is null or SyncStateFile.CurrentSchemaVersion)
            {
                return state;
            }

            RejectUnsupportedFile(state.SchemaVersion.Value);

            return new SyncStateFile();
        }
        catch (JsonException ex)
        {
            var corruptPath = _filePath + ".corrupt";

            if (PreserveFile(corruptPath))
            {
                StateStoreLog.CorruptFilePreserved(_logger, ex, _filePath, corruptPath);
            }
            else
            {
                StateStoreLog.CorruptFileNotPreserved(_logger, ex, _filePath);
            }

            return new SyncStateFile();
        }
        catch (Exception ex)
        {
            StateStoreLog.ReadFailed(_logger, ex, _filePath);

            return new SyncStateFile();
        }
    }

    /// <summary>
    /// Read the state file and bind it only if its schema version is supported
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>
    /// The deserialized state; a state that carries only the schema version if the version is unsupported;
    /// <c>null</c> if the file holds a JSON null
    /// </returns>
    private async Task<SyncStateFile?> DeserializeFileAsync(CancellationToken cancellationToken)
    {
        var content = await File.ReadAllBytesAsync(_filePath, cancellationToken).ConfigureAwait(false);
        var offset = content.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;

        var probe = JsonSerializer.Deserialize<SchemaVersionProbe>(content.AsSpan(offset), _jsonOptions);

        if (probe is null)
        {
            return null;
        }

        if (probe.SchemaVersion is not null and not SyncStateFile.CurrentSchemaVersion)
        {
            return new SyncStateFile
                   {
                       SchemaVersion = probe.SchemaVersion
                   };
        }

        return JsonSerializer.Deserialize<SyncStateFile>(content.AsSpan(offset), _jsonOptions);
    }

    /// <summary>
    /// Move a state file of an unsupported schema version aside and log it
    /// </summary>
    /// <param name="schemaVersion">Schema version read from the file</param>
    private void RejectUnsupportedFile(int schemaVersion)
    {
        var unsupportedPath = _filePath + ".unsupported";

        if (PreserveFile(unsupportedPath))
        {
            StateStoreLog.UnsupportedFilePreserved(_logger, _filePath, schemaVersion, unsupportedPath);
        }
        else
        {
            StateStoreLog.UnsupportedFileNotPreserved(_logger, _filePath, schemaVersion);
        }
    }

    /// <summary>
    /// Move the state file aside so it can be investigated instead of being overwritten
    /// </summary>
    /// <param name="preservedPath">Path to preserve the file at</param>
    /// <returns><c>true</c> if the file was preserved; <c>false</c> if the move itself failed</returns>
    private bool PreserveFile(string preservedPath)
    {
        try
        {
            File.Move(_filePath, preservedPath, overwrite: true);

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    #endregion // Methods

    #region IStateStore

    /// <inheritdoc/>
    public async Task<DateTimeOffset?> GetHighWaterMarkAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var state = await ReadAsync(cancellationToken).ConfigureAwait(false);

            return state.HighWaterMark;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task SetHighWaterMarkAsync(DateTimeOffset value, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var directory = Path.GetDirectoryName(_filePath);

            if (string.IsNullOrEmpty(directory) == false && Directory.Exists(directory) == false)
            {
                Directory.CreateDirectory(directory);
            }

            var state = await ReadAsync(cancellationToken).ConfigureAwait(false);
            state.SchemaVersion = SyncStateFile.CurrentSchemaVersion;
            state.HighWaterMark = value;

            var tempPath = _filePath + ".tmp";

            try
            {
                await WriteTempFileAsync(tempPath, state, cancellationToken).ConfigureAwait(false);

                PreserveFileMode(tempPath, _filePath);

                File.Move(tempPath, _filePath, overwrite: true);
            }
            catch
            {
                TryDeleteTempFile(tempPath);

                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    #endregion // IStateStore

    #region IDisposable

    /// <inheritdoc/>
    public void Dispose()
    {
        _gate.Dispose();
    }

    #endregion // IDisposable
}