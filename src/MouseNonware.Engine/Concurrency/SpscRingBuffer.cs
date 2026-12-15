namespace MouseNonware.Engine.Concurrency;

/// <summary>
/// Fila circular de tamanho fixo para UM produtor e UM consumidor (SPSC), sem locks.
/// </summary>
/// <remarks>
/// <para>
/// Uso no app: o hook (produtor) publica cada evento para a janela de diagnóstico (consumidor).
/// O hook não pode esperar um lock, então esta fila nunca bloqueia: se estiver cheia,
/// o item novo é descartado e contado em <see cref="DroppedCount"/>.
/// </para>
/// <para>
/// Como funciona sem lock: só o produtor escreve <c>_head</c> e só o consumidor escreve
/// <c>_tail</c>. <see cref="Volatile.Write(ref long, long)"/> garante que o item é gravado
/// no array ANTES de o outro lado enxergar o novo índice (barreira de memória).
/// </para>
/// </remarks>
public sealed class SpscRingBuffer<T>
    where T : struct
{
    private readonly T[] _items;
    private readonly long _mask;
    private long _head; // próxima posição a escrever (só o produtor altera)
    private long _tail; // próxima posição a ler (só o consumidor altera)
    private long _dropped;

    /// <param name="capacity">Tamanho; precisa ser potência de 2 (permite usar &amp; em vez de %).</param>
    public SpscRingBuffer(int capacity)
    {
        if (capacity < 2 || (capacity & (capacity - 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "A capacidade precisa ser potência de 2.");
        }

        _items = new T[capacity];
        _mask = capacity - 1;
    }

    public int Capacity => _items.Length;

    /// <summary>Quantos itens foram descartados por a fila estar cheia.</summary>
    public long DroppedCount => Interlocked.Read(ref _dropped);

    /// <summary>Somente o produtor chama.</summary>
    public bool TryWrite(in T item)
    {
        long head = _head;
        long tail = Volatile.Read(ref _tail);
        if (head - tail >= _items.Length)
        {
            Interlocked.Increment(ref _dropped);
            return false;
        }

        _items[head & _mask] = item;
        Volatile.Write(ref _head, head + 1); // publica o item para o consumidor
        return true;
    }

    /// <summary>Somente o consumidor chama.</summary>
    public bool TryRead(out T item)
    {
        long tail = _tail;
        long head = Volatile.Read(ref _head);
        if (tail == head)
        {
            item = default;
            return false;
        }

        item = _items[tail & _mask];
        Volatile.Write(ref _tail, tail + 1); // libera a posição para o produtor
        return true;
    }
}
