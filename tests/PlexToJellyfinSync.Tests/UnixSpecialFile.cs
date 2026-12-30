using System.Diagnostics;

namespace PlexToJellyfinSync.Tests;

/// <summary>
/// Creates and inspects special files on Unix systems and guards calls that must not open a FIFO
/// </summary>
internal static class UnixSpecialFile
{
    #region Methods

    /// <summary>
    /// Create a FIFO at a path with <c>mkfifo</c>
    /// </summary>
    /// <param name="path">Path of the FIFO</param>
    public static void CreateFifo(string path)
    {
        var startInfo = new ProcessStartInfo("/usr/bin/mkfifo")
                        {
                            UseShellExecute = false
                        };

        startInfo.ArgumentList.Add(path);

        using var process = Process.Start(startInfo);

        Assert.IsNotNull(process, "mkfifo must start!");
        process.WaitForExit();
        Assert.AreEqual(0, process.ExitCode, "mkfifo must create the FIFO!");
    }

    /// <summary>
    /// Read the file type of a path with <c>stat</c>, independent of the code under test
    /// </summary>
    /// <param name="path">Path to inspect</param>
    /// <returns>Returns the file type name, such as "fifo" or "socket"</returns>
    public static string ReadFileType(string path)
    {
        var startInfo = new ProcessStartInfo("/usr/bin/stat")
                        {
                            UseShellExecute = false,
                            RedirectStandardOutput = true
                        };

        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("%F");
        startInfo.ArgumentList.Add(path);

        using var process = Process.Start(startInfo);

        Assert.IsNotNull(process, "stat must start!");

        var output = process.StandardOutput.ReadToEnd().Trim();

        process.WaitForExit();
        Assert.AreEqual(0, process.ExitCode, "stat must read the file type!");

        return output;
    }

    /// <summary>
    /// Wait for a started call that opens a FIFO on a regression, and fail instead of hanging: the open blocks
    /// and never returns, so the wait is bounded; the limit is no assertion of a duration
    /// </summary>
    /// <param name="call">Call that was started on another thread</param>
    /// <param name="fifoPath">Path of the FIFO the call must not open</param>
    /// <param name="releaseAccess">Access that releases the blocked open, the opposite of the one the call asks for</param>
    /// <param name="blockedMessage">Message of the failure when the call blocks</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    public static async Task WaitWithHangGuardAsync(Task call, string fifoPath, FileAccess releaseAccess, string blockedMessage, CancellationToken cancellationToken)
    {
        var hangLimit = TimeSpan.FromSeconds(8);

        try
        {
            await call.WaitAsync(hangLimit, cancellationToken);

            return;
        }
        catch (TimeoutException)
        {
            // Opening the other end of the FIFO releases the blocked open
            var releaser = new FileStream(fifoPath, FileMode.Open, releaseAccess, FileShare.ReadWrite);

            await releaser.DisposeAsync();

            // The released call ends before the cleanup removes its directory; its result does not matter any more
            await call.WaitAsync(hangLimit, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        throw new AssertFailedException(blockedMessage);
    }

    #endregion // Methods
}