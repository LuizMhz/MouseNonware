using System.Diagnostics;
using MouseNonware.Input;
using Xunit.Abstractions;

namespace MouseNonware.Input.Tests;

/// <summary>
/// Testes de INTEGRAÇÃO: usam o timer real do Windows. Medem a precisão das esperas e
/// imprimem um relatório (rode com "--logger console;verbosity=detailed" para ver).
/// </summary>
public class HighResolutionDelayTests(ITestOutputHelper output)
{
    private static readonly int[] RequestedMs = [1, 2, 5, 10, 20, 50];
    private const int Samples = 40;

    [Fact]
    public async Task Precision_IsBetterThanOneMillisecond()
    {
        using var delay = new HighResolutionDelay();
        Assert.True(delay.IsHighResolution, "Windows 10 1803+ deveria oferecer o timer de alta resolução.");
        await delay.DelayAsync(TimeSpan.FromMilliseconds(5), CancellationToken.None); // aquecimento

        output.WriteLine("HighResolutionDelay (erro = atraso em relação ao pedido)");
        foreach (int ms in RequestedMs)
        {
            Stats stats = await MeasureAsync(() => delay.DelayAsync(TimeSpan.FromMilliseconds(ms), CancellationToken.None), ms);
            output.WriteLine(stats.ToString());
            Assert.True(stats.MinErrorMs >= -0.05, $"Acordou antes do prazo em {ms} ms: {stats}");
            Assert.True(stats.MeanErrorMs < 1.0, $"Erro médio alto em {ms} ms: {stats}");
        }

        output.WriteLine("");
        output.WriteLine("Task.Delay (comparação)");
        foreach (int ms in RequestedMs)
        {
            output.WriteLine((await MeasureAsync(() => Task.Delay(ms), ms)).ToString());
        }
    }

    [Fact]
    public async Task ManyConcurrentDelays_CompleteInDeadlineOrder()
    {
        using var delay = new HighResolutionDelay();
        var order = new List<int>();
        Task[] tasks = [.. new[] { 30, 10, 20, 5, 25 }.Select(async ms =>
        {
            await delay.DelayAsync(TimeSpan.FromMilliseconds(ms), CancellationToken.None);
            lock (order)
            {
                order.Add(ms);
            }
        })];
        await Task.WhenAll(tasks);
        Assert.Equal([5, 10, 20, 25, 30], order);
    }

    [Fact]
    public async Task Cancellation_EndsTheWaitImmediately()
    {
        using var delay = new HighResolutionDelay();
        using var cts = new CancellationTokenSource();
        long start = Stopwatch.GetTimestamp();
        Task wait = delay.DelayAsync(TimeSpan.FromSeconds(10), cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(1));
    }

    private static async Task<Stats> MeasureAsync(Func<Task> wait, int requestedMs)
    {
        var errors = new List<double>(Samples);
        for (int i = 0; i < Samples; i++)
        {
            long start = Stopwatch.GetTimestamp();
            await wait();
            errors.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds - requestedMs);
        }

        errors.Sort();
        return new Stats(requestedMs, errors.Average(), errors[0], errors[^1], errors[(int)(errors.Count * 0.95) - 1]);
    }

    private sealed record Stats(int RequestedMs, double MeanErrorMs, double MinErrorMs, double MaxErrorMs, double P95ErrorMs)
    {
        public override string ToString() =>
            $"  pedido {RequestedMs,3} ms → erro médio {MeanErrorMs,6:0.000} ms · p95 {P95ErrorMs,6:0.000} ms · mín {MinErrorMs,6:0.000} · máx {MaxErrorMs,6:0.000}";
    }
}
