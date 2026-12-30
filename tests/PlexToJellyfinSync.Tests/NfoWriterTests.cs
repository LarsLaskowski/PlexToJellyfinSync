using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Xml.Linq;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using PlexToJellyfinSync.Core.Enums;
using PlexToJellyfinSync.Core.Models;
using PlexToJellyfinSync.Core.Options;
using PlexToJellyfinSync.Service;

namespace PlexToJellyfinSync.Tests;

/// <summary>
/// Tests for <see cref="NfoWriter"/>
/// </summary>
[TestClass]
public sealed class NfoWriterTests
{
    #region Fields

    private readonly TestContext _testContext;

    private string _tempDirectory = string.Empty;

    #endregion // Fields

    #region Constructors

    /// <summary>
    /// Constructor
    /// </summary>
    /// <param name="testContext">Test context</param>
    public NfoWriterTests(TestContext testContext)
    {
        _testContext = testContext;
    }

    #endregion // Constructors

    #region Methods

    /// <summary>
    /// Create a temporary working directory for each test
    /// </summary>
    [TestInitialize]
    public void Initialize()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), "pjftests" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDirectory);
    }

    /// <summary>
    /// Remove the temporary working directory after each test
    /// </summary>
    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    /// <summary>
    /// A missing movie NFO is created with the watch state
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterMovieWithoutNfoCreatesFile()
    {
        var writer = CreateWriter(createMissing: true);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Heat",
                       Watch = new WatchInfo
                               {
                                   Watched = true,
                                   PlayCount = 1,
                                   LastPlayed = DateTimeOffset.Now
                               }
                   };

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);

        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        Assert.AreEqual(NfoWriteOutcome.Created, outcome, "Outcome should be Created!");
        Assert.IsTrue(File.Exists(nfoPath), "NFO file should have been created!");

        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);

        Assert.Contains("<watched>true</watched>", content, "Watched flag missing!");
        Assert.Contains("<title>Heat</title>", content, "Title missing!");
    }

    /// <summary>
    /// A new NFO carries one uniqueid element per provider id, the default one marked
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterMovieWithUniqueIdsWritesUniqueIdElements()
    {
        var writer = CreateWriter(createMissing: true);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Heat",
                       UniqueIds = [
                                       new UniqueId
                                       {
                                           Type = "imdb",
                                           Value = "tt0113277",
                                           IsDefault = true
                                       },
                                       new UniqueId
                                       {
                                           Type = "tmdb",
                                           Value = "949"
                                       }
                                   ],
                       Watch = new WatchInfo()
                   };

        await writer.WriteAsync(item, moviePath, CancellationToken.None);

        var content = await File.ReadAllTextAsync(Path.ChangeExtension(moviePath, ".nfo"), _testContext.CancellationToken);

        Assert.Contains("<uniqueid type=\"imdb\" default=\"true\">tt0113277</uniqueid>", content, "Default provider id missing!");
        Assert.Contains("<uniqueid type=\"tmdb\">949</uniqueid>", content, "Second provider id missing!");
    }

    /// <summary>
    /// An existing NFO keeps unrelated nodes and only updates the watch state
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterExistingNfoPreservesOtherNodes()
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        await File.WriteAllTextAsync(nfoPath, "<movie><title>Custom Title</title><watched>false</watched><playcount>0</playcount></movie>", _testContext.CancellationToken);

        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Should Not Overwrite",
                       Watch = new WatchInfo
                               {
                                   Watched = true,
                                   PlayCount = 3
                               }
                   };

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);
        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Updated, outcome, "Outcome should be Updated!");
        Assert.Contains("<title>Custom Title</title>", content, "Existing title should be preserved!");
        Assert.Contains("<watched>true</watched>", content, "Watched flag should be updated!");
        Assert.Contains("<playcount>3</playcount>", content, "Play count should be updated!");
    }

    /// <summary>
    /// When the new watch state has no last played value but "watched" and "playcount" are
    /// otherwise unchanged, a stale "lastplayed" element left over from a previous write is still
    /// removed rather than left dangling, and that removal alone is enough to report a change
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterLastPlayedBecomesNullRemovesElement()
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        const string expectedContent = "<?xml version=\"1.0\" encoding=\"utf-8\"?><movie><title>Custom Title</title><watched>false</watched><playcount>0</playcount></movie>";

        await File.WriteAllTextAsync(nfoPath, "<movie><title>Custom Title</title><watched>false</watched><playcount>0</playcount><lastplayed>2024-01-01 00:00:00</lastplayed></movie>", _testContext.CancellationToken);

        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Should Not Overwrite",
                       Watch = new WatchInfo
                               {
                                   Watched = false,
                                   PlayCount = 0
                               }
                   };

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);
        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Updated, outcome, "Removing the stale last played element alone should still be reported as a change!");
        Assert.AreEqual(expectedContent, content, "Only the last played element should be removed, with every other node left exactly as it was!");
    }

    /// <summary>
    /// Removing a stale "lastplayed" element from a hand-indented, multi-line NFO also removes its
    /// leading indentation whitespace, and touches nothing else in the file
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterLastPlayedBecomesNullOnIndentedFileRemovesElementAndIndentation()
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        const string originalContent = "<movie>\n  <title>Custom Title</title>\n  <watched>false</watched>\n  <playcount>0</playcount>\n  <lastplayed>2024-01-01 00:00:00</lastplayed>\n</movie>";
        const string expectedContent = "<?xml version=\"1.0\" encoding=\"utf-8\"?><movie>\n  <title>Custom Title</title>\n  <watched>false</watched>\n  <playcount>0</playcount>\n</movie>";

        await File.WriteAllTextAsync(nfoPath, originalContent, _testContext.CancellationToken);

        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Should Not Overwrite",
                       Watch = new WatchInfo
                               {
                                   Watched = false,
                                   PlayCount = 0
                               }
                   };

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);
        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Updated, outcome, "Removing the stale last played element alone should still be reported as a change!");
        Assert.AreEqual(expectedContent, content, "Only the last played element and its own leading indentation should be removed, with every other node and its whitespace left exactly as it was!");
    }

    /// <summary>
    /// When the new watch state matches an existing NFO exactly, including having no last played
    /// value where none is present on disk, nothing is written
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterUnchangedWatchStateWithoutLastPlayedSkips()
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        await File.WriteAllTextAsync(nfoPath, "<movie><title>Custom Title</title><watched>false</watched><playcount>0</playcount></movie>", _testContext.CancellationToken);

        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Should Not Overwrite",
                       Watch = new WatchInfo
                               {
                                   Watched = false,
                                   PlayCount = 0
                               }
                   };

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "An already-absent last played value must not be reported as a change!");
    }

    /// <summary>
    /// Updating an existing NFO keeps whatever encoding and byte order mark the file already had on
    /// disk, instead of always re-emitting UTF-8 without one
    /// </summary>
    /// <param name="codePage">Code page of the encoding the original file was written with</param>
    /// <param name="emitBom">Whether the original file was written with a byte order mark</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DataRow(65001, true, DisplayName = "UTF-8 with BOM")]
    [DataRow(65001, false, DisplayName = "UTF-8 without BOM")]
    [DataRow(1200, true, DisplayName = "UTF-16 with BOM")]
    public async Task NfoWriterExistingNfoPreservesOriginalEncoding(int codePage, bool emitBom)
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        var originalEncoding = CreateEncodingWithBom(codePage, emitBom);

        await File.WriteAllTextAsync(nfoPath, "<movie><title>Custom Title</title><watched>false</watched><playcount>0</playcount></movie>", originalEncoding, _testContext.CancellationToken);

        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Should Not Overwrite",
                       Watch = new WatchInfo
                               {
                                   Watched = true,
                                   PlayCount = 3
                               }
                   };

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);
        var bytes = await File.ReadAllBytesAsync(nfoPath, _testContext.CancellationToken);
        var expectedPreamble = originalEncoding.GetPreamble();
        var expectedContent = $"<?xml version=\"1.0\" encoding=\"{originalEncoding.WebName}\"?><movie><title>Custom Title</title><watched>true</watched><playcount>3</playcount></movie>";
        var decodedContent = originalEncoding.GetString(bytes, expectedPreamble.Length, bytes.Length - expectedPreamble.Length);

        Assert.AreEqual(NfoWriteOutcome.Updated, outcome, "Outcome should be Updated!");
        Assert.AreSequenceEqual(expectedPreamble, [.. bytes.Take(expectedPreamble.Length)], "The original file's byte order mark should be preserved after the update!");
        Assert.AreEqual(expectedContent, decodedContent, "The file content, re-encoded with the original encoding, should match exactly!");
    }

    /// <summary>
    /// A malformed or non-XML existing NFO is skipped with a warning instead of throwing, and the
    /// broken file is left untouched on disk
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterMalformedExistingNfoSkips()
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        const string originalContent = "<movie><title>Unterminated";

        await File.WriteAllTextAsync(nfoPath, originalContent, _testContext.CancellationToken);

        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Heat",
                       Watch = new WatchInfo
                               {
                                   Watched = true,
                                   PlayCount = 1
                               }
                   };

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);
        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "A malformed existing NFO must be skipped rather than throwing!");
        Assert.AreEqual(originalContent, content, "A malformed existing NFO must be left untouched on disk!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind when the existing NFO could not be parsed!");
    }

    /// <summary>
    /// An existing NFO larger than the size bound is skipped without being parsed: the outcome is Skipped,
    /// the file stays byte for byte unchanged, no temp file remains and exactly one warning with the oversized text is logged
    /// </summary>
    /// <param name="utf16">Whether the file is UTF-16 LE with a byte order mark instead of UTF-8 without one</param>
    /// <param name="fileLength">Exact length of the file in bytes</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC2")]
    [DataRow(false, 1_048_577, DisplayName = "UTF-8 without BOM, 1,048,577 bytes")]
    [DataRow(true, 1_048_578, DisplayName = "UTF-16 LE with BOM, 1,048,578 bytes")]
    [DataRow(false, 4_194_304, DisplayName = "UTF-8 without BOM, 4 MiB")]
    public async Task NfoWriterExistingNfoOverSizeBoundSkips(bool utf16, int fileLength)
    {
        var logger = new RecordingNfoWriterLogger();
        var writer = CreateWriter(createMissing: false, logger: logger);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        var originalBytes = CreateNfoBytes(utf16, fileLength);

        await File.WriteAllBytesAsync(nfoPath, originalBytes, _testContext.CancellationToken);

        Assert.AreEqual(fileLength, new FileInfo(nfoPath).Length, "The fixture must have the exact byte length under test!");

        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Heat",
                       Watch = new WatchInfo
                               {
                                   Watched = true,
                                   PlayCount = 1
                               }
                   };

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);
        var bytes = await File.ReadAllBytesAsync(nfoPath, _testContext.CancellationToken);
        var expectedMessage = $"Skipping oversized NFO {Path.GetFullPath(nfoPath)}: existing file is larger than 1048576 bytes";

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "An existing NFO over the size bound must be skipped!");
        Assert.IsTrue(originalBytes.AsSpan().SequenceEqual(bytes), "An oversized existing NFO must be left untouched on disk!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind for an oversized existing NFO!");
        Assert.HasCount(1, logger.Entries, "Exactly one log entry is expected for an oversized existing NFO!");
        Assert.AreEqual(LogLevel.Warning, logger.Entries[0].Level, "The oversized NFO entry must be a warning!");
        Assert.AreEqual(expectedMessage, logger.Entries[0].Message, "The warning must carry the exact oversized text with the full target path!");
    }

    /// <summary>
    /// An existing NFO of exactly the size bound is read and updated as before
    /// </summary>
    /// <param name="utf16">Whether the file is UTF-16 LE with a byte order mark instead of UTF-8 without one</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    [DataRow(false, DisplayName = "UTF-8 without BOM, 1,048,576 bytes")]
    [DataRow(true, DisplayName = "UTF-16 LE with BOM, 1,048,576 bytes")]
    public async Task NfoWriterExistingNfoAtSizeBoundUpdates(bool utf16)
    {
        const int fileLength = 1_048_576;
        var logger = new RecordingNfoWriterLogger();
        var writer = CreateWriter(createMissing: false, logger: logger);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        await File.WriteAllBytesAsync(nfoPath, CreateNfoBytes(utf16, fileLength), _testContext.CancellationToken);

        Assert.AreEqual(fileLength, new FileInfo(nfoPath).Length, "The fixture must have the exact byte length under test!");

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, CancellationToken.None);
        var encoding = CreateEncodingWithBom(utf16 ? Encoding.Unicode.CodePage : Encoding.UTF8.CodePage, emitBom: utf16);
        var content = encoding.GetString(await File.ReadAllBytesAsync(nfoPath, _testContext.CancellationToken));

        Assert.AreEqual(NfoWriteOutcome.Updated, outcome, "An existing NFO of exactly the size bound must be updated!");
        Assert.Contains("<watched>true</watched>", content, "The watched flag must be written into the NFO at the size bound!");
        Assert.Contains("<playcount>1</playcount>", content, "The play count must be written into the NFO at the size bound!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind after the update!");
        Assert.AreEqual(0, logger.Entries.Count(entry => entry.Level == LogLevel.Warning), "No warning is expected for an NFO at the size bound!");
    }

    /// <summary>
    /// A target that is a symbolic link to a character device is not opened and is skipped with the
    /// non-regular warning, whether or not missing NFOs are created
    /// </summary>
    /// <param name="devicePath">Device the symbolic link points to</param>
    /// <param name="createMissing">Whether the writer creates missing NFOs</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    [OSCondition(OperatingSystems.Linux)]
    [DataRow("/dev/null", true, DisplayName = "Link to /dev/null, creating missing NFOs")]
    [DataRow("/dev/zero", false, DisplayName = "Link to /dev/zero, not creating missing NFOs")]
    public async Task NfoWriterExistingNfoLinkedToDeviceSkips(string devicePath, bool createMissing)
    {
        var logger = new RecordingNfoWriterLogger();
        var writer = CreateWriter(createMissing: createMissing, logger: logger);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        File.CreateSymbolicLink(nfoPath, devicePath);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, CancellationToken.None);

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "A device target must be skipped!");
        Assert.AreEqual(devicePath, new FileInfo(nfoPath).LinkTarget, "The target must still be the symbolic link!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind for a device target!");
        AssertNonRegularWarning(logger, nfoPath);
    }

    /// <summary>
    /// A target that is a FIFO is not opened (which would block until a writer appears) and is skipped with
    /// the non-regular warning, and it stays a FIFO
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    [OSCondition(OperatingSystems.Linux)]
    public async Task NfoWriterExistingNfoFifoSkips()
    {
        var logger = new RecordingNfoWriterLogger();
        var writer = CreateWriter(createMissing: true, logger: logger);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        CreateFifo(nfoPath);

        var outcome = await WriteWithHangGuardAsync(writer, moviePath, nfoPath, FileAccess.Write, "The write blocked on the FIFO instead of skipping it!");

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "A FIFO target must be skipped!");
        Assert.AreEqual("fifo", ReadFileType(nfoPath), "The target entry must still be a FIFO!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind for a FIFO target!");
        AssertNonRegularWarning(logger, nfoPath);
    }

    /// <summary>
    /// A target that is a socket is skipped with the non-regular warning and stays a socket
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    [OSCondition(OperatingSystems.Linux)]
    public async Task NfoWriterExistingNfoSocketSkips()
    {
        var logger = new RecordingNfoWriterLogger();
        var writer = CreateWriter(createMissing: true, logger: logger);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

        socket.Bind(new UnixDomainSocketEndPoint(nfoPath));

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, CancellationToken.None);

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "A socket target must be skipped!");
        Assert.AreEqual("socket", ReadFileType(nfoPath), "The target entry must still be a socket!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind for a socket target!");
        AssertNonRegularWarning(logger, nfoPath);
    }

    /// <summary>
    /// A target that is a symbolic link to a regular file is updated as before
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC2")]
    [OSCondition(OperatingSystems.Linux)]
    public async Task NfoWriterExistingNfoLinkedToRegularFileUpdates()
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        var realPath = Path.Combine(_tempDirectory, "real.nfo");

        await File.WriteAllTextAsync(realPath, "<movie><title>Heat</title></movie>", _testContext.CancellationToken);
        File.CreateSymbolicLink(nfoPath, realPath);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, CancellationToken.None);

        Assert.AreEqual(NfoWriteOutcome.Updated, outcome, "A link to a regular file must be updated!");

        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);

        Assert.Contains("<watched>true</watched>", content, "The watched flag must be written through the link!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind after the update!");
    }

    /// <summary>
    /// A target whose file type cannot be read (a dangling symbolic link) fails the write with an I/O
    /// exception that names the target and the system error, and nothing is logged or created
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC3")]
    [OSCondition(OperatingSystems.Linux)]
    public async Task NfoWriterExistingNfoDanglingLinkThrows()
    {
        var logger = new RecordingNfoWriterLogger();
        var writer = CreateWriter(createMissing: true, logger: logger);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        File.CreateSymbolicLink(nfoPath, Path.Combine(_tempDirectory, "missing.nfo"));

        var exception = await Assert.ThrowsExactlyAsync<IOException>(() => writer.WriteAsync(CreateWatchedMovie(), moviePath, CancellationToken.None));
        var expectedMessage = $"Could not read the file type of '{Path.GetFullPath(nfoPath)}': {Marshal.GetPInvokeErrorMessage(2)}";

        Assert.AreEqual(expectedMessage, exception.Message, "The message must name the target and carry the system error text!");
        Assert.IsNotNull(new FileInfo(nfoPath).LinkTarget, "The target must still be the symbolic link!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind!");
        Assert.IsEmpty(logger.Entries, "No log entry is expected when the file type cannot be read!");
    }

    /// <summary>
    /// An existing NFO whose document type declaration declares an external entity pointing at a readable
    /// file is skipped and left untouched, and the referenced file's content never reaches the target
    /// </summary>
    /// <param name="template">NFO content with the placeholder "{url}" for the URL of the referenced file</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    [DataRow("<!DOCTYPE movie [<!ENTITY x SYSTEM '{url}'>]><movie><title>&x;</title></movie>", DisplayName = "General entity referenced in an element")]
    [DataRow("<!DOCTYPE movie [<!ENTITY % p SYSTEM '{url}'> %p;]><movie><title>Heat</title></movie>", DisplayName = "Parameter entity referenced in the DTD")]
    [DataRow("<!DOCTYPE movie SYSTEM '{url}'><movie><title>Heat</title></movie>", DisplayName = "External DTD subset")]
    public async Task NfoWriterExistingNfoWithExternalEntitySkips(string template)
    {
        const string marker = "PJF-EXTERNAL-ENTITY-MARKER";
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        var referencedPath = Path.Combine(_tempDirectory, "referenced.txt");

        await File.WriteAllTextAsync(referencedPath, marker, _testContext.CancellationToken);

        var originalContent = template.Replace("{url}", new Uri(referencedPath).AbsoluteUri, StringComparison.Ordinal);

        await File.WriteAllTextAsync(nfoPath, originalContent, _testContext.CancellationToken);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, CancellationToken.None);
        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "An existing NFO with an external entity must be skipped!");
        Assert.AreEqual(originalContent, content, "An existing NFO with an external entity must be left untouched on disk!");
        Assert.DoesNotContain(marker, content, "The content of the file an external entity points at must never reach the target!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind when the existing NFO was refused!");
    }

    /// <summary>
    /// An existing NFO whose document type declaration declares nested internal entities (an entity-expansion
    /// payload) is skipped and left untouched, below and above the framework's expansion bound
    /// </summary>
    /// <param name="levels">Number of nesting levels, each referencing the level below ten times</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC2")]
    [DataRow(5, DisplayName = "5 levels, 1,000,000 characters")]
    [DataRow(8, DisplayName = "8 levels, 1,000,000,000 characters")]
    public async Task NfoWriterExistingNfoWithEntityExpansionSkips(int levels)
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        var originalContent = CreateEntityExpansionNfo(levels);

        await File.WriteAllTextAsync(nfoPath, originalContent, _testContext.CancellationToken);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, CancellationToken.None);
        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "An existing NFO with an entity-expansion payload must be skipped!");
        Assert.AreEqual(originalContent, content, "An existing NFO with an entity-expansion payload must be left untouched on disk!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind when the existing NFO was refused!");
    }

    /// <summary>
    /// An existing NFO with a document type declaration in any other form is skipped and its bytes are left
    /// untouched on disk
    /// </summary>
    /// <param name="originalContent">NFO content written to disk</param>
    /// <param name="codePage">Code page of the encoding the file is written with</param>
    /// <param name="emitBom">Whether the file is written with a byte order mark</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC3")]
    [DataRow("<!DOCTYPE movie><movie><title>Heat</title></movie>", 65001, false, DisplayName = "Bare DOCTYPE")]
    [DataRow("<!DOCTYPE movie [<!ENTITY t 'Heat'>]><movie><title>&t;</title></movie>", 65001, false, DisplayName = "Internal subset with one internal entity")]
    [DataRow("<!DOCTYPE movie PUBLIC '-//PlexToJellyfinSync//DTD Movie//EN' 'movie.dtd'><movie><title>Heat</title></movie>", 65001, false, DisplayName = "PUBLIC identifier")]
    [DataRow("<!-- prolog comment --><!DOCTYPE movie><movie><title>Heat</title></movie>", 65001, false, DisplayName = "DOCTYPE after a comment in the prolog")]
    [DataRow("<?xml version='1.0' encoding='utf-16'?><!DOCTYPE movie><movie><title>Heat</title></movie>", 1200, true, DisplayName = "DOCTYPE in UTF-16 LE with BOM")]
    public async Task NfoWriterExistingNfoWithDocumentTypeSkips(string originalContent, int codePage, bool emitBom)
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        await File.WriteAllTextAsync(nfoPath, originalContent, CreateEncodingWithBom(codePage, emitBom), _testContext.CancellationToken);

        var originalBytes = await File.ReadAllBytesAsync(nfoPath, _testContext.CancellationToken);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, CancellationToken.None);
        var bytes = await File.ReadAllBytesAsync(nfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "An existing NFO with a document type declaration must be skipped!");
        Assert.AreSequenceEqual(originalBytes, bytes, "An existing NFO with a document type declaration must be left byte for byte untouched on disk!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind when the existing NFO was refused!");
    }

    /// <summary>
    /// An existing NFO without a document type declaration that uses predefined entities and character
    /// references is still updated, and its title and other content keep the same text
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC4")]
    public async Task NfoWriterExistingNfoWithPredefinedEntitiesUpdates()
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        await File.WriteAllTextAsync(nfoPath, "<movie><title>Tom &amp; Jerry &lt;3 Caf&#233;</title><plot>Rock &amp; roll &#x2013; &quot;live&quot;</plot></movie>", _testContext.CancellationToken);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, CancellationToken.None);
        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);
        var root = XDocument.Parse(content).Root;

        Assert.AreEqual(NfoWriteOutcome.Updated, outcome, "An existing NFO with predefined entities and character references must be updated!");
        Assert.IsNotNull(root, "The updated NFO must have a root element!");
        Assert.AreEqual("Tom & Jerry <3 Café", root.Element("title")?.Value, "The title must keep the same text!");
        Assert.AreEqual("Rock & roll – \"live\"", root.Element("plot")?.Value, "Other content must keep the same text!");
        Assert.AreEqual("true", root.Element("watched")?.Value, "Watched flag should be updated!");
        Assert.AreEqual("1", root.Element("playcount")?.Value, "Play count should be updated!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind after the update!");
    }

    /// <summary>
    /// When creation is disabled and no file exists nothing is written
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterMissingFileCreationDisabledSkips()
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Heat",
                       Watch = new WatchInfo
                               {
                                   Watched = true
                               }
                   };

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "Outcome should be Skipped!");
        Assert.IsFalse(File.Exists(Path.ChangeExtension(moviePath, ".nfo")), "No NFO file should have been created!");
    }

    /// <summary>
    /// A write that fails partway through must not leave the existing NFO truncated
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterExistingNfoFailedWritePreservesContent()
    {
        var writer = CreateWriter(createMissing: false, dateTimeFormat: "'\u0001'");
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        const string originalContent = "<movie><title>Custom Title</title><watched>false</watched><playcount>0</playcount></movie>";

        await File.WriteAllTextAsync(nfoPath, originalContent, CancellationToken.None);

        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Should Not Overwrite",
                       Watch = new WatchInfo
                               {
                                   Watched = true,
                                   PlayCount = 3,
                                   LastPlayed = DateTimeOffset.Now
                               }
                   };

        await Assert.ThrowsExactlyAsync<ArgumentException>(() => writer.WriteAsync(item, moviePath, CancellationToken.None),
                                                           "A serialization failure while formatting lastplayed should surface as an exception!");

        var content = await File.ReadAllTextAsync(nfoPath, CancellationToken.None);

        Assert.AreEqual(originalContent, content, "A write that fails partway through must not truncate the existing NFO!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "A failed write must not leave a temp file behind!");
    }

    /// <summary>
    /// A temp file that cannot be deleted after a write failure does not mask the original error
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC4")]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [UnsupportedOSPlatform("windows")]
    public async Task NfoWriterTempFileCleanupFailureSurfacesOriginalError()
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        const string originalContent = "<movie><title>Custom Title</title><watched>false</watched><playcount>0</playcount></movie>";

        await File.WriteAllTextAsync(nfoPath, originalContent, CancellationToken.None);
        Directory.CreateDirectory(nfoPath + ".tmp");

        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Should Not Overwrite",
                       Watch = new WatchInfo
                               {
                                   Watched = true,
                                   PlayCount = 3
                               }
                   };

        await Assert.ThrowsExactlyAsync<UnauthorizedAccessException>(() => writer.WriteAsync(item, moviePath, CancellationToken.None),
                                                                     "A temp path that is a directory should surface the original failure!");

        var content = await File.ReadAllTextAsync(nfoPath, CancellationToken.None);

        Assert.AreEqual(originalContent, content, "A blocked temp write must not touch the existing NFO!");
        Assert.IsTrue(Directory.Exists(nfoPath + ".tmp"), "A directory at the temp path must not be removed!");
    }

    /// <summary>
    /// A FIFO at the temp path is not opened (which would block until a reader appears) but replaced, and the
    /// write finishes with its normal outcome
    /// </summary>
    /// <param name="targetExists">Whether the target NFO exists before the write</param>
    /// <param name="expectedOutcome">Outcome the write must have</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    [OSCondition(OperatingSystems.Linux)]
    [DataRow(true, NfoWriteOutcome.Updated, DisplayName = "Update")]
    [DataRow(false, NfoWriteOutcome.Created, DisplayName = "Creation")]
    public async Task NfoWriterTempPathFifoIsReplaced(bool targetExists, NfoWriteOutcome expectedOutcome)
    {
        var writer = CreateWriter(createMissing: true);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        await PrepareTargetAsync(nfoPath, targetExists);
        CreateFifo(nfoPath + ".tmp");

        var outcome = await WriteWithHangGuardAsync(writer, moviePath, nfoPath + ".tmp", FileAccess.Read, "The write blocked on the FIFO at the temp path instead of replacing it!");

        Assert.AreEqual(expectedOutcome, outcome, "A FIFO at the temp path must not change the outcome of the write!");
        Assert.AreEqual("regular file", ReadFileType(nfoPath), "The target must be a regular file, not the FIFO!");
        await AssertWrittenWithoutLeftoverAsync(nfoPath);
    }

    /// <summary>
    /// A symbolic link at the temp path is replaced: the file it points to, outside the mapped root, keeps its
    /// content, and the target does not become the link
    /// </summary>
    /// <param name="targetExists">Whether the target NFO exists before the write</param>
    /// <param name="expectedOutcome">Outcome the write must have</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC2")]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [DataRow(true, NfoWriteOutcome.Updated, DisplayName = "Update")]
    [DataRow(false, NfoWriteOutcome.Created, DisplayName = "Creation")]
    public async Task NfoWriterTempPathSymbolicLinkIsReplaced(bool targetExists, NfoWriteOutcome expectedOutcome)
    {
        var mappedRoot = Path.Combine(_tempDirectory, "media");
        var writer = CreateWriter(createMissing: true, localRoot: mappedRoot);
        var moviePath = Path.Combine(mappedRoot, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        var linkedPath = Path.Combine(_tempDirectory, "outside.txt");
        const string linkedContent = "Content outside the mapped root";

        Directory.CreateDirectory(mappedRoot);
        await PrepareTargetAsync(nfoPath, targetExists);
        await File.WriteAllTextAsync(linkedPath, linkedContent, _testContext.CancellationToken);
        File.CreateSymbolicLink(nfoPath + ".tmp", linkedPath);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, _testContext.CancellationToken);
        var contentAfterWrite = await File.ReadAllTextAsync(linkedPath, _testContext.CancellationToken);

        Assert.AreEqual(expectedOutcome, outcome, "A link at the temp path must not change the outcome of the write!");
        Assert.AreEqual(linkedContent, contentAfterWrite, "The file the link points to must keep its content!");
        await AssertWrittenWithoutLeftoverAsync(nfoPath);
    }

    /// <summary>
    /// A dangling symbolic link at the temp path is replaced, and the file it points to is not created
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC2")]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    public async Task NfoWriterTempPathDanglingLinkIsReplaced()
    {
        var mappedRoot = Path.Combine(_tempDirectory, "media");
        var writer = CreateWriter(createMissing: true, localRoot: mappedRoot);
        var moviePath = Path.Combine(mappedRoot, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        var linkedPath = Path.Combine(_tempDirectory, "missing.txt");

        Directory.CreateDirectory(mappedRoot);
        File.CreateSymbolicLink(nfoPath + ".tmp", linkedPath);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Created, outcome, "A dangling link at the temp path must not change the outcome of the write!");
        Assert.IsFalse(File.Exists(linkedPath), "The file a dangling link points to must not be created!");
        await AssertWrittenWithoutLeftoverAsync(nfoPath);
    }

    /// <summary>
    /// A leftover regular file at the temp path passes neither its content nor its file mode to a created NFO
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC3")]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [UnsupportedOSPlatform("windows")]
    public async Task NfoWriterTempPathLeftoverFileIsReplaced()
    {
        var writer = CreateWriter(createMissing: true);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        var referencePath = Path.Combine(_tempDirectory, "reference.txt");

        await File.WriteAllTextAsync(referencePath, "Reference", _testContext.CancellationToken);
        await File.WriteAllTextAsync(nfoPath + ".tmp", new string('#', 4096), _testContext.CancellationToken);
        File.SetUnixFileMode(nfoPath + ".tmp", UnixFileMode.UserRead | UnixFileMode.UserWrite);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, _testContext.CancellationToken);
        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Created, outcome, "A leftover temp file must not change the outcome of the write!");
        Assert.DoesNotContain("#", content, "The created NFO must hold nothing of the leftover!");
        Assert.AreEqual(File.GetUnixFileMode(referencePath), File.GetUnixFileMode(nfoPath), "The created NFO must have the mode of a newly created file, not the leftover's!");
        await AssertWrittenWithoutLeftoverAsync(nfoPath);
    }

    /// <summary>
    /// A failed replace of the target by the temp file deletes the temp file
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [UnsupportedOSPlatform("windows")]
    public async Task NfoWriterMoveFailureDeletesTempFile()
    {
        var writer = CreateWriter(createMissing: true);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        Directory.CreateDirectory(nfoPath);

        var item = CreateWatchedMovie();

        await Assert.ThrowsExactlyAsync<IOException>(() => writer.WriteAsync(item, moviePath, CancellationToken.None),
                                                     "A target that is a directory should make the replace fail with the original exception!");

        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "A failed replace must not leave the temp file next to the target!");
        Assert.IsTrue(Directory.Exists(nfoPath), "A failed replace must leave the target as it was!");
    }

    /// <summary>
    /// After a failed replace, the next write to the same target succeeds once the cause is removed
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [UnsupportedOSPlatform("windows")]
    public async Task NfoWriterMoveFailureRethrowsOriginalExceptionAndNextWriteSucceeds()
    {
        var writer = CreateWriter(createMissing: true);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        Directory.CreateDirectory(nfoPath);

        var item = CreateWatchedMovie();

        await Assert.ThrowsExactlyAsync<IOException>(() => writer.WriteAsync(item, moviePath, CancellationToken.None),
                                                     "A target that is a directory should make the replace fail with the original exception!");

        Directory.Delete(nfoPath);

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);
        var content = await File.ReadAllTextAsync(nfoPath, CancellationToken.None);

        Assert.AreEqual(NfoWriteOutcome.Created, outcome, "The write after the cause was removed should create the NFO!");
        Assert.Contains("<watched>true</watched>", content, "The created NFO should carry the watch state!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should remain after the successful write!");
    }

    /// <summary>
    /// Updating an existing NFO preserves its Unix file permissions
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [OSCondition(ConditionMode.Exclude, OperatingSystems.Windows)]
    [UnsupportedOSPlatform("windows")]
    public async Task NfoWriterExistingNfoUpdatePreservesFileMode()
    {
        var writer = CreateWriter(createMissing: false);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        await File.WriteAllTextAsync(nfoPath, "<movie><title>Custom Title</title><watched>false</watched><playcount>0</playcount></movie>", CancellationToken.None);
        File.SetUnixFileMode(nfoPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead);

        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Heat",
                       Watch = new WatchInfo
                               {
                                   Watched = true,
                                   PlayCount = 3
                               }
                   };

        await writer.WriteAsync(item, moviePath, CancellationToken.None);

        var mode = File.GetUnixFileMode(nfoPath);

        Assert.IsTrue(mode.HasFlag(UnixFileMode.GroupWrite), "Group write permission should survive an atomic replace so shared media volumes keep working!");
    }

    /// <summary>
    /// Concurrent writes that resolve to the same NFO target - for example the same folder shared by two Plex
    /// libraries - are serialized instead of racing on the shared temp file, which would otherwise make the
    /// losing write delete the winner's in-progress temp file and fail
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterConcurrentWritesToSameTargetNeverRace()
    {
        var writer = CreateWriter(createMissing: true);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");

        var writes = Enumerable.Range(0, 20)
                               .Select(playCount => writer.WriteAsync(new MediaItem
                                                                      {
                                                                          Kind = MediaKind.Movie,
                                                                          Title = "Heat",
                                                                          Watch = new WatchInfo
                                                                                  {
                                                                                      Watched = true,
                                                                                      PlayCount = playCount
                                                                                  }
                                                                      },
                                                                      moviePath,
                                                                      CancellationToken.None))
                               .ToArray();

        await Task.WhenAll(writes);

        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");

        Assert.IsTrue(File.Exists(nfoPath), "The NFO file should exist once every concurrent write to the same target has completed!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind once every concurrent write has completed!");

        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);

        Assert.Contains("<watched>true</watched>", content, "The resulting NFO should still contain a valid watched element!");
    }

    /// <summary>
    /// A resolved target that falls outside every configured local root is refused, even when the
    /// caller-supplied local path was not caught by the path mapper's own traversal guard
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterTargetOutsideMappedRootIsSkipped()
    {
        var mappedRoot = Path.Combine(_tempDirectory, "media");

        Directory.CreateDirectory(mappedRoot);

        var writer = CreateWriter(createMissing: true, localRoot: mappedRoot);
        var escapingPath = Path.Combine(mappedRoot, "..", "..", "etc", "cron.d", "evil.mkv");
        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Escape",
                       Watch = new WatchInfo
                               {
                                   Watched = true
                               }
                   };

        var outcome = await writer.WriteAsync(item, escapingPath, CancellationToken.None);

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "A write target outside every mapped local root must be refused!");
        Assert.IsFalse(File.Exists(Path.GetFullPath(Path.ChangeExtension(escapingPath, ".nfo"))), "No NFO file should have been created outside the mapped root!");
    }

    /// <summary>
    /// A configured local root with a trailing directory separator still accepts writes under it
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterMappedRootWithTrailingSeparatorAcceptsWrite()
    {
        var writer = CreateWriter(createMissing: true, localRoot: _tempDirectory + Path.DirectorySeparatorChar);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Heat",
                       Watch = new WatchInfo
                               {
                                   Watched = true
                               }
                   };

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);

        Assert.AreEqual(NfoWriteOutcome.Created, outcome, "A mapped root with a trailing separator should still accept writes under it!");
        Assert.IsTrue(File.Exists(Path.ChangeExtension(moviePath, ".nfo")), "NFO file should have been created!");
    }

    /// <summary>
    /// A configured local root that is the filesystem root itself still accepts writes under it
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    public async Task NfoWriterFilesystemRootMappingAcceptsWrite()
    {
        var writer = CreateWriter(createMissing: true, localRoot: Path.GetPathRoot(_tempDirectory)!);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var item = new MediaItem
                   {
                       Kind = MediaKind.Movie,
                       Title = "Heat",
                       Watch = new WatchInfo
                               {
                                   Watched = true
                               }
                   };

        var outcome = await writer.WriteAsync(item, moviePath, CancellationToken.None);

        Assert.AreEqual(NfoWriteOutcome.Created, outcome, "A mapped root that is the filesystem root should still accept writes under it!");
        Assert.IsTrue(File.Exists(Path.ChangeExtension(moviePath, ".nfo")), "NFO file should have been created!");
    }

    /// <summary>
    /// With the default strategy an existing <c>movie.nfo</c> receives the watch state and no NFO named after the video appears
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    public async Task NfoWriterExistingMovieNfoUpdatesIt()
    {
        var writer = CreateWriter(createMissing: true);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var movieNfoPath = Path.Combine(_tempDirectory, "movie.nfo");

        await File.WriteAllTextAsync(movieNfoPath, "<movie><title>Custom Title</title><watched>false</watched><playcount>0</playcount></movie>", _testContext.CancellationToken);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, _testContext.CancellationToken);
        var content = await File.ReadAllTextAsync(movieNfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Updated, outcome, "An existing movie.nfo must be updated!");
        Assert.Contains("<watched>true</watched>", content, "The watched flag must be written into movie.nfo!");
        Assert.Contains("<playcount>1</playcount>", content, "The play count must be written into movie.nfo!");
        Assert.IsFalse(File.Exists(Path.ChangeExtension(moviePath, ".nfo")), "No NFO named after the video may appear beside movie.nfo!");
    }

    /// <summary>
    /// With the default strategy an existing <c>movie.nfo</c> that already holds the watch state is left as it is
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    public async Task NfoWriterUnchangedMovieNfoSkips()
    {
        var writer = CreateWriter(createMissing: true);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var movieNfoPath = Path.Combine(_tempDirectory, "movie.nfo");
        const string originalContent = "<movie><title>Custom Title</title><watched>true</watched><playcount>1</playcount></movie>";

        await File.WriteAllTextAsync(movieNfoPath, originalContent, _testContext.CancellationToken);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, _testContext.CancellationToken);
        var content = await File.ReadAllTextAsync(movieNfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "An unchanged movie.nfo must be skipped!");
        Assert.AreEqual(originalContent, content, "An unchanged movie.nfo must not be rewritten!");
        Assert.IsFalse(File.Exists(Path.ChangeExtension(moviePath, ".nfo")), "No NFO named after the video may appear beside movie.nfo!");
    }

    /// <summary>
    /// A <c>movie.nfo</c> that was found but is removed while the write waits for its turn fails the write with an
    /// I/O error, and neither <c>movie.nfo</c> nor the NFO named after the video is created
    /// </summary>
    /// <param name="createMissing">Whether the writer creates missing NFOs</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC1")]
    [TestCategory("AC3")]
    [DataRow(true, DisplayName = "Creating missing NFOs")]
    [DataRow(false, DisplayName = "Not creating missing NFOs")]
    public async Task NfoWriterMovieNfoRemovedWhileWaitingThrows(bool createMissing)
    {
        var logger = new RecordingNfoWriterLogger();
        var writer = CreateWriter(createMissing: createMissing, logger: logger);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var videoNfoPath = Path.ChangeExtension(moviePath, ".nfo");
        var movieNfoPath = Path.Combine(_tempDirectory, "movie.nfo");
        var waiting = new List<Task<NfoWriteOutcome>>();

        await File.WriteAllTextAsync(movieNfoPath, "<movie><title>Custom Title</title></movie>", _testContext.CancellationToken);

        // The first write logs while it holds the target lock, so the second one has found movie.nfo and waits
        logger.OnEntry = _ =>
                         {
                             logger.OnEntry = null;
                             waiting.Add(writer.WriteAsync(CreateWatchedMovie(), moviePath, _testContext.CancellationToken));
                             File.Delete(movieNfoPath);
                         };

        var first = await writer.WriteAsync(CreateWatchedMovie(), moviePath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Updated, first, "The first write must update movie.nfo!");
        Assert.HasCount(1, waiting, "The second write must have been started while the first one held its turn!");
        await Assert.ThrowsAsync<IOException>(() => waiting[0].WaitAsync(_testContext.CancellationToken),
                                              "A movie.nfo removed during the wait must fail the write with an I/O error!");
        Assert.IsFalse(File.Exists(movieNfoPath), "The removed movie.nfo must not be created again!");
        Assert.IsFalse(File.Exists(videoNfoPath), "No NFO named after the video may be created instead!");
        Assert.IsFalse(File.Exists(movieNfoPath + ".tmp"), "No temp file of movie.nfo should be left behind!");
        Assert.IsFalse(File.Exists(videoNfoPath + ".tmp"), "No temp file of the video NFO should be left behind!");
    }

    /// <summary>
    /// Writes waiting for the same missing NFO decide during their turn whether it exists, so exactly one creates it
    /// and the other one updates it
    /// </summary>
    /// <param name="videoFileName">File name of the video</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC2")]
    [DataRow("Heat (1995).mkv", DisplayName = "Video named after the movie")]
    [DataRow("movie.mkv", DisplayName = "Video named movie, so both candidates are movie.nfo")]
    public async Task NfoWriterWaitingWritersToMissingNfoCreateItOnce(string videoFileName)
    {
        var logger = new RecordingNfoWriterLogger();
        var writer = CreateWriter(createMissing: true, logger: logger);
        var moviePath = Path.Combine(_tempDirectory, videoFileName);
        var nfoPath = Path.ChangeExtension(moviePath, ".nfo");
        var waiting = new List<Task<NfoWriteOutcome>>();

        await File.WriteAllTextAsync(nfoPath, "<movie><title>Custom Title</title></movie>", _testContext.CancellationToken);

        // The first write logs while it holds the target lock, so both further writes find no NFO and wait
        logger.OnEntry = _ =>
                         {
                             logger.OnEntry = null;
                             File.Delete(nfoPath);
                             waiting.Add(writer.WriteAsync(CreateMovieWithPlayCount(2), moviePath, _testContext.CancellationToken));
                             waiting.Add(writer.WriteAsync(CreateMovieWithPlayCount(3), moviePath, _testContext.CancellationToken));
                         };

        var first = await writer.WriteAsync(CreateWatchedMovie(), moviePath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Updated, first, "The first write must update the existing NFO!");
        Assert.HasCount(2, waiting, "Both further writes must have been started while the first one held its turn!");

        var outcomes = await Task.WhenAll(waiting).WaitAsync(_testContext.CancellationToken);

        Assert.ContainsSingle(outcome => outcome == NfoWriteOutcome.Created, outcomes, "Exactly one waiting write must create the missing NFO!");
        Assert.ContainsSingle(outcome => outcome == NfoWriteOutcome.Updated, outcomes, "The other waiting write must update the created NFO!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "No temp file should be left behind!");
    }

    /// <summary>
    /// A <c>movie.nfo</c> outside every mapped local root is refused with the warning naming it and stays unchanged
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC4")]
    public async Task NfoWriterMovieNfoOutsideMappedRootIsSkipped()
    {
        var mappedRoot = Path.Combine(_tempDirectory, "media");

        Directory.CreateDirectory(mappedRoot);

        var logger = new RecordingNfoWriterLogger();
        var writer = CreateWriter(createMissing: true, localRoot: mappedRoot, logger: logger);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var movieNfoPath = Path.Combine(_tempDirectory, "movie.nfo");
        const string originalContent = "<movie><title>Custom Title</title></movie>";

        await File.WriteAllTextAsync(movieNfoPath, originalContent, _testContext.CancellationToken);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, _testContext.CancellationToken);
        var content = await File.ReadAllTextAsync(movieNfoPath, _testContext.CancellationToken);
        var expectedMessage = $"Refusing to write NFO for {moviePath}: resolved target {Path.GetFullPath(movieNfoPath)} escapes every mapped local root";

        Assert.AreEqual(NfoWriteOutcome.Skipped, outcome, "A movie.nfo outside every mapped local root must be refused!");
        Assert.HasCount(1, logger.Entries, "Exactly one log entry is expected for a refused target!");
        Assert.AreEqual(LogLevel.Warning, logger.Entries[0].Level, "The refusal must be a warning!");
        Assert.AreEqual(expectedMessage, logger.Entries[0].Message, "The warning must name the refused movie.nfo!");
        Assert.AreEqual(originalContent, content, "A movie.nfo outside the mapped root must stay unchanged!");
    }

    /// <summary>
    /// A local path with <c>..</c> segments that stays under a mapped root updates the <c>movie.nfo</c> of the normalized folder
    /// </summary>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [TestCategory("AC4")]
    public async Task NfoWriterMovieNfoBehindParentSegmentsUpdatesIt()
    {
        var writer = CreateWriter(createMissing: true);
        var moviePath = Path.Combine(_tempDirectory, "missing", "..", "Heat (1995).mkv");
        var movieNfoPath = Path.Combine(_tempDirectory, "movie.nfo");

        await File.WriteAllTextAsync(movieNfoPath, "<movie><title>Custom Title</title></movie>", _testContext.CancellationToken);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, _testContext.CancellationToken);
        var content = await File.ReadAllTextAsync(movieNfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Updated, outcome, "The movie.nfo of the normalized folder must be updated!");
        Assert.Contains("<watched>true</watched>", content, "The watched flag must be written into movie.nfo!");
        Assert.IsFalse(File.Exists(Path.Combine(_tempDirectory, "Heat (1995).nfo")), "No NFO named after the video may appear beside movie.nfo!");
    }

    /// <summary>
    /// Every item kind other than a movie gets the NFO file of its kind
    /// </summary>
    /// <param name="kind">Kind of the item</param>
    /// <param name="relativeLocalPath">Local path of the item below the temporary directory, empty for the directory itself</param>
    /// <param name="expectedFileName">File name of the NFO that must be created</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DataRow(MediaKind.Episode, "Heat S01E01.mkv", "Heat S01E01.nfo", DisplayName = "Episode")]
    [DataRow(MediaKind.Season, "", "season.nfo", DisplayName = "Season")]
    [DataRow(MediaKind.Series, "", "tvshow.nfo", DisplayName = "Series")]
    [DataRow(MediaKind.Unknown, "Heat (1995).mkv", "Heat (1995).nfo", DisplayName = "Unknown kind")]
    public async Task NfoWriterNonMovieKindCreatesItsNfo(MediaKind kind, string relativeLocalPath, string expectedFileName)
    {
        var writer = CreateWriter(createMissing: true);
        var item = new MediaItem
                   {
                       Kind = kind,
                       Title = "Heat",
                       Watch = new WatchInfo
                               {
                                   Watched = true,
                                   PlayCount = 1
                               }
                   };

        var outcome = await writer.WriteAsync(item, Path.Combine(_tempDirectory, relativeLocalPath), _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Created, outcome, "The missing NFO must be created!");
        Assert.AreSequenceEqual([Path.Combine(_tempDirectory, expectedFileName)], Directory.GetFiles(_tempDirectory), "Only the NFO of the item kind may be created!");
    }

    /// <summary>
    /// A fixed movie file name strategy creates its own NFO and leaves the NFO of the other strategy as it is
    /// </summary>
    /// <param name="strategy">Movie file name strategy</param>
    /// <param name="expectedFileName">File name of the NFO that must be created</param>
    /// <param name="otherFileName">File name of an existing NFO that must stay unchanged</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    [TestMethod]
    [DataRow(MovieNfoFilenameStrategy.MovieNfo, "movie.nfo", "Heat (1995).nfo", DisplayName = "Always movie.nfo")]
    [DataRow(MovieNfoFilenameStrategy.VideoFileName, "Heat (1995).nfo", "movie.nfo", DisplayName = "Always the video file name")]
    public async Task NfoWriterFixedMovieStrategyCreatesItsNfo(MovieNfoFilenameStrategy strategy, string expectedFileName, string otherFileName)
    {
        var writer = CreateWriter(createMissing: true, strategy: strategy);
        var moviePath = Path.Combine(_tempDirectory, "Heat (1995).mkv");
        var otherNfoPath = Path.Combine(_tempDirectory, otherFileName);
        const string originalContent = "<movie><title>Custom Title</title></movie>";

        await File.WriteAllTextAsync(otherNfoPath, originalContent, _testContext.CancellationToken);

        var outcome = await writer.WriteAsync(CreateWatchedMovie(), moviePath, _testContext.CancellationToken);
        var otherContent = await File.ReadAllTextAsync(otherNfoPath, _testContext.CancellationToken);

        Assert.AreEqual(NfoWriteOutcome.Created, outcome, "The NFO of the strategy must be created!");
        Assert.IsTrue(File.Exists(Path.Combine(_tempDirectory, expectedFileName)), "The NFO named by the strategy is missing!");
        Assert.AreEqual(originalContent, otherContent, "The NFO the strategy does not name must stay unchanged!");
    }

    /// <summary>
    /// Create a FIFO at a path with <c>mkfifo</c>
    /// </summary>
    /// <param name="path">Path of the FIFO</param>
    private static void CreateFifo(string path)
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
    private static string ReadFileType(string path)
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
    /// Assert the single non-regular warning for a target
    /// </summary>
    /// <param name="logger">Recording logger</param>
    /// <param name="nfoPath">Target path</param>
    private static void AssertNonRegularWarning(RecordingNfoWriterLogger logger, string nfoPath)
    {
        var expectedMessage = $"Skipping NFO {Path.GetFullPath(nfoPath)}: existing target is not a regular file";

        Assert.HasCount(1, logger.Entries, "Exactly one log entry is expected for a non-regular target!");
        Assert.AreEqual(LogLevel.Warning, logger.Entries[0].Level, "The entry must be a warning!");
        Assert.AreEqual(expectedMessage, logger.Entries[0].Message, "The warning must carry the exact text with the full target path!");
    }

    /// <summary>
    /// Create a watched movie item
    /// </summary>
    /// <returns>Watched movie item</returns>
    private static MediaItem CreateWatchedMovie()
    {
        return new MediaItem
               {
                   Kind = MediaKind.Movie,
                   Title = "Heat",
                   Watch = new WatchInfo
                           {
                               Watched = true,
                               PlayCount = 1
                           }
               };
    }

    /// <summary>
    /// Create a watched movie item with a given play count
    /// </summary>
    /// <param name="playCount">Play count of the item</param>
    /// <returns>Watched movie item</returns>
    private static MediaItem CreateMovieWithPlayCount(int playCount)
    {
        return new MediaItem
               {
                   Kind = MediaKind.Movie,
                   Title = "Heat",
                   Watch = new WatchInfo
                           {
                               Watched = true,
                               PlayCount = playCount
                           }
               };
    }

    /// <summary>
    /// Create the content of an NFO whose DTD nests internal entities: the innermost entity holds ten
    /// characters and every further level references the level below ten times; the title references the
    /// outermost level, which expands to ten to the power of (levels + 1) characters
    /// </summary>
    /// <param name="levels">Number of nesting levels above the innermost entity</param>
    /// <returns>NFO content without "watched" and "playcount" elements</returns>
    private static string CreateEntityExpansionNfo(int levels)
    {
        var builder = new StringBuilder("<!DOCTYPE movie [<!ENTITY e0 'aaaaaaaaaa'>");

        foreach (var level in Enumerable.Range(1, levels))
        {
            var reference = $"&e{level - 1};";

            builder.Append(CultureInfo.InvariantCulture, $"<!ENTITY e{level} '{string.Concat(Enumerable.Repeat(reference, 10))}'>");
        }

        builder.Append(CultureInfo.InvariantCulture, $"]><movie><title>&e{levels};</title></movie>");

        return builder.ToString();
    }

    /// <summary>
    /// Create an encoding for the given code page, with or without a byte order mark
    /// </summary>
    /// <param name="codePage">Code page of the encoding to create</param>
    /// <param name="emitBom">Whether the encoding should emit a byte order mark</param>
    /// <returns>Encoding matching the given code page and byte order mark setting</returns>
    private static Encoding CreateEncodingWithBom(int codePage, bool emitBom)
    {
        return codePage == Encoding.Unicode.CodePage
                   ? new UnicodeEncoding(bigEndian: false, byteOrderMark: emitBom)
                   : new UTF8Encoding(encoderShouldEmitUTF8Identifier: emitBom);
    }

    /// <summary>
    /// Create the bytes of a well-formed movie NFO of an exact length, padded with trailing whitespace
    /// </summary>
    /// <param name="utf16">Whether to encode as UTF-16 LE with a byte order mark instead of UTF-8 without one</param>
    /// <param name="fileLength">Exact length of the result in bytes</param>
    /// <returns>NFO bytes</returns>
    private static byte[] CreateNfoBytes(bool utf16, int fileLength)
    {
        const string xml = "<movie><title>Heat</title></movie>";

        Encoding encoding = utf16 ? new UnicodeEncoding(bigEndian: false, byteOrderMark: true) : new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var preambleLength = encoding.GetPreamble().Length;
        var bytesPerChar = utf16 ? 2 : 1;
        var paddingLength = ((fileLength - preambleLength) / bytesPerChar) - xml.Length;
        var text = xml + new string(' ', paddingLength);

        return [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];
    }

    /// <summary>
    /// Write a watched movie whose write opens a FIFO on a regression, and fail instead of hanging: the open
    /// blocks and never returns, so the wait is bounded; the limit is no assertion of a duration
    /// </summary>
    /// <param name="writer">Writer under test</param>
    /// <param name="moviePath">Local path of the movie</param>
    /// <param name="fifoPath">Path of the FIFO the write must not open</param>
    /// <param name="releaseAccess">Access that releases the blocked open, the opposite of the one the write asks for</param>
    /// <param name="blockedMessage">Message of the failure when the write blocks</param>
    /// <returns>Returns the outcome of the write</returns>
    private async Task<NfoWriteOutcome> WriteWithHangGuardAsync(NfoWriter writer, string moviePath, string fifoPath, FileAccess releaseAccess, string blockedMessage)
    {
        var hangLimit = TimeSpan.FromSeconds(8);
        var write = Task.Run(() => writer.WriteAsync(CreateWatchedMovie(), moviePath, CancellationToken.None), CancellationToken.None);

        try
        {
            return await write.WaitAsync(hangLimit, _testContext.CancellationToken);
        }
        catch (TimeoutException)
        {
            // Opening the other end of the FIFO releases the blocked open
            var releaser = new FileStream(fifoPath, FileMode.Open, releaseAccess, FileShare.ReadWrite);

            await releaser.DisposeAsync();

            // The released write ends before the cleanup removes its directory; its result does not matter any more
            await ((Task)write).WaitAsync(hangLimit, _testContext.CancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        throw new AssertFailedException(blockedMessage);
    }

    /// <summary>
    /// Create an unwatched NFO at the target path if the case needs an existing one
    /// </summary>
    /// <param name="nfoPath">Target path</param>
    /// <param name="targetExists">Whether the target has to exist</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    private async Task PrepareTargetAsync(string nfoPath, bool targetExists)
    {
        if (targetExists)
        {
            await File.WriteAllTextAsync(nfoPath, "<movie><title>Heat</title><watched>false</watched><playcount>0</playcount></movie>", _testContext.CancellationToken);
        }
    }

    /// <summary>
    /// Assert that the target is no symbolic link, holds the watch state of <see cref="CreateWatchedMovie"/> and
    /// that nothing is left at its temp path
    /// </summary>
    /// <param name="nfoPath">Target path</param>
    /// <returns>Returns a task representing the asynchronous operation</returns>
    private async Task AssertWrittenWithoutLeftoverAsync(string nfoPath)
    {
        var content = await File.ReadAllTextAsync(nfoPath, _testContext.CancellationToken);
        var movie = XDocument.Parse(content).Root;

        Assert.IsNull(new FileInfo(nfoPath).LinkTarget, "The target must not be a symbolic link!");
        Assert.AreEqual("true", movie?.Element("watched")?.Value, "The target must hold the new watched flag!");
        Assert.AreEqual("1", movie?.Element("playcount")?.Value, "The target must hold the new play count!");
        Assert.IsFalse(File.Exists(nfoPath + ".tmp"), "Nothing may be left at the temp path!");
    }

    /// <summary>
    /// Create an NFO writer with the given options
    /// </summary>
    /// <param name="createMissing">Whether missing files are created</param>
    /// <param name="dateTimeFormat">Optional custom date/time format used for the "lastplayed" element</param>
    /// <param name="localRoot">Local root the writer accepts targets under; defaults to the test's temp directory</param>
    /// <param name="logger">Optional logger of the writer; defaults to a null logger</param>
    /// <param name="strategy">Movie file name strategy; defaults to the one of the options</param>
    /// <returns>NFO writer</returns>
    private NfoWriter CreateWriter(bool createMissing,
                                   string? dateTimeFormat = null,
                                   string? localRoot = null,
                                   ILogger<NfoWriter>? logger = null,
                                   MovieNfoFilenameStrategy strategy = MovieNfoFilenameStrategy.PreferExistingMovieNfo)
    {
        var nfoOptions = Options.Create(new NfoOptions
                                        {
                                            DateTimeFormat = dateTimeFormat ?? new NfoOptions().DateTimeFormat,
                                            MovieFilenameStrategy = strategy
                                        });
        var syncOptions = Options.Create(new SyncOptions
                                         {
                                             CreateMissingNfo = createMissing
                                         });
        var pathMappings = Options.Create(new List<PathMapping>
                                          {
                                              new()
                                              {
                                                  Plex = "/data",
                                                  Local = localRoot ?? _tempDirectory
                                              }
                                          });

        return new NfoWriter(nfoOptions, syncOptions, pathMappings, logger ?? NullLogger<NfoWriter>.Instance);
    }

    #endregion // Methods
}