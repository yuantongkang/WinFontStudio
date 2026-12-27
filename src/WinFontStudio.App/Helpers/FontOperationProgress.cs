using WinFontStudio.Core.Models;

namespace WinFontStudio.App.Helpers;

// Progress<T> queues UI callbacks. Decide whether cancellation won before the worker writes to Windows.
internal sealed class FontOperationProgress(Action<OperationProgress> update) : Progress<OperationProgress>(update), IDisposable
{
    private const int Running = 0, Cancelling = 1, Writing = 2;
    private readonly CancellationTokenSource _source = new();
    private int _state;

    public CancellationToken Token => _source.Token;
    public bool HasStartedWriting => Volatile.Read(ref _state) == Writing;

    public bool TryCancel()
    {
        if (Interlocked.CompareExchange(ref _state, Cancelling, Running) != Running) return false;
        _source.Cancel();
        return true;
    }

    protected override void OnReport(OperationProgress value)
    {
        if (!value.CanCancel && Interlocked.CompareExchange(ref _state, Writing, Running) == Cancelling)
            throw new OperationCanceledException(Token);
        base.OnReport(value);
    }

    public void Dispose() => _source.Dispose();
}
