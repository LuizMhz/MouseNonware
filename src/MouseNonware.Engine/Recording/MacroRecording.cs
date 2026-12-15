using MouseNonware.Engine.Macros;

namespace MouseNonware.Engine.Recording;

public enum RecordedInputKind : byte
{
    KeyDown,
    KeyUp,
    MouseDown,
    MouseUp,
    Wheel,
}

/// <summary>
/// Um evento capturado durante a gravação. O hook grava estes structs numa fila sem lock;
/// a conversão em passos de macro acontece depois, fora do hook.
/// </summary>
/// <param name="VirtualKey">Código virtual da tecla (0 para eventos de mouse).</param>
/// <param name="Timestamp">Instante do <see cref="System.Diagnostics.Stopwatch"/>.</param>
public readonly record struct RecordedInput(RecordedInputKind Kind, ushort VirtualKey, MouseButton Button, long Timestamp);

/// <param name="IncludeMouse">Gravar cliques e roda (o movimento do mouse nunca é gravado).</param>
/// <param name="RecordDelays">Gravar os tempos reais entre os eventos como passos de espera.</param>
/// <param name="MinDelayMilliseconds">Esperas menores que isto são descartadas.</param>
public sealed record RecordingOptions(bool IncludeMouse = true, bool RecordDelays = true, int MinDelayMilliseconds = 1);

/// <param name="SkippedUnknownKeys">Teclas sem nome conhecido, que ficaram de fora.</param>
public sealed record RecordingResult(IReadOnlyList<MacroStep> Steps, int SkippedUnknownKeys);

/// <summary>
/// Transforma a lista bruta de eventos gravados em passos de macro editáveis.
/// </summary>
/// <remarks>
/// Limpezas feitas, nesta ordem:
/// <list type="number">
/// <item>Repetição automática do teclado (segurar uma tecla gera vários "apertou") vira um só.</item>
/// <item>"Soltou" sem "apertou" antes é descartado. Ex.: o soltar do clique no botão Gravar.</item>
/// <item>"Apertou" que nunca foi solto até o fim é descartado. Ex.: o clique no botão Parar.</item>
/// <item>Teclas sem nome no app são puladas e contadas.</item>
/// </list>
/// </remarks>
public static class MacroRecording
{
    public static RecordingResult ToSteps(IReadOnlyList<RecordedInput> events, long timestampFrequency, RecordingOptions options)
    {
        var keep = new bool[events.Count];
        var openDown = new Dictionary<(bool IsKey, int Code), int>(); // tecla/botão → índice do "apertou" aberto
        int skippedUnknown = 0;
        var unknownKeys = new HashSet<ushort>();

        for (int i = 0; i < events.Count; i++)
        {
            RecordedInput e = events[i];
            bool isMouse = e.Kind is RecordedInputKind.MouseDown or RecordedInputKind.MouseUp or RecordedInputKind.Wheel;
            if (isMouse && !options.IncludeMouse)
            {
                continue;
            }

            if (e.Kind is RecordedInputKind.KeyDown or RecordedInputKind.KeyUp)
            {
                var vk = (VirtualKey)e.VirtualKey;
                if (vk == VirtualKey.None || !Enum.IsDefined(vk))
                {
                    if (unknownKeys.Add(e.VirtualKey))
                    {
                        skippedUnknown++;
                    }

                    continue;
                }
            }

            switch (e.Kind)
            {
                case RecordedInputKind.Wheel:
                    keep[i] = true;
                    break;

                case RecordedInputKind.KeyDown or RecordedInputKind.MouseDown:
                {
                    (bool, int) id = Id(e);
                    if (!openDown.ContainsKey(id))
                    {
                        openDown[id] = i; // repetição automática (já aberto) é ignorada
                        keep[i] = true;
                    }

                    break;
                }

                default: // KeyUp ou MouseUp
                {
                    (bool, int) id = Id(e);
                    if (openDown.Remove(id))
                    {
                        keep[i] = true; // só mantém o soltar que tem par
                    }

                    break;
                }
            }
        }

        // "Apertou" que ficou aberto até o fim (ex.: clique no botão Parar): fora.
        foreach (int index in openDown.Values)
        {
            keep[index] = false;
        }

        var steps = new List<MacroStep>();
        long? previousTimestamp = null;
        for (int i = 0; i < events.Count; i++)
        {
            if (!keep[i])
            {
                continue;
            }

            RecordedInput e = events[i];
            if (options.RecordDelays && previousTimestamp is long prev)
            {
                int ms = (int)Math.Round((e.Timestamp - prev) * 1000.0 / timestampFrequency);
                if (ms >= options.MinDelayMilliseconds)
                {
                    steps.Add(new DelayStep(Math.Min(ms, MacroStep.MaxDelayMilliseconds)));
                }
            }

            previousTimestamp = e.Timestamp;
            steps.Add(e.Kind switch
            {
                RecordedInputKind.KeyDown => new KeyDownStep((VirtualKey)e.VirtualKey),
                RecordedInputKind.KeyUp => new KeyUpStep((VirtualKey)e.VirtualKey),
                RecordedInputKind.MouseDown => new MouseDownStep(e.Button),
                RecordedInputKind.MouseUp => new MouseUpStep(e.Button),
                _ => new WheelStep(e.Button),
            });
        }

        return new RecordingResult(steps, skippedUnknown);
    }

    private static (bool IsKey, int Code) Id(RecordedInput e) =>
        e.Kind is RecordedInputKind.KeyDown or RecordedInputKind.KeyUp
            ? (true, e.VirtualKey)
            : (false, (int)e.Button);
}
