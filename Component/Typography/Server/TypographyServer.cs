using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Godot;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;

namespace GodotNodeExtension.Component.Typography.Server;

/// <summary>
/// Typography server running on a dedicated background thread.
/// Supports multiple concurrent clients via the Handle model.
/// Each Handle maintains its own <see cref="TypographyEngine"/>, PreparedContent cache,
/// and resource references. Shared resources (HarfBuzzTextShaper, etc.)
/// use reference counting to avoid duplication and ensure safe cleanup.
///
/// Lifecycle: created once, runs until Shutdown() is called.
/// Modeled after Godot's built-in servers (RenderingServer, PhysicsServer).
/// <para>
/// The layout thread exists only outside the editor. A live thread whose entry point belongs to this
/// assembly keeps the assembly - and therefore the load context that owns it - reachable, which is the
/// state the editor reports as `Failed to unload assemblies` (godot#78513). In the editor the queue is
/// drained synchronously on the caller's thread instead; see <see cref="UseBackgroundThread"/>.
/// </para>
/// </summary>
public class TypographyServer : IDisposable
{
    private static readonly Lazy<TypographyServer> SInstance = new(
        () => new TypographyServer(), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>Singleton instance. Lazily created on first access.</summary>
    public static TypographyServer Instance => SInstance.Value;

    /// <summary>
    /// Inject the host's standard .NET logger factory. The server and every engine it creates use this factory
    /// for diagnostics; until this is called they use <see cref="NullLoggerFactory"/> and emit nothing. Call it
    /// before creating handles if the engine's own logger should be the injected one.
    /// </summary>
    /// <param name="loggerFactory">Factory supplied by the host.</param>
    public void ConfigureLoggerFactory(ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<TypographyServer>();
    }

    /// <summary>
    /// Stop the layout thread when the load context unloads. The thread runs a method of this assembly,
    /// and a live thread keeps its assembly - and therefore the load context that owns it - alive; that is
    /// the state the editor reports as an assembly it cannot unload (godot#78513). The lazy singleton is
    /// only touched when it was actually created, so an unload never starts a server.
    /// </summary>
    static TypographyServer()
    {
        var context = System.Runtime.Loader.AssemblyLoadContext
            .GetLoadContext(typeof(TypographyServer).Assembly);
        if (context is null) return;

        context.Unloading += _ =>
        {
            if (SInstance.IsValueCreated) SInstance.Value.Shutdown();
        };
        UnloadHookInstalled = true;
    }

    /// <summary>Whether the unload hook is registered. Test seam (the event cannot be raised in-process).</summary>
    internal static bool UnloadHookInstalled { get; private set; }

    // ── Logging ──
    private ILoggerFactory _loggerFactory = NullLoggerFactory.Instance;
    private ILogger<TypographyServer> _logger = NullLogger<TypographyServer>.Instance;

    private static readonly Action<ILogger, string, long, int, int, Exception?> LogRejectedStaleHandle =
        LoggerMessage.Define<string, long, int, int>(
            LogLevel.Warning,
            new EventId(1001, "RejectedStaleHandle"),
            "{Operation} rejected: handle {HandleId} (generation {HandleGeneration}) is not valid for the current " +
            "server generation ({ServerGeneration}). Create a new handle after a shutdown.");

    // ── Threading ──
    private Thread? _serverThread;
    private readonly ManualResetEventSlim _requestEvent = new(false);
    private volatile bool _shutdownRequested;
    private readonly Lock _drainLock = new();

    // ── Test seams for the queue and the per-request critical section ──
    // They are internal, only used by the lifecycle tests, and have no effect unless a test opts in.
    private static readonly ManualResetEventSlim WorkerTestGate = new(true);
    private static Action? _processEnteredForTests;
    private static ManualResetEventSlim? _processReleaseForTests;
    private long _executedRequests;

    internal static void PauseWorkerForTests() => WorkerTestGate.Reset();

    internal static void ResumeWorkerForTests() => WorkerTestGate.Set();

    internal static void BlockNextRequestForTests(Action entered, ManualResetEventSlim release)
    {
        _processEnteredForTests = entered;
        _processReleaseForTests = release;
    }

    internal static void ClearRequestHooksForTests()
    {
        _processEnteredForTests = null;
        _processReleaseForTests = null;
    }

    internal long ExecutedRequests => Interlocked.Read(ref _executedRequests);

    /// <summary>
    /// Whether layout runs on a dedicated background thread.
    /// <para>
    /// The editor rebuilds the project assembly on every build, and a live thread running a method of
    /// that assembly keeps the assembly - and with it the load context that owns it - reachable, so Godot
    /// reports `Failed to unload assemblies` (godot#78513). Stopping that thread from the load context's
    /// Unloading event does not help: the event only runs once the context is collectible, and the live
    /// thread is exactly what keeps it from becoming collectible. Editor previews are small, so there the
    /// queue is drained on the thread that submits the request (see
    /// <see cref="DrainQueueOnCallerThread"/>); a running game keeps the thread.
    /// </para>
    /// </summary>
    private static bool UseBackgroundThread => !ForceSynchronousDrain && !Engine.IsEditorHint();

    /// <summary>
    /// Test seam that forces the synchronous (editor-like) queue drain in a normal game process. The editor
    /// branch cannot be entered from a test, and the shutdown/restart contract is the same in both modes.
    /// </summary>
    internal static bool ForceSynchronousDrain { get; set; }

    // ── Request/result queues ──
    private readonly ConcurrentQueue<LayoutRequest> _requestQueue = new();

    // ── Handle management ──
    private long _nextHandleId;
    private long _nextRequestId;
    private readonly ConcurrentDictionary<long, HandleState> _handles = new();

    /// <summary>
    /// Bumped by every shutdown. Handles carry the generation they were created in, so a handle from a
    /// previous server life is rejected instead of silently producing no result.
    /// </summary>
    private int _generation;

    private long _rejectedRequests;

    /// <summary>Whether the server thread is running.</summary>
    public bool IsRunning => _serverThread is { IsAlive: true };

    // ── Handle lifecycle (called from main thread) ──

    /// <summary>
    /// Create a new layout handle for a client.
    /// Allocates per-handle state (TypographyEngine, caches).
    /// Thread-safe: can be called from any thread.
    /// </summary>
    /// <returns>A valid handle to use for requests.</returns>
    public LayoutHandle CreateHandle()
    {
        EnsureStarted();
        long id = Interlocked.Increment(ref _nextHandleId);
        var handle = new LayoutHandle(id, Volatile.Read(ref _generation));
        _handles[id] = new HandleState(_loggerFactory);
        return handle;
    }

    /// <summary>
    /// Release a handle and all its associated resources.
    /// Cancels any in-flight requests for this handle.
    /// After this call, the handle is invalid and must not be used.
    /// </summary>
    /// <param name="handle">The handle to release.</param>
    public void ReleaseHandle(LayoutHandle handle)
    {
        if (_handles.TryRemove(handle.Id, out var state))
        {
            state.Dispose();
        }
    }

    /// <summary>
    /// Clear the cached PreparedContent for a handle without releasing the handle.
    /// Next FullLayout will re-Prepare from scratch. Shared resources (shapers) are retained.
    /// </summary>
    /// <param name="handle">The handle whose cache to clear.</param>
    public void ClearCache(LayoutHandle handle)
    {
        if (_handles.TryGetValue(handle.Id, out var state))
        {
            state.ClearPreparedContent();
        }
    }

    /// <summary>
    /// Whether a handle can still be used with this server.
    /// <para>
    /// <see cref="LayoutHandle.IsValid"/> only means "a server assigned this handle". A released handle
    /// and every handle from before a <see cref="Shutdown"/> are stale: requests on them cannot produce
    /// a result — there is no queue left to deliver it through — so a caller that keeps using one gets
    /// silence instead of an error. Consumers must check this and create a new handle (RichTextCanvas
    /// does it on its next request).
    /// </para>
    /// </summary>
    /// <param name="handle">The handle to test.</param>
    /// <returns>True when the handle belongs to the current generation and is still registered.</returns>
    public bool IsHandleValid(in LayoutHandle handle) =>
        handle.IsValid
        && handle.Generation == Volatile.Read(ref _generation)
        && _handles.ContainsKey(handle.Id);

    /// <summary>
    /// Number of requests rejected because they arrived on a stale handle. Non-zero means a consumer
    /// kept using a handle after a shutdown; the requests used to be dropped in silence.
    /// </summary>
    public long RejectedRequests => Interlocked.Read(ref _rejectedRequests);

    /// <summary>
    /// Reject a request that arrived on a stale handle and report it once per call site. Returning 0
    /// tells the caller nothing was submitted; the alternative (a request id that never yields a result)
    /// is what made a stale handle indistinguishable from a slow layout.
    /// </summary>
    /// <param name="handle">The stale handle.</param>
    /// <param name="operation">Name of the rejected operation, for the warning.</param>
    /// <returns>Always 0, so callers can return it directly.</returns>
    private long RejectStaleHandle(in LayoutHandle handle, string operation)
    {
        Interlocked.Increment(ref _rejectedRequests);
        LogRejectedStaleHandle(
            _logger,
            operation,
            handle.Id,
            handle.Generation,
            Volatile.Read(ref _generation),
            null);

        return NotSubmitted;
    }

    /// <summary>
    /// Request id returned when a request was not submitted at all (stale handle). It is never a valid
    /// tracking id, so a caller comparing ids can tell "rejected" from "pending".
    /// </summary>
    public const long NotSubmitted = 0;

    // ── Request submission (called from main thread) ──

    /// <summary>
    /// Submit a layout request for the new Page → Column → Region → Paragraph document model.
    /// </summary>
    /// <param name="handle">Client handle.</param>
    /// <param name="document">Document to lay out.</param>
    /// <returns>Request ID for tracking.</returns>
    public long RequestDocumentLayout(LayoutHandle handle, TypographyDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (!IsHandleValid(handle))
            return RejectStaleHandle(handle, nameof(RequestDocumentLayout));

        long requestId = Interlocked.Increment(ref _nextRequestId);

        // The document path creates engines on the worker thread, so its fonts must be resolved here, on the
        // caller's thread, exactly like the legacy element stream's fonts.
        foreach (RegionLayout region in document.Regions)
        {
            foreach (ParagraphLayout paragraph in region.Paragraphs)
            {
                for (int i = 0; i < paragraph.Elements.Count; i++)
                {
                    DrawElement element = paragraph.Elements[i];
                    FontCatalog.Shared.EnsureResolved(ref element);
                    paragraph.Elements[i] = element;
                }
            }
        }

        if (_handles.TryGetValue(handle.Id, out var state))
            state.Supersede(requestId);

        _requestQueue.Enqueue(new LayoutRequest
        {
            Handle = handle,
            RequestId = requestId,
            Type = LayoutRequestType.DocumentLayout,
            Document = document,
        });
        SignalOrDrain();
        return requestId;
    }

    /// <summary>
    /// Hand a queued request to its consumer: wake the layout thread, or - in the editor, where there is
    /// none - drain the queue right here on the calling thread.
    /// </summary>
    private void SignalOrDrain()
    {
        if (UseBackgroundThread)
        {
            _requestEvent.Set();
            return;
        }

        DrainQueueOnCallerThread();
    }

    /// <summary>
    /// Process every queued request on the calling thread. Only used in the editor, where no layout thread
    /// exists (see <see cref="UseBackgroundThread"/>). The lock serializes concurrent callers - the main
    /// thread and the content-build worker - so the engine keeps its single-consumer guarantee.
    /// </summary>
    private void DrainQueueOnCallerThread()
    {
        lock (_drainLock)
        {
            while (!_shutdownRequested && _requestQueue.TryDequeue(out var request))
            {
                ProcessRequest(request);
            }
        }
    }

    // ── Result retrieval (called from main thread in _Process) ──

    /// <summary>
    /// Try to dequeue a completed layout result for the given handle.
    /// </summary>
    /// <param name="handle">The handle to check.</param>
    /// <param name="result">The dequeued result, if available.</param>
    /// <returns>True if a result was dequeued.</returns>
    public bool TryGetResult(LayoutHandle handle, out LayoutResult result)
    {
        if (_handles.TryGetValue(handle.Id, out var state))
        {
            return state.ResultQueue.TryDequeue(out result!);
        }
        result = null!;
        return false;
    }

    // ── Lifecycle ──

    /// <summary>
    /// Ensure the server thread is started. Called automatically on first CreateHandle().
    /// </summary>
    public void EnsureStarted()
    {
        // A shutdown leaves the flag set. Every later CreateHandle must reopen the server, in both the
        // threaded and the synchronous (editor) mode; the old code reset it only on the threaded path.
        _shutdownRequested = false;

        if (!UseBackgroundThread) return;
        if (_serverThread is { IsAlive: true }) return;

        lock (this)
        {
            if (_serverThread is { IsAlive: true }) return;
            _shutdownRequested = false;
            _serverThread = new Thread(ServerLoop)
            {
                Name = "TypographyServer",
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
            };
            _serverThread.Start();
        }
    }

    /// <summary>
    /// Shutdown the server thread and release ALL resources.
    /// All handles become invalid. Blocks until the thread exits.
    /// </summary>
    public void Shutdown()
    {
        // Invalidate every existing handle first: after this point a request on one is rejected loudly
        // instead of being queued into a handle table that is about to be disposed.
        Interlocked.Increment(ref _generation);

        _shutdownRequested = true;
        _requestEvent.Set();

        _serverThread?.Join(TimeSpan.FromSeconds(5));
        _serverThread = null;

        // Dispose all handle states
        foreach (var kvp in _handles)
        {
            kvp.Value.Dispose();
        }
        _handles.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Shutdown();
        GC.SuppressFinalize(this);
    }

    // ── Server thread main loop ──

    private void ServerLoop()
    {
        while (!_shutdownRequested)
        {
            WorkerTestGate.Wait();

            while (_requestQueue.TryDequeue(out var request))
            {
                if (_shutdownRequested) return;
                ProcessRequest(request);
            }

            _requestEvent.Reset();

            // Double-check after reset to avoid missed signals
            if (!_requestQueue.IsEmpty) continue;

            _requestEvent.Wait(TimeSpan.FromMilliseconds(100));
        }
    }

    private void ProcessRequest(LayoutRequest request)
    {
        if (!_handles.TryGetValue(request.Handle.Id, out var state))
        {
            // The handle was released between submission and execution. There is nobody to deliver an
            // error to, so the only honest thing left is to count it.
            Interlocked.Increment(ref _rejectedRequests);
            return;
        }

        // Serialize the whole request against release, cache clearing and the next submission. The gate is
        // also what makes "a superseded request never runs" checkable: the request id cannot change while
        // the decision is being made.
        lock (state.Gate)
        {
            if (state.IsDisposed)
                return;

            // A full layout or relayout supersedes every request submitted before it. Stream requests are
            // incremental, so they are superseded only by a newer full layout, not by one another.
            if (state.IsSuperseded(request))
                return;

            Interlocked.Increment(ref _executedRequests);
            _processEnteredForTests?.Invoke();
            _processReleaseForTests?.Wait();

            try
            {
                if (request.Type == LayoutRequestType.DocumentLayout)
                    ProcessDocumentLayout(request, state);
            }
            catch (Exception ex)
            {
                state.EnqueueResult(new LayoutResult
                {
                    Handle = request.Handle,
                    RequestId = request.RequestId,
                    Error = ex.Message,
                });
            }
        }
    }

    /// <summary>Lay out a document request and publish both the document and flattened result views.</summary>
    /// <param name="request">The document request being processed.</param>
    /// <param name="state">Handle state that receives the result.</param>
    private void ProcessDocumentLayout(LayoutRequest request, HandleState state)
    {
        if (request.Document is null)
            return;

        TypographyDocumentLayoutResult document = TypographyDocumentLayout.Layout(request.Document, _loggerFactory);
        var lines = new List<LayoutLine>();
        var elements = new List<LayoutElement>();

        if (document.FlowElements is { } flowElements)
        {
            elements.AddRange(flowElements);
            foreach (TypographyPageLayout page in document.Pages)
            {
                foreach (TypographyRegionLayout region in page.Regions)
                    lines.AddRange(region.Lines);
            }
        }
        else
        {
            foreach (TypographyPageLayout page in document.Pages)
            {
                foreach (TypographyRegionLayout region in page.Regions)
                {
                    foreach (LayoutLine line in region.Lines)
                    {
                        lines.Add(line);
                        elements.AddRange(line.Elements);
                    }
                }
            }
        }

        state.EnqueueResult(new LayoutResult
        {
            Handle = request.Handle,
            RequestId = request.RequestId,
            Elements = elements,
            Lines = lines,
            ContentSize = document.ContentSize,
            PageCount = document.Pages.Count,
            Warnings = document.Warnings,
            LineCount = lines.Count,
            ElementCount = elements.Count,
            Document = document,
        });
    }

    // ── Per-Handle state ──

    private sealed class HandleState : IDisposable
    {
        public TypographyEngine Engine { get; }
        public ConcurrentQueue<LayoutResult> ResultQueue { get; } = new();

        /// <summary>
        /// Serializes every use of the engine: request execution, cache clearing and disposal. The
        /// server thread and the main thread both reach this state, and the engine is single-writer.
        /// </summary>
        public Lock Gate { get; } = new();

        private volatile bool _disposed;
        private long _latestStructuredRequestId;

        public HandleState(ILoggerFactory loggerFactory)
        {
            Engine = new TypographyEngine(new TypographySettings(), loggerFactory);
        }

        public bool IsDisposed => _disposed;

        /// <summary>
        /// Whether a newer full layout or relayout has replaced this request. Stream requests are
        /// incremental and only lose to a newer full layout, never to one another.
        /// </summary>
        /// <param name="request">Request being considered.</param>
        /// <returns>True when the request must not run.</returns>
        public bool IsSuperseded(in LayoutRequest request) =>
            request.RequestId < Volatile.Read(ref _latestStructuredRequestId);

        public void Supersede(long requestId) =>
            Volatile.Write(ref _latestStructuredRequestId, requestId);

        public void ClearPreparedContent()
        {
            lock (Gate)
            {
                Engine.Reset();
            }
        }

        /// <summary>
        /// Publish a result, replacing any result still waiting to be read. A consumer polls once per
        /// frame and only acts on its current request id, so an older result is dead weight — and with
        /// resize storms there can be many of them in flight.
        /// </summary>
        /// <param name="result">The newest result for this handle.</param>
        public void EnqueueResult(LayoutResult result)
        {
            while (ResultQueue.TryDequeue(out _))
            {
                // Superseded results are dropped rather than queued.
            }

            ResultQueue.Enqueue(result);
        }

        public void Dispose()
        {
            lock (Gate)
            {
                if (_disposed) return;
                _disposed = true;
                Engine.Dispose();
            }
        }
    }
}
