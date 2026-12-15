using System.Text.Json;
using System.Text.Json.Nodes;
using MouseNonware.Engine;
using MouseNonware.Engine.Actions;

namespace MouseNonware.Storage;

/// <summary>
/// Formato 2 → 3 (Fase 5): o modo de repetição sai da regra do botão e vai para a macro.
/// </summary>
/// <remarks>
/// <para>No formato 2, cada regra dizia "uma vez", "repetir enquanto segura" ou "alternar". No 3,
/// quem diz é a macro. A conversão mantém o comportamento de cada botão:</para>
/// <list type="bullet">
/// <item>Macro usada com um modo só: a macro ganha esse modo.</item>
/// <item>Macro usada com modos diferentes (ex.: "uma vez" num botão e "repetir" em outro): a
/// original fica com "uma vez" e nasce uma cópia "Nome (repetir)" para os botões que repetiam.</item>
/// <item>Tecla, sequência, clique ou mídia que repetia: vira uma macro de um passo com o modo
/// (ex.: "Repetir Ctrl+C"), porque no formato 3 a repetição só existe em macros.</item>
/// <item>Abrir programa que repetia: passa a abrir uma vez (repetir abrir não faz sentido).</item>
/// </list>
/// <para>Usos em que o modo nunca valia (combinações, roda, clique curto/longo) não mudam.</para>
/// </remarks>
internal static class MacroModeMigration
{
    private const int DefaultInterval = 100;

    /// <summary>Converte as regras dos perfis e as macros (ambas as listas são alteradas no lugar).</summary>
    public static void Migrate(JsonArray profiles, JsonArray macros, List<string> notes)
    {
        var macroByName = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonObject macro in macros.OfType<JsonObject>())
        {
            macroByName.TryAdd(ReadString(macro, "name")?.Trim() ?? "", macro);
        }

        // Usos de cada macro em regras em que o modo vale: nome → (modo, intervalo) → regras.
        var usages = new Dictionary<string, Dictionary<ModeKey, List<JsonObject>>>(StringComparer.OrdinalIgnoreCase);
        var generated = new Dictionary<string, string>(StringComparer.Ordinal); // conteúdo → nome da macro criada
        var converted = new List<string>();
        var launchesOnce = 0;

        foreach (JsonObject binding in Bindings(profiles))
        {
            int? interval = ReadInt(ConfigMigrations.Take(binding, "repeatIntervalMs"));
            string? mode = ReadString(binding, "mode")?.Trim().ToLowerInvariant();
            bool repeats = mode is "repeatwhileheld" or "toggle";

            if (ConfigMigrations.Find(binding, "whileHeld") is not null)
            {
                // Combinação: sempre foi "uma vez" (o modo já era ignorado com um aviso).
                if (repeats)
                {
                    ConfigMigrations.Take(binding, "mode");
                }

                continue;
            }

            if (IsWheel(ReadString(binding, "button")) || mode is not (null or "once" or "repeatwhileheld" or "toggle"))
            {
                continue; // roda (só aceita "uma vez"), curto/longo ou modo inválido: nada a converter
            }

            if (ConfigMigrations.Find(binding, "action") is not JsonObject action)
            {
                continue;
            }

            var key = new ModeKey(repeats ? mode! : "once", repeats ? interval ?? DefaultInterval : 0);
            string type = ReadString(action, "type")?.Trim().ToLowerInvariant() ?? "";
            if (type == "macro")
            {
                string name = ReadString(action, "macro")?.Trim() ?? "";
                if (!usages.TryGetValue(name, out Dictionary<ModeKey, List<JsonObject>>? byMode))
                {
                    usages[name] = byMode = [];
                }

                if (!byMode.TryGetValue(key, out List<JsonObject>? list))
                {
                    byMode[key] = list = [];
                }

                list.Add(binding);
                continue;
            }

            if (!repeats)
            {
                continue;
            }

            ConfigMigrations.Take(binding, "mode");
            if (TryConvertToSteps(action, out JsonArray? steps, out string? label))
            {
                var macro = new JsonObject
                {
                    ["name"] = "",
                    ["mode"] = mode == "toggle" ? "toggle" : "repeatWhileHeld",
                    ["repeatIntervalMs"] = key.Interval,
                    ["steps"] = steps,
                };
                string content = $"{macro["mode"]}|{key.Interval}|{steps.ToJsonString()}";
                if (!generated.TryGetValue(content, out string? macroName))
                {
                    string wanted = (mode == "toggle" ? "Ligar/desligar " : "Repetir ") + label;
                    macroName = UniqueName(wanted, macroByName.Keys);
                    macro["name"] = macroName;
                    macros.Add(macro);
                    macroByName[macroName] = macro;
                    generated[content] = macroName;
                    converted.Add(macroName);
                }

                binding["action"] = new JsonObject { ["type"] = "macro", ["macro"] = macroName };
            }
            else if (type == "launch")
            {
                launchesOnce++;
            }

            // disable e layer: o modo nunca fez diferença; só sai do arquivo.
        }

        foreach ((string name, Dictionary<ModeKey, List<JsonObject>> byMode) in usages)
        {
            if (!macroByName.TryGetValue(name, out JsonObject? original))
            {
                // Macro inexistente: a regra já dava erro; só tira o modo antigo.
                foreach (JsonObject binding in byMode.Values.SelectMany(b => b))
                {
                    ConfigMigrations.Take(binding, "mode");
                }

                continue;
            }

            // A original fica com "uma vez" se for usada assim; senão, com o primeiro modo encontrado.
            ModeKey owner = byMode.Keys.FirstOrDefault(k => k.Mode == "once", byMode.Keys.First());
            ApplyMode(original, owner);
            foreach ((ModeKey key, List<JsonObject> bindings) in byMode)
            {
                string target = name;
                if (key != owner)
                {
                    bool sameModeTwice = byMode.Keys.Count(k => k.Mode == key.Mode) > 1;
                    string suffix = (key.Mode == "toggle" ? "ligar/desligar" : "repetir") + (sameModeTwice ? $" {key.Interval} ms" : "");
                    target = UniqueName($"{ReadString(original, "name")?.Trim()} ({suffix})", macroByName.Keys);
                    var copy = (JsonObject)original.DeepClone();
                    copy["name"] = target;
                    ApplyMode(copy, key);
                    macros.Add(copy);
                    macroByName[target] = copy;
                    notes.Add($"A macro \"{name}\" era usada de jeitos diferentes; os botões que repetiam usam agora a cópia \"{target}\".");
                }

                foreach (JsonObject binding in bindings)
                {
                    ConfigMigrations.Take(binding, "mode");
                    binding["action"] = new JsonObject { ["type"] = "macro", ["macro"] = target };
                }
            }
        }

        if (converted.Count > 0)
        {
            notes.Add($"Ações que repetiam viraram macros (no formato novo, só macros repetem): {string.Join(", ", converted.Select(n => $"\"{n}\""))}.");
        }

        if (launchesOnce > 0)
        {
            notes.Add("\"Abrir programa\" não repete mais: agora abre uma vez a cada clique.");
        }
    }

    /// <summary>Todas as regras de todas as camadas de todos os perfis.</summary>
    private static IEnumerable<JsonObject> Bindings(JsonArray profiles) =>
        profiles.OfType<JsonObject>()
            .SelectMany(p => ConfigMigrations.Find(p, "layers") as JsonArray ?? [])
            .OfType<JsonObject>()
            .SelectMany(l => ConfigMigrations.Find(l, "bindings") as JsonArray ?? [])
            .OfType<JsonObject>()
            .ToList(); // cópia: as regras são alteradas durante a varredura

    private static void ApplyMode(JsonObject macro, ModeKey key)
    {
        ConfigMigrations.Take(macro, "mode");
        ConfigMigrations.Take(macro, "repeatIntervalMs");
        if (key.Mode != "once")
        {
            macro["mode"] = key.Mode == "toggle" ? "toggle" : "repeatWhileHeld";
            macro["repeatIntervalMs"] = key.Interval;
        }
    }

    /// <summary>
    /// Passos de macro que fazem o mesmo que a ação (tecla, sequência, clique ou mídia).
    /// Ações que não são entrada de teclado/mouse (abrir programa...) devolvem false.
    /// </summary>
    private static bool TryConvertToSteps(JsonObject action, out JsonArray steps, out string label)
    {
        steps = [];
        label = "";
        ActionDocument? document;
        try
        {
            document = action.Deserialize<ActionDocument>(ConfigSerializer.Options);
        }
        catch (JsonException)
        {
            return false;
        }

        var inputs = new List<SyntheticInput>();
        Span<SyntheticInput> buffer = stackalloc SyntheticInput[InputSequences.MaxTapLength];
        switch (document)
        {
            case KeysActionDocument keys when KeyChord.TryParse(keys.Keys, out KeyChord? chord, out _):
                inputs.AddRange(buffer[..InputSequences.Tap(chord, buffer)]);
                label = chord.ToString();
                break;

            case KeySequenceActionDocument sequence when sequence.Sequence.Count > 0:
            {
                int gap = sequence.DelayMs ?? (int)KeySequenceAction.DefaultGap.TotalMilliseconds;
                var labels = new List<string>();
                foreach (string text in sequence.Sequence)
                {
                    if (!KeyChord.TryParse(text, out KeyChord? chord, out _))
                    {
                        return false;
                    }

                    if (labels.Count > 0 && gap > 0)
                    {
                        AddSteps(steps, inputs);
                        inputs.Clear();
                        steps.Add(Step(new DelayStepDocument { Ms = gap }));
                    }

                    inputs.AddRange(buffer[..InputSequences.Tap(chord, buffer)]);
                    labels.Add(chord.ToString());
                }

                label = string.Join(", ", labels);
                break;
            }

            case MouseClickActionDocument click when ConfigMapper.TryParseButton(click.Button, out MouseButton button):
                inputs.AddRange(buffer[..InputSequences.Click(button, buffer)]);
                label = button.DisplayName();
                break;

            case MediaActionDocument media when Enum.TryParse(media.Command, ignoreCase: true, out MediaCommand command)
                && Enum.IsDefined(command) && !char.IsAsciiDigit(media.Command.Trim().FirstOrDefault()):
            {
                var mediaAction = new MediaAction(command);
                inputs.AddRange(buffer[..InputSequences.Tap(KeyChord.Of(mediaAction.Key), buffer)]);
                label = mediaAction.Describe();
                break;
            }

            default:
                return false;
        }

        AddSteps(steps, inputs);
        return true;
    }

    private static void AddSteps(JsonArray steps, List<SyntheticInput> inputs)
    {
        foreach (SyntheticInput input in inputs)
        {
            steps.Add(Step(input.Kind switch
            {
                SyntheticInputKind.KeyDown => new KeyDownStepDocument { Key = input.Key.ToString() },
                SyntheticInputKind.KeyUp => new KeyUpStepDocument { Key = input.Key.ToString() },
                SyntheticInputKind.MouseDown => new MouseDownStepDocument { Button = input.Button.ToString() },
                SyntheticInputKind.MouseUp => new MouseUpStepDocument { Button = input.Button.ToString() },
                _ => new WheelStepDocument { Button = input.Button.ToString() },
            }));
        }
    }

    private static JsonNode Step(MacroStepDocument step) =>
        JsonSerializer.SerializeToNode(step, ConfigSerializer.Options)!;

    private static bool IsWheel(string? button) =>
        ConfigMapper.TryParseButton(button, out MouseButton parsed) && parsed.IsWheel();

    private static string? ReadString(JsonObject obj, string name) =>
        ConfigMigrations.Find(obj, name) is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static int? ReadInt(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out int number) ? number : null;

    private static string UniqueName(string wanted, IEnumerable<string> taken)
    {
        var used = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(wanted))
        {
            return wanted;
        }

        for (int n = 2; ; n++)
        {
            string candidate = $"{wanted} ({n})";
            if (!used.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>Um jeito de usar a macro: "once", "repeatwhileheld" ou "toggle", e o intervalo.</summary>
    private readonly record struct ModeKey(string Mode, int Interval);
}
