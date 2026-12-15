using System.Collections.Immutable;
using System.Runtime.InteropServices;
using MouseNonware.Engine.Abstractions;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Macros;

namespace MouseNonware.Engine.Execution;

/// <summary>
/// Executa UMA ação do começo ao fim (inclusive macros com esperas).
/// </summary>
/// <remarks>
/// <para><b>Lotes:</b> passos seguidos sem espera entre eles (ex.: Ctrl↓ C↓ C↑ Ctrl↑) vão juntos
/// numa única chamada ao <see cref="IInputSender"/>, para o Windows não intercalar entrada real.</para>
/// <para><b>Nada fica preso:</b> o executor lembra quais teclas e botões a macro apertou e ainda
/// não soltou. No fim (normal, por erro ou por cancelamento) ele solta todos, na ordem inversa.</para>
/// </remarks>
public sealed class ActionRunner
{
    private readonly IInputSender _sender;
    private readonly IDelay _delay;
    private readonly IProcessLauncher _launcher;
    private readonly Random _random;

    /// <param name="random">Sorteio das esperas aleatórias. Em produção use <see cref="Random.Shared"/> (seguro entre threads).</param>
    public ActionRunner(IInputSender sender, IDelay delay, IProcessLauncher launcher, Random random)
    {
        _sender = sender;
        _delay = delay;
        _launcher = launcher;
        _random = random;
    }

    public Task RunAsync(InputAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        switch (action)
        {
            case KeyChordAction k:
                SendTap(k.Chord);
                return Task.CompletedTask;
            case MediaAction m:
                SendTap(KeyChord.Of(m.Key));
                return Task.CompletedTask;
            case MouseClickAction c:
                SendClick(c.Button);
                return Task.CompletedTask;
            case LaunchAction l:
                // Abrir um programa pode levar dezenas de ms; roda fora da fila para não atrasar os próximos cliques.
                return Task.Run(() => _launcher.Launch(l.Target, l.Arguments), cancellationToken);
            case DisableAction:
            case LayerAction: // aplicada pelo roteador, na thread do hook; aqui não há nada a fazer
                return Task.CompletedTask;
            case KeySequenceAction s:
                return RunSequenceAsync(s, cancellationToken);
            case MacroAction m:
                return RunStepsAsync(m.Macro.Steps, cancellationToken);
            default:
                throw new NotSupportedException($"Ação não suportada: {action.GetType().Name}");
        }
    }

    /// <summary>
    /// Aperta (sem soltar) a tecla ou o botão de uma ação que "segura junto com o botão"
    /// (<see cref="Mapping.ButtonBinding.HoldsWhilePressed"/>). Depois, chame <see cref="Release"/>.
    /// </summary>
    public void Press(InputAction action)
    {
        switch (action)
        {
            case KeyChordAction k:
            {
                // Ctrl+Shift+T: Ctrl↓ Shift↓ T↓ (a primeira metade do "toque").
                Span<SyntheticInput> buffer = stackalloc SyntheticInput[InputSequences.MaxTapLength];
                _sender.Send(buffer[..InputSequences.Tap(k.Chord, buffer)][..k.Chord.Keys.Length]);
                break;
            }

            case MouseClickAction c:
                _sender.Send([SyntheticInput.MouseDown(c.Button)]);
                break;
            default:
                throw new NotSupportedException($"A ação {action.GetType().Name} não pode ficar apertada.");
        }
    }

    /// <summary>Solta o que <see cref="Press"/> apertou, na ordem inversa.</summary>
    public void Release(InputAction action)
    {
        switch (action)
        {
            case KeyChordAction k:
            {
                // T↑ Shift↑ Ctrl↑ (a segunda metade do "toque").
                Span<SyntheticInput> buffer = stackalloc SyntheticInput[InputSequences.MaxTapLength];
                int n = InputSequences.Tap(k.Chord, buffer);
                _sender.Send(buffer[k.Chord.Keys.Length..n]);
                break;
            }

            case MouseClickAction c:
                _sender.Send([SyntheticInput.MouseUp(c.Button)]);
                break;
            default:
                throw new NotSupportedException($"A ação {action.GetType().Name} não pode ficar apertada.");
        }
    }

    private void SendTap(KeyChord chord)
    {
        Span<SyntheticInput> buffer = stackalloc SyntheticInput[InputSequences.MaxTapLength];
        _sender.Send(buffer[..InputSequences.Tap(chord, buffer)]);
    }

    private void SendClick(MouseButton button)
    {
        Span<SyntheticInput> buffer = stackalloc SyntheticInput[2];
        _sender.Send(buffer[..InputSequences.Click(button, buffer)]);
    }

    private async Task RunSequenceAsync(KeySequenceAction sequence, CancellationToken cancellationToken)
    {
        for (int i = 0; i < sequence.Chords.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (i > 0 && sequence.Gap > TimeSpan.Zero)
            {
                await _delay.DelayAsync(sequence.Gap, cancellationToken).ConfigureAwait(false);
            }

            SendTap(sequence.Chords[i]);
        }
    }

    /// <summary>
    /// Roda uma lista de passos de macro. Tudo que ficar apertado no fim (ou ao cancelar) é solto.
    /// </summary>
    public async Task RunStepsAsync(ImmutableArray<MacroStep> steps, CancellationToken cancellationToken)
    {
        using StepSession session = BeginSteps();
        await session.RunAsync(steps, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Começa uma "sessão" de passos que divide o registro do que está apertado entre várias listas
    /// (as três partes do modo Sequência). Assim um Shift apertado "ao apertar" continua apertado
    /// durante "enquanto segura" e só é solto "ao soltar" — ou no fim da sessão (Dispose), que
    /// solta o que tiver sobrado, também ao cancelar.
    /// </summary>
    public StepSession BeginSteps() => new(this);

    /// <summary>Registro compartilhado do que os passos deixaram apertado. Dispose solta tudo.</summary>
    public sealed class StepSession : IDisposable
    {
        private readonly ActionRunner _owner;
        private readonly HeldInputs _held = new();

        internal StepSession(ActionRunner owner) => _owner = owner;

        public Task RunAsync(ImmutableArray<MacroStep> steps, CancellationToken cancellationToken) =>
            _owner.RunStepsCoreAsync(steps, _held, cancellationToken);

        public void Dispose() => _owner.ReleaseAll(_held);
    }

    private async Task RunStepsCoreAsync(ImmutableArray<MacroStep> steps, HeldInputs held, CancellationToken cancellationToken)
    {
        var batch = new List<SyntheticInput>(16);
        foreach (MacroStep step in steps)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (step)
            {
                case KeyDownStep s:
                    batch.Add(SyntheticInput.KeyDown(s.Key));
                    break;
                case KeyUpStep s:
                    batch.Add(SyntheticInput.KeyUp(s.Key));
                    break;
                case MouseDownStep s:
                    batch.Add(SyntheticInput.MouseDown(s.Button));
                    break;
                case MouseUpStep s:
                    batch.Add(SyntheticInput.MouseUp(s.Button));
                    break;
                case ClickStep s:
                    batch.Add(SyntheticInput.MouseDown(s.Button));
                    batch.Add(SyntheticInput.MouseUp(s.Button));
                    break;
                case WheelStep s:
                    batch.Add(SyntheticInput.WheelStep(s.Direction));
                    break;
                case DelayStep s:
                    Flush(batch, held);
                    await _delay.DelayAsync(TimeSpan.FromMilliseconds(s.Milliseconds), cancellationToken).ConfigureAwait(false);
                    break;
                case RandomDelayStep s:
                    Flush(batch, held);
                    // Next(min, max) exclui o max; +1 deixa o intervalo inclusive.
                    int ms = _random.Next(s.MinMilliseconds, s.MaxMilliseconds + 1);
                    await _delay.DelayAsync(TimeSpan.FromMilliseconds(ms), cancellationToken).ConfigureAwait(false);
                    break;
                default:
                    throw new NotSupportedException($"Passo não suportado: {step.GetType().Name}");
            }
        }

        // O que estava no lote sem enviar (cancelado no meio) não chegou a ser apertado.
        Flush(batch, held);
    }

    /// <summary>Envia o lote acumulado e só então registra o que ficou apertado.</summary>
    private void Flush(List<SyntheticInput> batch, HeldInputs held)
    {
        if (batch.Count == 0)
        {
            return;
        }

        _sender.Send(CollectionsMarshal.AsSpan(batch));
        foreach (SyntheticInput input in batch)
        {
            held.Apply(input);
        }

        batch.Clear();
    }

    private void ReleaseAll(HeldInputs held)
    {
        if (held.Count == 0)
        {
            return;
        }

        try
        {
            _sender.Send(held.CreateReleaseSequence());
        }
        catch (Exception)
        {
            // Melhor esforço: se nem soltar funcionou (ex.: janela de administrador em foco),
            // não há o que fazer aqui, e o erro original (se houver) é o que importa.
        }
    }

    /// <summary>Teclas e botões apertados pela macro e ainda não soltos, na ordem em que foram apertados.</summary>
    private sealed class HeldInputs
    {
        private readonly List<SyntheticInput> _downs = [];

        public int Count => _downs.Count;

        public void Apply(SyntheticInput input)
        {
            switch (input.Kind)
            {
                case SyntheticInputKind.KeyDown:
                    if (!_downs.Contains(input))
                    {
                        _downs.Add(input);
                    }

                    break;
                case SyntheticInputKind.KeyUp:
                    _downs.Remove(SyntheticInput.KeyDown(input.Key));
                    break;
                case SyntheticInputKind.MouseDown:
                    if (!_downs.Contains(input))
                    {
                        _downs.Add(input);
                    }

                    break;
                case SyntheticInputKind.MouseUp:
                    _downs.Remove(SyntheticInput.MouseDown(input.Button));
                    break;
            }
        }

        public SyntheticInput[] CreateReleaseSequence()
        {
            var releases = new SyntheticInput[_downs.Count];
            for (int i = 0; i < _downs.Count; i++)
            {
                SyntheticInput down = _downs[_downs.Count - 1 - i];
                releases[i] = down.Kind == SyntheticInputKind.KeyDown
                    ? SyntheticInput.KeyUp(down.Key)
                    : SyntheticInput.MouseUp(down.Button);
            }

            _downs.Clear();
            return releases;
        }
    }
}
