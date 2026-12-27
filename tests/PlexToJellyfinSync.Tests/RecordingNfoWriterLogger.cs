using Microsoft.Extensions.Logging;

using PlexToJellyfinSync.Service;

namespace PlexToJellyfinSync.Tests;

/// <summary>
/// Logger for <see cref="NfoWriter"/> that records level, message and exception of every entry
/// </summary>
internal sealed class RecordingNfoWriterLogger : ILogger<NfoWriter>
{
    #region Properties

    /// <summary>
    /// Recorded entries in the order they were logged
    /// </summary>
    public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

    /// <summary>
    /// Called with the message of each entry after it is recorded, on the thread that logs it
    /// </summary>
    public Action<string>? OnEntry { get; set; }

    #endregion // Properties

    #region ILogger

    /// <inheritdoc/>
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
    {
        return null;
    }

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel)
    {
        return true;
    }

    /// <inheritdoc/>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var message = formatter(state, exception);

        Entries.Add((logLevel, message, exception));
        OnEntry?.Invoke(message);
    }

    #endregion // ILogger
}