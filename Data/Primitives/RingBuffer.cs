using System;

namespace PerformanceProfiler.Data.Primitives;

/// <summary>
/// Fixed-capacity overwrite-oldest ring buffer for zero-allocation hot-path telemetry.
/// </summary>
public sealed class RingBuffer<T>
{
    private readonly T[] _items;
    private int _head;
    private int _count;

    public RingBuffer(int capacity)
    {
        if (capacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");
        _items = new T[capacity];
    }

    public int Capacity => _items.Length;
    public int Count => _count;

    public void Push(in T item)
    {
        _items[_head] = item;
        _head = (_head + 1) % _items.Length;
        if (_count < _items.Length)
            _count++;
    }

    /// <summary>0 is oldest retained entry; Count - 1 is newest.</summary>
    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
                throw new ArgumentOutOfRangeException(nameof(index));
            int start = _count == _items.Length ? _head : 0;
            return _items[(start + index) % _items.Length];
        }
    }

    public T Newest()
    {
        if (_count == 0)
            throw new InvalidOperationException("RingBuffer is empty.");
        int idx = (_head - 1 + _items.Length) % _items.Length;
        return _items[idx];
    }

    public void Clear()
    {
        Array.Clear(_items, 0, _items.Length);
        _head = 0;
        _count = 0;
    }
}
