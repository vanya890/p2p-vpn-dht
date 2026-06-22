namespace P2pVpnDht.Dht;

/// <summary>
/// XOR-метрика для Kademlia.
/// Расстояние = A XOR B, сравнивается как big-endian integer.
/// </summary>
public static class Distance
{
    /// <summary>
    /// Вычисляет XOR-расстояние между двумя NodeID.
    /// </summary>
    public static byte[] Xor(byte[] a, byte[] b)
    {
        if (a.Length != b.Length)
            throw new ArgumentException("NodeID lengths must match");

        var result = new byte[a.Length];
        Xor(a.AsSpan(), b.AsSpan(), result.AsSpan());
        return result;
    }

    /// <summary>
    /// Вычисляет XOR-расстояние без аллокации.
    /// </summary>
    public static void Xor(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, Span<byte> result)
    {
        for (int i = 0; i < a.Length; i++)
            result[i] = (byte)(a[i] ^ b[i]);
    }

    /// <summary>
    /// Сравнивает два расстояния. Возвращает &lt;0 если a &lt; b, 0 если равны, &gt;0 если a &gt; b.
    /// </summary>
    public static int Compare(byte[] a, byte[] b)
    {
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            if (a[i] != b[i])
                return a[i].CompareTo(b[i]);
        }
        return a.Length.CompareTo(b.Length);
    }

    /// <summary>
    /// Определяет индекс бакета для расстояния (0 = самый близкий, 255 = самый далёкий).
    /// </summary>
    public static int GetBucketIndex(byte[] distance)
    {
        for (int i = 0; i < distance.Length; i++)
        {
            if (distance[i] != 0)
                return (i * 8) + (31 - System.Numerics.BitOperations.LeadingZeroCount(distance[i]));
        }
        return 0;
    }
}
