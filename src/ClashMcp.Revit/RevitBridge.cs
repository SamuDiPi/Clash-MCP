using System.Collections.Concurrent;
using Autodesk.Revit.UI;

namespace ClashMcp.Revit;

/// <summary>
/// The Revit API may be called only from Revit's own thread, when Revit allows it. Requests
/// arrive on pipe threads: this queues the work, asks Revit to run it, and makes the caller wait.
/// Revit serves the request when it is idle, so a call waits while a dialog or a command is open.
/// </summary>
public sealed class RevitBridge : IExternalEventHandler
{
    readonly ConcurrentQueue<Action<UIApplication>> _queue = new();
    readonly ExternalEvent _event;
    readonly int _revitThread = Environment.CurrentManagedThreadId;

    /// <summary>Must be created on Revit's thread, during start-up.</summary>
    public RevitBridge() => _event = ExternalEvent.Create(this);

    UIApplication? _inside;

    /// <summary>
    /// For code that already runs on Revit's thread inside a command: until the result is
    /// disposed, work is run directly instead of being queued.
    /// </summary>
    public IDisposable Enter(UIApplication app)
    {
        _inside = app;
        return new Leave(this);
    }

    sealed class Leave : IDisposable
    {
        readonly RevitBridge _bridge;
        public Leave(RevitBridge bridge) => _bridge = bridge;
        public void Dispose() => _bridge._inside = null;
    }

    public T Run<T>(Func<UIApplication, T> work)
    {
        if (Environment.CurrentManagedThreadId == _revitThread)
        {
            if (_inside is not null) return work(_inside);
            throw new InvalidOperationException("RevitBridge.Run was called from Revit's own thread: it would wait for itself.");
        }
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Enqueue(app =>
        {
            try { done.SetResult(work(app)); }
            catch (Exception e) { done.SetException(e); }
        });
        _event.Raise();
        return done.Task.GetAwaiter().GetResult();
    }

    public void Run(Action<UIApplication> work) => Run<object?>(app => { work(app); return null; });

    public void Execute(UIApplication app)
    {
        while (_queue.TryDequeue(out Action<UIApplication>? work)) work(app);
    }

    public string GetName() => "Clash-MCP";
}
