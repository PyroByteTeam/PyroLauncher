namespace PyroLauncher.Core;

/// <summary>
/// Decoded-image cache: the most recently used images are held strongly (so pages reopen without flicker), older ones only
/// weakly - still reused while nothing else needed the memory, otherwise freed instead of growing for the whole session.
/// </summary>
public sealed class ImageCache<T>(int capacity) where T : class
{
    private readonly object _lock = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, T Value)>> _strong = [];
    private readonly LinkedList<(string Key, T Value)> _order = new();
    private readonly Dictionary<string, WeakReference<T>> _weak = [];

    public bool TryGet(string key, out T value)
    {
        lock (_lock)
        {
            if (_strong.TryGetValue(key, out var node))
            {
                _order.Remove(node);
                _order.AddFirst(node);
                value = node.Value.Value;
                return true;
            }
            if (_weak.TryGetValue(key, out var weak))
            {
                if (weak.TryGetTarget(out var alive))
                {
                    AddStrong(key, alive);
                    value = alive;
                    return true;
                }
                _weak.Remove(key);
            }
        }
        value = null!;
        return false;
    }

    /// <summary>Caches an image as recently used.</summary>
    public void Set(string key, T value)
    {
        lock (_lock) AddStrong(key, value);
    }

    /// <summary>Caches a big image (or animation) weakly only: reused while it is alive, never kept alive by the cache.</summary>
    public void SetWeak(string key, T value)
    {
        lock (_lock)
        {
            if (_strong.Remove(key, out var node)) _order.Remove(node);
            _weak[key] = new WeakReference<T>(value);
            PruneWeak();
        }
    }

    private void AddStrong(string key, T value)
    {
        _weak.Remove(key);
        if (_strong.Remove(key, out var old)) _order.Remove(old);
        _strong[key] = _order.AddFirst((key, value));
        while (_strong.Count > capacity && _order.Last is { } last)
        {
            _order.RemoveLast();
            _strong.Remove(last.Value.Key);
            _weak[last.Value.Key] = new WeakReference<T>(last.Value.Value);
        }
        PruneWeak();
    }

    /// <summary>Drops weak entries whose image is gone, so the table itself doesn't grow forever.</summary>
    private void PruneWeak()
    {
        if (_weak.Count <= capacity * 4) return;
        foreach (var dead in _weak.Where(w => !w.Value.TryGetTarget(out _)).Select(w => w.Key).ToList()) _weak.Remove(dead);
    }
}
