using MouseNonware.Engine.Concurrency;

namespace MouseNonware.Tests;

public class SpscRingBufferTests
{
    [Fact]
    public void ReadsInWriteOrder_AndDropsWhenFull()
    {
        var buffer = new SpscRingBuffer<int>(4);
        for (int i = 0; i < 6; i++)
        {
            buffer.TryWrite(i);
        }

        Assert.Equal(2, buffer.DroppedCount);
        var read = new List<int>();
        while (buffer.TryRead(out int value))
        {
            read.Add(value);
        }

        Assert.Equal([0, 1, 2, 3], read);
    }

    [Fact]
    public async Task ConcurrentProducerAndConsumer_PreserveOrder()
    {
        const int total = 200_000;
        var buffer = new SpscRingBuffer<int>(1024);

        Task producer = Task.Run(() =>
        {
            for (int i = 0; i < total; i++)
            {
                while (!buffer.TryWrite(i))
                {
                    Thread.SpinWait(10); // cheio: espera o consumidor (só no teste; o hook descartaria)
                }
            }
        });

        int expected = 0;
        while (expected < total)
        {
            if (buffer.TryRead(out int value))
            {
                Assert.Equal(expected++, value);
            }
        }

        await producer;
    }

    [Fact]
    public void CapacityMustBePowerOfTwo() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new SpscRingBuffer<int>(100));
}
