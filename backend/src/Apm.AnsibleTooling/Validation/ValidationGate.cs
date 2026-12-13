namespace Apm.AnsibleTooling.Validation;

/// <summary>
/// At most <c>Tooling:MaxConcurrentValidations</c> validations at a time (ansible-integration.md §7.2); a request waits
/// up to 10 s for a slot, otherwise the endpoint answers 503. <c>/v1/module-docs</c> is not limited.
/// </summary>
public sealed class ValidationGate(int maxConcurrent, TimeSpan wait) : IDisposable
{
    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim _slots = new(maxConcurrent, maxConcurrent);

    public TimeSpan Wait { get; } = wait;

    /// <summary>A slot to dispose when the validation is done, or <c>null</c> when none became free within <see cref="Wait"/>.</summary>
    public async Task<IDisposable?> TryEnterAsync(CancellationToken cancellationToken) =>
        await _slots.WaitAsync(Wait, cancellationToken) ? new Slot(_slots) : null;

    public void Dispose() => _slots.Dispose();

    private sealed class Slot(SemaphoreSlim slots) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                slots.Release();
            }
        }
    }
}
