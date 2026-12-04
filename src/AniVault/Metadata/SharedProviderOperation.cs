namespace AniVault.Metadata;

/// <summary>Shares one active provider operation. Each caller cancels its own wait.</summary>
internal sealed class SharedProviderOperation<TKey, TResult> where TKey : notnull
{
    private sealed class Flight
    {
        public CancellationTokenSource Stop { get; } = new();
        public Task<TResult> Task { get; set; } = null!;
        public int Waiters { get; set; }
    }

    private readonly Dictionary<TKey, Flight> _flights = new();

    public async Task<TResult> RunAsync(TKey key, Func<CancellationToken, Task<TResult>> execute, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Flight flight;
        lock (_flights)
        {
            if (!_flights.TryGetValue(key, out flight!))
            {
                flight = new Flight();
                var token = flight.Stop.Token;
                flight.Task = Task.Run(() => execute(token), token);
                _flights.Add(key, flight);
            }
            flight.Waiters++;
        }

        try
        {
            return await flight.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            var retire = false;
            lock (_flights)
            {
                if (--flight.Waiters == 0)
                {
                    _flights.Remove(key);
                    retire = true;
                }
            }
            if (retire)
            {
                _ = RetireAsync(flight);
            }
        }
    }

    private static async Task RetireAsync(Flight flight)
    {
        using var stop = flight.Stop;
        try { await stop.CancelAsync().ConfigureAwait(false); }
        catch (AggregateException) { }
        try { await flight.Task.ConfigureAwait(false); }
        catch (Exception) { /* Observe failures after all callers have canceled. */ }
    }
}
