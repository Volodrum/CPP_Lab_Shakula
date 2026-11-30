using Core.Abstractions;
using Core.Domain;

namespace Core.Tests;

// Тиждень 13: перенесено з src/Core/Storage у тести. Декоратор з'явився на тижні 10, коли Api тримав
// InMemory/File-сховище як Singleton; з тижня 11 Api працює через Scoped EfBookStore, і в робочому коді
// клас ніхто не викликав. Лишився один споживач — тест паралельних POST у CatalogServiceTests, якому потрібне
// потокобезпечне сховище в пам'яті. Тому це тестовий дублер, а не частина Core.
internal sealed class SynchronizedBookStore(IBookStore inner) : IBookStore
{
    private readonly IBookStore _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private readonly Lock _sync = new(); // тести — лише net10.0, тож System.Threading.Lock доступний

    public IReadOnlyList<T> List<T>() where T : class, ILibraryEntity
    {
        lock (_sync) return _inner.List<T>(); // і InMemory, і File повертають нову копію списку
    }

    public T? GetById<T>(string id) where T : class, ILibraryEntity
    {
        lock (_sync) return _inner.GetById<T>(id);
    }

    public void Add(ILibraryEntity item)
    {
        lock (_sync) _inner.Add(item);
    }

    public void Update(ILibraryEntity item)
    {
        lock (_sync) _inner.Update(item);
    }

    public bool Remove(string id)
    {
        lock (_sync) return _inner.Remove(id);
    }

    public override string ToString() => $"{nameof(SynchronizedBookStore)} → {_inner}";
}
