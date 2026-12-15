using MouseNonware.Engine;
using MouseNonware.Engine.Abstractions;

namespace MouseNonware.Tests.Fakes;

/// <summary>IInputSender falso: grava cada lote em vez de chamar o SendInput.</summary>
public sealed class RecordingInputSender : IInputSender
{
    private readonly Lock _lock = new();
    private readonly List<SyntheticInput[]> _batches = [];
    private readonly SemaphoreSlim _signal = new(0);

    /// <summary>Se definido, cada Send espera este evento antes de gravar (para testar cancelamento).</summary>
    public ManualResetEventSlim? Gate { get; set; }

    public IReadOnlyList<SyntheticInput[]> Batches
    {
        get
        {
            lock (_lock)
            {
                return [.. _batches];
            }
        }
    }

    public void Send(ReadOnlySpan<SyntheticInput> inputs)
    {
        Gate?.Wait(TimeSpan.FromSeconds(5));
        lock (_lock)
        {
            _batches.Add(inputs.ToArray());
        }

        _signal.Release();
    }

    public async Task WaitForBatchesAsync(int count)
    {
        for (int i = 0; i < count; i++)
        {
            Assert.True(await _signal.WaitAsync(TimeSpan.FromSeconds(5)), "O executor não enviou a entrada esperada.");
        }
    }
}
