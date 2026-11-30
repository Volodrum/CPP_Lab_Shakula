namespace Core.Services;

// Тиждень 11: «одна зміна каталогу за раз» в межах процесу. На тижні 10 SemaphoreSlim жив усередині CatalogService,
// і це працювало, бо сервіс був Singleton. Тепер сервіс Scoped (над Scoped DbContext), тож замок винесено в окремий
// об'єкт, який Api реєструє як Singleton і віддає кожному екземпляру CatalogService.
// Між процесами (два запущені Api над одним app.db) порядок гарантує вже БД: унікальний індекс + транзакція.
// Тиждень 13 (CA1001): замок володіє SemaphoreSlim, тож сам IDisposable. Singleton у DI звільняє контейнер
// під час зупинки Api; у тестах Core і в Cli gate живе стільки ж, скільки процес.
public sealed class CatalogWriteGate : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task<IDisposable> EnterAsync(CancellationToken ct = default)
    {
        await _semaphore.WaitAsync(ct);
        return new Releaser(_semaphore);
    }

    public void Dispose() => _semaphore.Dispose();

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        private SemaphoreSlim? _semaphore = semaphore;

        public void Dispose() => Interlocked.Exchange(ref _semaphore, null)?.Release();
    }
}
