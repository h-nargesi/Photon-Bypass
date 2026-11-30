namespace PhotonBypass.ServerBridge;

public class ResourceSynchronization
{
    private readonly SemaphoreSlim manager = new(1);
    private readonly Dictionary<string, SemaphoreSlim> resources = [];

    /// <summary>
    /// One holder at a time for <paramref name="name"/>.
    /// <paramref name="wait"/> bounds how long a caller queues; on expiry the
    /// semaphore is left for whoever already holds it.
    /// </summary>
    public async Task<Token> GetToken(string name, TimeSpan? wait = null)
    {
        SemaphoreSlim? semaphore;

        try
        {
            await manager.WaitAsync();

            if (!resources.TryGetValue(name, out semaphore))
            {
                resources.Add(name, semaphore = new SemaphoreSlim(1));
            }
        }
        finally
        {
            manager.Release();
        }

        if (wait is { } limit)
        {
            if (!await semaphore.WaitAsync(limit))
            {
                throw new WaitExpiredException(name);
            }
        }
        else
        {
            await semaphore.WaitAsync();
        }

        return new Token(semaphore);
    }

    public class Token(SemaphoreSlim semaphore) : IDisposable
    {
        public void Dispose()
        {
            semaphore.Release();

            GC.SuppressFinalize(this);
        }
    }

    /// <summary>The wait elapsed and this caller does not hold the token.</summary>
    public sealed class WaitExpiredException(string name) : Exception($"The token for '{name}' was not free within the wait.")
    {
        public string Name { get; } = name;
    }
}
