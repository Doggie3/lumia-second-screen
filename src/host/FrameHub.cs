namespace LumiaSecondScreen;

/// <summary>Fans the newest JPEG out to any number of long-lived MJPEG connections.</summary>
internal sealed class FrameHub
{
    private sealed class Waiter
    {
        public Waiter(long after) => After = after;
        public long After { get; }
        public TaskCompletionSource<FramePacket> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly object _gate = new();
    private readonly List<Waiter> _waiters = new();
    private FramePacket? _latest;

    public FramePacket? Latest
    {
        get { lock (_gate) return _latest; }
    }

    public void Publish(FramePacket packet)
    {
        List<Waiter> ready;
        lock (_gate)
        {
            _latest = packet;
            ready = new List<Waiter>();
            for (int i = _waiters.Count - 1; i >= 0; i--)
            {
                if (_waiters[i].After < packet.Sequence)
                {
                    ready.Add(_waiters[i]);
                    _waiters.RemoveAt(i);
                }
            }
        }
        foreach (var waiter in ready)
        {
            waiter.Completion.TrySetResult(packet);
        }
    }

    public Task<FramePacket> WaitForNextAsync(long afterSequence, CancellationToken cancellationToken)
    {
        Waiter waiter;
        lock (_gate)
        {
            if (_latest is not null && _latest.Sequence > afterSequence)
            {
                return Task.FromResult(_latest);
            }
            waiter = new Waiter(afterSequence);
            _waiters.Add(waiter);
        }
        return WaitWithCancellationAsync(waiter, cancellationToken);
    }

    private async Task<FramePacket> WaitWithCancellationAsync(Waiter waiter, CancellationToken cancellationToken)
    {
        using (cancellationToken.Register(() =>
        {
            lock (_gate) _waiters.Remove(waiter);
            waiter.Completion.TrySetCanceled(cancellationToken);
        }))
        {
            return await waiter.Completion.Task.ConfigureAwait(false);
        }
    }

    public void CancelWaiters()
    {
        List<Waiter> all;
        lock (_gate)
        {
            all = new List<Waiter>(_waiters);
            _waiters.Clear();
        }
        foreach (var waiter in all) waiter.Completion.TrySetCanceled();
    }
}
