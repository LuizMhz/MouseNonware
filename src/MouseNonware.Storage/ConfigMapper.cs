using System.Collections.Immutable;
using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Macros;
using MouseNonware.Engine.Mapping;
using MouseNonware.Engine.Profiles;

namespace MouseNonware.Storage;

/// <summary>Resultado da conversão: os perfis prontos e os problemas encontrados (regras puladas).</summary>
public sealed record ProfileBuildResult(ProfileSet Profiles, IReadOnlyList<string> Errors);

/// <summary>Um mouse pronto para uso: os aparelhos ligados a ele (vazio = qualquer mouse) e os perfis.</summary>
public sealed record CompiledMouse(string Id, string Name, ImmutableArray<string> DeviceKeys, ProfileSet Profiles)
{
    /// <summary>Sem aparelho ligado: vale para qualquer mouse que não esteja em outro cartão.</summary>
    public bool IsCatchAll => DeviceKeys.IsEmpty;
}

/// <summary>Resultado da conversão de todos os mouses.</summary>
/// <param name="Unassigned">
/// Usado quando o mouse em uso não pertence a nenhum cartão: nada remapeado, mas a lista de
/// exclusão continua valendo (o app ainda se desliga nos programas excluídos).
/// </param>
public sealed record MiceBuildResult(ImmutableArray<CompiledMouse> Mice, ProfileSet Unassigned, IReadOnlyList<string> Errors)
{
    /// <summary>
    /// Qual mouse vale (Fase 6): o cartão ligado ao aparelho em uso; senão, o primeiro cartão sem
    /// aparelho ("qualquer mouse"); senão, nenhum (o mouse não é remapeado).
    /// </summary>
    public CompiledMouse? Choose(string? activeDeviceKey)
    {
        if (activeDeviceKey is not null)
        {
            foreach (CompiledMouse mouse in Mice)
            {
                if (mouse.DeviceKeys.Contains(activeDeviceKey, StringComparer.OrdinalIgnoreCase))
                {
                    return mouse;
                }
            }
        }

        return Mice.FirstOrDefault(m => m.IsCatchAll);
    }

    /// <summary>A escolha depende de qual aparelho está em uso (algum cartão tem aparelho ligado).</summary>
    public bool NeedsDeviceDetection => Mice.Any(m => !m.IsCatchAll);
}

/// <summary>
/// Converte o documento JSON nos modelos da Engine (e de volta, para salvar macros), validando tudo.
/// Uma regra ou macro inválida é pulada com uma mensagem, para o resto continuar valendo.
/// </summary>
public static class ConfigMapper
{
    /// <summary>Limite de camadas por perfil (mais que isso fica difícil de lembrar e de usar).</summary>
    public const int MaxLayers = 8;

    /// <summary>Perfis do PRIMEIRO mouse (quem só tem um mouse, e os testes). Não altera o documento.</summary>
    public static ProfileBuildResult BuildProfiles(ConfigDocument document)
    {
        var errors = new List<string>();
        Dictionary<string, Macro> macros = BuildMacros(document, errors);
        List<ProfileDocument> profiles = document.Mice.Count > 0 ? document.Mice[0].Profiles : [];
        ProfileSet set = BuildProfileSet(document, profiles, macros, "", errors);
        return new ProfileBuildResult(set, errors);
    }

    /// <summary>
    /// Todos os mouses (Fase 6), cada um com os perfis prontos. Macros, exclusões e opções são
    /// as mesmas para todos. Valida também os aparelhos ligados (um aparelho em dois cartões).
    /// </summary>
    public static MiceBuildResult BuildMice(ConfigDocument document)
    {
        var errors = new List<string>();
        Dictionary<string, Macro> macros = BuildMacros(document, errors);
        var mice = new List<CompiledMouse>();
        var usedDevices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < document.Mice.Count; i++)
        {
            MouseDocument mouse = document.Mice[i];
            string name = string.IsNullOrWhiteSpace(mouse.Name) ? $"Mouse {i + 1}" : mouse.Name.Trim();
            string prefix = document.Mice.Count > 1 ? $"Mouse \"{name}\", " : "";
            string id = string.IsNullOrWhiteSpace(mouse.Id) || !ids.Add(mouse.Id.Trim()) ? $"#{i + 1}" : mouse.Id.Trim();

            var keys = new List<string>();
            foreach (MouseDeviceDocument device in mouse.Devices)
            {
                if (string.IsNullOrWhiteSpace(device.Key))
                {
                    continue;
                }

                string key = device.Key.Trim();
                if (usedDevices.TryGetValue(key, out string? owner))
                {
                    errors.Add($"Mouse \"{name}\": o aparelho {device.Name ?? key} já está ligado ao cartão \"{owner}\"; vale o primeiro.");
                    continue;
                }

                usedDevices[key] = name;
                keys.Add(key);
            }

            ProfileSet set = BuildProfileSet(document, mouse.Profiles, macros, prefix, errors);
            mice.Add(new CompiledMouse(id, name, [.. keys], set));
        }

        ImmutableArray<string> excluded = NormalizeExcluded(document);
        return new MiceBuildResult([.. mice], new ProfileSet(CompiledProfile.Empty, [], excluded), errors);
    }

    private static ImmutableArray<string> NormalizeExcluded(ConfigDocument document) => [.. document.ExcludedApps
        .Where(app => !string.IsNullOrWhiteSpace(app))
        .Select(app => AppMatcher.Normalize(Environment.ExpandEnvironmentVariables(app)))
        .Distinct(StringComparer.OrdinalIgnoreCase)];

    private static ProfileSet BuildProfileSet(ConfigDocument document, List<ProfileDocument> profiles,
        Dictionary<string, Macro> macros, string prefix, List<string> errors)
    {
        KeyChord? emergency = KeyChord.TryParse(document.EmergencyHotkey, out KeyChord? e, out _) ? e : null;
        var local = new List<string>();
        if (profiles.Count == 0)
        {
            local.Add("A configuração não tem nenhum perfil; nenhum botão foi remapeado.");
        }

        var compiled = new List<CompiledProfile>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < profiles.Count; i++)
        {
            ProfileDocument profile = profiles[i];
            string name = string.IsNullOrWhiteSpace(profile.Name) ? $"Perfil {i + 1}" : profile.Name.Trim();
            if (!names.Add(name))
            {
                local.Add($"Perfil \"{name}\": nome repetido. Dê nomes diferentes para não confundir.");
            }

            compiled.Add(BuildProfile(profile, name, isDefault: i == 0, document, macros, emergency, local));
        }

        ImmutableArray<string> excluded = NormalizeExcluded(document);
        CheckAppConflicts(compiled.Skip(1).ToList(), excluded, local);
        errors.AddRange(local.Select(message => prefix + message));
        CompiledProfile defaultProfile = compiled.Count > 0 ? compiled[0] : CompiledProfile.Empty;
        return new ProfileSet(defaultProfile, [.. compiled.Skip(1)], excluded);
    }

    private static CompiledProfile BuildProfile(ProfileDocument profile, string name, bool isDefault, ConfigDocument document,
        Dictionary<string, Macro> macros, KeyChord? emergency, List<string> errors)
    {
        string where = $"Perfil \"{name}\"";
        List<string> apps = [.. profile.Apps
            .Where(app => !string.IsNullOrWhiteSpace(app))
            .Select(app => Environment.ExpandEnvironmentVariables(app))];
        if (isDefault && apps.Count > 0)
        {
            errors.Add($"{where} é o primeiro, então é o PADRÃO e vale para todos os programas; a lista \"apps\" dele foi ignorada.");
            apps.Clear();
        }
        else if (!isDefault && apps.Count == 0)
        {
            errors.Add($"{where} não tem programas em \"apps\", então nunca vai ser usado.");
        }

        List<LayerDocument> layerDocuments = profile.Layers;
        if (layerDocuments.Count == 0)
        {
            errors.Add($"{where} não tem camadas; foi criada uma base vazia.");
            layerDocuments = [new LayerDocument { Name = LayerDocument.BaseName }];
        }
        else if (layerDocuments.Count > MaxLayers)
        {
            errors.Add($"{where} tem {layerDocuments.Count} camadas; só as {MaxLayers} primeiras valem.");
            layerDocuments = layerDocuments.Take(MaxLayers).ToList();
        }

        // Nome da camada → posição, para as ações "layer" acharem o destino.
        var layerIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var layerNames = new List<string>();
        for (int i = 0; i < layerDocuments.Count; i++)
        {
            string layerName = string.IsNullOrWhiteSpace(layerDocuments[i].Name)
                ? (i == 0 ? LayerDocument.BaseName : $"Camada {i + 1}")
                : layerDocuments[i].Name.Trim();
            if (!layerIndex.TryAdd(layerName, i))
            {
                errors.Add($"{where}: a camada \"{layerName}\" aparece duas vezes; as ações vão para a primeira.");
            }

            layerNames.Add(layerName);
        }

        var layers = new List<CompiledLayer>();
        var usedHotkeys = new List<KeyChord>();
        MappingTable? baseTable = null;
        for (int i = 0; i < layerDocuments.Count; i++)
        {
            LayerDocument layer = layerDocuments[i];
            string layerWhere = layerDocuments.Count == 1 ? where : $"{where}, camada \"{layerNames[i]}\"";
            (List<DirectRule> direct, List<ChordRule> chords) = BuildRules(layer.Bindings, macros, layerIndex, layerWhere, errors);
            MappingTable table = LayerComposer.Compose(direct, chords, baseTable, layer.InheritBase ?? true,
                document.IgnoreAllInjectedInput, errors, layerWhere);
            baseTable ??= table;

            (KeyChord? hotkey, LayerSwitchMode hotkeyMode) = BuildLayerHotkey(layer, layerWhere, emergency, usedHotkeys, errors);
            layers.Add(new CompiledLayer(layerNames[i], table, hotkey, hotkeyMode));
        }

        return new CompiledProfile(name, apps, layers);
    }

    private static (List<DirectRule> Direct, List<ChordRule> Chords) BuildRules(List<BindingDocument> bindings,
        Dictionary<string, Macro> macros, Dictionary<string, int> layers, string where, List<string> errors)
    {
        var direct = new List<DirectRule>();
        var chords = new List<ChordRule>();
        for (int i = 0; i < bindings.Count; i++)
        {
            BindingDocument binding = bindings[i];
            string ruleWhere = $"{where}, regra {i + 1}";

            if (!TryParseButton(binding.Button, out MouseButton trigger))
            {
                errors.Add($"{ruleWhere}: botão desconhecido \"{binding.Button}\".");
                continue;
            }

            ruleWhere = $"{ruleWhere} ({trigger})";
            if (!TryBuildAction(binding.Action, macros, layers, out InputAction? action, out string? actionError))
            {
                errors.Add($"{ruleWhere}: {actionError}");
                continue;
            }

            if (binding.WhileHeld is not null)
            {
                if (action is LayerAction)
                {
                    errors.Add($"{ruleWhere}: uma combinação não pode trocar de camada; use um botão sozinho.");
                    continue;
                }

                AddChord(binding, trigger, action, ruleWhere, chords, errors);
                continue;
            }

            if (direct.Exists(r => r.Trigger == trigger))
            {
                errors.Add($"{ruleWhere}: este botão já tem uma regra nesta camada; esta foi ignorada.");
                continue;
            }

            if (action is LayerAction layerAction)
            {
                if (binding.Mode is not null && !string.Equals(binding.Mode, "once", StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add($"{ruleWhere}: troca de camada usa o próprio \"mode\" da ação (hold/toggle); o modo \"{binding.Mode}\" foi ignorado.");
                }

                if (trigger.IsWheel() && layerAction.Mode == LayerSwitchMode.Hold)
                {
                    errors.Add($"{ruleWhere}: a roda não tem \"soltar\", então só pode alternar camadas (\"mode\": \"toggle\").");
                    continue;
                }

                direct.Add(new DirectRule(trigger, new ButtonBinding(action)));
                continue;
            }

            if (TryBuildBinding(binding, trigger, action, macros, layers, ruleWhere, errors) is { } built)
            {
                direct.Add(new DirectRule(trigger, built));
            }
        }

        return (direct, chords);
    }

    private static (KeyChord? Hotkey, LayerSwitchMode Mode) BuildLayerHotkey(LayerDocument layer, string where,
        KeyChord? emergency, List<KeyChord> usedHotkeys, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(layer.Hotkey))
        {
            return (null, LayerSwitchMode.Toggle);
        }

        if (!KeyChord.TryParse(layer.Hotkey, out KeyChord? chord, out string? error) || !chord.TryGetHotkeyKey(out _, out error))
        {
            errors.Add($"{where}: atalho inválido: {error}");
            return (null, LayerSwitchMode.Toggle);
        }

        if (!TryParseLayerMode(layer.HotkeyMode, LayerSwitchMode.Toggle, out LayerSwitchMode mode))
        {
            errors.Add($"{where}: \"hotkeyMode\" desconhecido \"{layer.HotkeyMode}\" (use toggle ou hold).");
            return (null, LayerSwitchMode.Toggle);
        }

        if (chord.Equals(emergency))
        {
            errors.Add($"{where}: o atalho {chord} já é o atalho de emergência; foi ignorado.");
            return (null, LayerSwitchMode.Toggle);
        }

        if (usedHotkeys.Contains(chord))
        {
            errors.Add($"{where}: o atalho {chord} já é usado por outra camada deste perfil; foi ignorado.");
            return (null, LayerSwitchMode.Toggle);
        }

        usedHotkeys.Add(chord);
        return (chord, mode);
    }

    /// <summary>Avisa sobre programas que aparecem em mais de um lugar (só o de maior prioridade vale).</summary>
    private static void CheckAppConflicts(List<CompiledProfile> appProfiles, ImmutableArray<string> excluded, List<string> errors)
    {
        var owner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (CompiledProfile profile in appProfiles)
        {
            foreach (string app in profile.Apps)
            {
                if (excluded.Contains(app, StringComparer.OrdinalIgnoreCase))
                {
                    errors.Add($"Perfil \"{profile.Name}\": {app} está na lista de exclusão, que tem prioridade; o app fica desligado nele.");
                }
                else if (!owner.TryAdd(app, profile.Name) && owner[app] != profile.Name)
                {
                    errors.Add($"{app} aparece nos perfis \"{owner[app]}\" e \"{profile.Name}\"; vale o primeiro da lista (\"{owner[app]}\").");
                }
            }
        }
    }

    private static bool TryParseLayerMode(string? text, LayerSwitchMode fallback, out LayerSwitchMode mode)
    {
        mode = fallback;
        return text is null
            || (!char.IsAsciiDigit(text.Trim().FirstOrDefault())
                && Enum.TryParse(text.Trim(), ignoreCase: true, out mode)
                && Enum.IsDefined(mode));
    }

    /// <summary>Converte e valida as macros. Uma macro com qualquer passo inválido é pulada inteira.</summary>
    public static Dictionary<string, Macro> BuildMacros(ConfigDocument document, List<string> errors)
    {
        var macros = new Dictionary<string, Macro>(StringComparer.OrdinalIgnoreCase);
        foreach (MacroDocument macroDocument in document.Macros)
        {
            string name = macroDocument.Name?.Trim() ?? "";
            if (name.Length == 0)
            {
                errors.Add("Uma macro está sem nome e foi ignorada.");
                continue;
            }

            if (macros.ContainsKey(name))
            {
                errors.Add($"Macro \"{name}\": nome repetido; a segunda foi ignorada.");
                continue;
            }

            if (!TryParseMacroMode(macroDocument, out MacroMode mode, out string? modeError))
            {
                errors.Add($"Macro \"{name}\" ignorada: {modeError}");
                continue;
            }

            // Modo Sequência: os passos ficam em onPress / whileHolding / onRelease; "steps" não é usado.
            string? stepError = null;
            List<MacroStep> steps = BuildSteps(macroDocument.Steps, "", ref stepError);
            List<MacroStep> onPress = BuildSteps(macroDocument.OnPress, "ao apertar, ", ref stepError);
            List<MacroStep> whileHolding = BuildSteps(macroDocument.WhileHolding, "enquanto segura, ", ref stepError);
            List<MacroStep> onRelease = BuildSteps(macroDocument.OnRelease, "ao soltar, ", ref stepError);
            if (stepError is not null)
            {
                errors.Add($"Macro \"{name}\" ignorada, {stepError}");
                continue;
            }

            if (mode == MacroMode.Sequence && steps.Count > 0)
            {
                errors.Add($"Macro \"{name}\" ignorada: no modo Sequência os passos ficam em onPress, whileHolding e onRelease (\"steps\" deve ficar vazio).");
                continue;
            }

            if (mode != MacroMode.Sequence && onPress.Count + whileHolding.Count + onRelease.Count > 0)
            {
                errors.Add($"Macro \"{name}\" ignorada: onPress, whileHolding e onRelease só valem no modo \"sequence\".");
                continue;
            }

            if (mode == MacroMode.Sequence && onPress.Count + whileHolding.Count + onRelease.Count == 0)
            {
                errors.Add($"Macro \"{name}\" ignorada: a sequência está vazia (coloque passos em pelo menos uma parte).");
                continue;
            }

            int interval = macroDocument.RepeatIntervalMs ?? (int)Macro.DefaultRepeatInterval.TotalMilliseconds;
            if (interval < Macro.MinRepeatInterval.TotalMilliseconds)
            {
                errors.Add($"Macro \"{name}\" ignorada: o intervalo de repetição mínimo é {Macro.MinRepeatInterval.TotalMilliseconds} ms.");
                continue;
            }

            TimeSpan repeat = TimeSpan.FromMilliseconds(interval);
            macros[name] = mode == MacroMode.Sequence
                ? Macro.CreateSequence(name, onPress, whileHolding, onRelease, repeat)
                : new Macro(name, steps, mode, repeat);
        }

        return macros;
    }

    /// <summary>Converte uma lista de passos; no primeiro erro, preenche <paramref name="error"/> e para.</summary>
    private static List<MacroStep> BuildSteps(List<MacroStepDocument>? documents, string part, ref string? error)
    {
        var steps = new List<MacroStep>(documents?.Count ?? 0);
        if (documents is null || error is not null)
        {
            return steps;
        }

        for (int i = 0; i < documents.Count; i++)
        {
            if (!TryBuildStep(documents[i], out MacroStep? step, out string? stepError))
            {
                error = $"{part}passo {i + 1}: {stepError}";
                return steps;
            }

            steps.Add(step);
        }

        return steps;
    }

    private static bool TryParseMacroMode(MacroDocument document, out MacroMode mode, out string? error)
    {
        mode = MacroMode.Once;
        error = null;
        string? text = document.Mode?.Trim();
        if (text is null)
        {
            return true;
        }

        if (!char.IsAsciiDigit(text.FirstOrDefault()) && Enum.TryParse(text, ignoreCase: true, out mode) && Enum.IsDefined(mode))
        {
            return true;
        }

        error = $"modo desconhecido \"{document.Mode}\" (use once, repeatWhileHeld, toggle ou sequence).";
        return false;
    }

    /// <summary>Converte um passo da Engine para o formato do arquivo (usado ao salvar gravações).</summary>
    public static MacroStepDocument ToDocument(MacroStep step) => step switch
    {
        KeyDownStep s => new KeyDownStepDocument { Key = s.Key.ToString() },
        KeyUpStep s => new KeyUpStepDocument { Key = s.Key.ToString() },
        MouseDownStep s => new MouseDownStepDocument { Button = s.Button.ToString() },
        MouseUpStep s => new MouseUpStepDocument { Button = s.Button.ToString() },
        ClickStep s => new ClickStepDocument { Button = s.Button.ToString() },
        WheelStep s => new WheelStepDocument { Button = s.Direction.ToString() },
        DelayStep s => new DelayStepDocument { Ms = s.Milliseconds },
        RandomDelayStep s => new RandomDelayStepDocument { MinMs = s.MinMilliseconds, MaxMs = s.MaxMilliseconds },
        _ => throw new NotSupportedException(step.GetType().Name),
    };

    public static bool TryBuildStep(MacroStepDocument? document, out MacroStep step, out string? error)
    {
        step = null!;
        error = null;
        switch (document)
        {
            case KeyDownStepDocument s when TryParseSingleKey(s.Key, out VirtualKey key, out error):
                step = new KeyDownStep(key);
                return true;
            case KeyUpStepDocument s when TryParseSingleKey(s.Key, out VirtualKey key, out error):
                step = new KeyUpStep(key);
                return true;
            case MouseDownStepDocument s when TryParsePhysical(s.Button, out MouseButton b, out error):
                step = new MouseDownStep(b);
                return true;
            case MouseUpStepDocument s when TryParsePhysical(s.Button, out MouseButton b, out error):
                step = new MouseUpStep(b);
                return true;
            case ClickStepDocument s when TryParsePhysical(s.Button, out MouseButton b, out error):
                step = new ClickStep(b);
                return true;
            case WheelStepDocument s:
                if (TryParseButton(s.Button, out MouseButton wheel) && wheel.IsWheel())
                {
                    step = new WheelStep(wheel);
                    return true;
                }

                error = $"direção da roda inválida \"{s.Button}\".";
                return false;
            case DelayStepDocument s:
                if (s.Ms is >= 0 and <= MacroStep.MaxDelayMilliseconds)
                {
                    step = new DelayStep(s.Ms);
                    return true;
                }

                error = $"espera de {s.Ms} ms fora do limite (0 a {MacroStep.MaxDelayMilliseconds}).";
                return false;
            case RandomDelayStepDocument s:
                if (s.MinMs >= 0 && s.MaxMs >= s.MinMs && s.MaxMs <= MacroStep.MaxDelayMilliseconds)
                {
                    step = new RandomDelayStep(s.MinMs, s.MaxMs);
                    return true;
                }

                error = $"espera aleatória inválida ({s.MinMs}–{s.MaxMs} ms).";
                return false;
            case null:
                error = "passo vazio.";
                return false;
            default:
                error ??= "passo inválido.";
                return false;
        }
    }

    private static void AddChord(BindingDocument binding, MouseButton trigger, InputAction action, string where,
        List<ChordRule> chords, List<string> errors)
    {
        if (!TryParseButton(binding.WhileHeld, out MouseButton held) || !held.IsPhysical())
        {
            errors.Add($"{where}: \"whileHeld\" precisa ser um botão físico (recebido \"{binding.WhileHeld}\").");
            return;
        }

        if (held == trigger)
        {
            errors.Add($"{where}: o botão segurado e o gatilho são o mesmo.");
            return;
        }

        if (chords.Exists(r => r.Trigger == trigger && r.HeldButton == held))
        {
            errors.Add($"{where}: a combinação {held} + {trigger} já existe; esta foi ignorada.");
            return;
        }

        if (binding.Mode is not null && !string.Equals(binding.Mode, "once", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"{where}: combinações só disparam \"uma vez\"; o modo \"{binding.Mode}\" foi ignorado.");
        }

        chords.Add(new ChordRule(held, trigger, action));
    }

    private static ButtonBinding? TryBuildBinding(BindingDocument document, MouseButton trigger, InputAction action,
        Dictionary<string, Macro> macros, Dictionary<string, int> layers, string where, List<string> errors)
    {
        TriggerMode mode = TriggerMode.Once;
        if (document.Mode is not null && (!Enum.TryParse(document.Mode, ignoreCase: true, out mode) || !Enum.IsDefined(mode)
            || char.IsAsciiDigit(document.Mode.Trim().FirstOrDefault())))
        {
            errors.Add($"{where}: modo desconhecido \"{document.Mode}\" (use once ou shortLong).");
            return null;
        }

        if (mode is TriggerMode.RepeatWhileHeld or TriggerMode.Toggle)
        {
            errors.Add($"{where}: repetir e ligar/desligar agora são escolhidos na macro, não no botão (modo \"{document.Mode}\").");
            return null;
        }

        if (trigger.IsWheel() && mode != TriggerMode.Once)
        {
            errors.Add($"{where}: a roda só aceita o modo \"once\".");
            return null;
        }

        // Fase 5: o modo de repetição é da macro. A roda não tem "soltar", então ali a macro roda uma vez.
        TimeSpan? repeatInterval = null;
        if (mode == TriggerMode.Once && action is MacroAction { Macro: var macro } && !trigger.IsWheel())
        {
            mode = macro.Mode switch
            {
                MacroMode.RepeatWhileHeld => TriggerMode.RepeatWhileHeld,
                MacroMode.Toggle => TriggerMode.Toggle,
                MacroMode.Sequence => TriggerMode.Sequence,
                _ => TriggerMode.Once,
            };
            repeatInterval = macro.RepeatInterval;
        }

        InputAction? longAction = null;
        if (mode == TriggerMode.ShortLong
            && !TryBuildAction(document.LongAction, macros, layers, out longAction, out string? longError))
        {
            errors.Add($"{where}: clique longo: {longError}");
            return null;
        }

        if (longAction is LayerAction)
        {
            errors.Add($"{where}: o clique longo não pode trocar de camada; use um botão com a ação \"layer\".");
            return null;
        }

        try
        {
            return new ButtonBinding(
                action,
                mode,
                repeatInterval,
                longAction,
                document.LongPressMs is int longMs ? TimeSpan.FromMilliseconds(longMs) : null);
        }
        catch (ArgumentException ex)
        {
            errors.Add($"{where}: {ex.Message}");
            return null;
        }
    }

    private static bool TryBuildAction(ActionDocument? document, Dictionary<string, Macro> macros,
        Dictionary<string, int> layers, out InputAction action, out string? error)
    {
        action = null!;
        error = null;
        switch (document)
        {
            case null:
                error = "a regra não tem \"action\".";
                return false;

            case KeysActionDocument keys:
                if (!KeyChord.TryParse(keys.Keys, out KeyChord? chord, out error))
                {
                    return false;
                }

                action = new KeyChordAction(chord);
                return true;

            case KeySequenceActionDocument sequence:
            {
                if (sequence.Sequence.Count == 0)
                {
                    error = "a sequência de teclas está vazia.";
                    return false;
                }

                var chords = new List<KeyChord>();
                foreach (string text in sequence.Sequence)
                {
                    if (!KeyChord.TryParse(text, out KeyChord? item, out error))
                    {
                        return false;
                    }

                    chords.Add(item);
                }

                int gap = sequence.DelayMs ?? (int)KeySequenceAction.DefaultGap.TotalMilliseconds;
                if (gap is < 0 or > MacroStep.MaxDelayMilliseconds)
                {
                    error = $"delayMs inválido ({gap}).";
                    return false;
                }

                action = new KeySequenceAction([.. chords], TimeSpan.FromMilliseconds(gap));
                return true;
            }

            case MouseClickActionDocument click:
                if (!TryParseButton(click.Button, out MouseButton button))
                {
                    error = $"botão de clique desconhecido \"{click.Button}\".";
                    return false;
                }

                action = new MouseClickAction(button);
                return true;

            case LaunchActionDocument launch:
                if (string.IsNullOrWhiteSpace(launch.Target))
                {
                    error = "\"target\" vazio: informe o programa, arquivo ou URL.";
                    return false;
                }

                action = new LaunchAction(launch.Target.Trim(), launch.Arguments);
                return true;

            case MediaActionDocument media:
                if (!Enum.TryParse(media.Command, ignoreCase: true, out MediaCommand command) || !Enum.IsDefined(command)
                    || char.IsAsciiDigit(media.Command.Trim().FirstOrDefault()))
                {
                    error = $"comando de mídia desconhecido \"{media.Command}\" (use PlayPause, NextTrack, PreviousTrack, Stop, VolumeUp, VolumeDown ou Mute).";
                    return false;
                }

                action = new MediaAction(command);
                return true;

            case DisableActionDocument:
                action = DisableAction.Instance;
                return true;

            case MacroActionDocument macro:
                if (!macros.TryGetValue(macro.Macro?.Trim() ?? "", out Macro? found))
                {
                    error = $"macro \"{macro.Macro}\" não existe (ou foi ignorada por erro).";
                    return false;
                }

                action = new MacroAction(found);
                return true;

            case LayerActionDocument layer:
                if (!layers.TryGetValue(layer.Layer?.Trim() ?? "", out int index))
                {
                    error = $"camada \"{layer.Layer}\" não existe neste perfil.";
                    return false;
                }

                if (!TryParseLayerMode(layer.Mode, LayerSwitchMode.Hold, out LayerSwitchMode layerMode))
                {
                    error = $"modo de camada desconhecido \"{layer.Mode}\" (use hold ou toggle).";
                    return false;
                }

                action = new LayerAction(index, layer.Layer!.Trim(), layerMode);
                return true;

            default:
                error = "tipo de ação não suportado.";
                return false;
        }
    }

    private static bool TryParseSingleKey(string? text, out VirtualKey key, out string? error)
    {
        if (KeyChord.TryParseKey(text?.Trim() ?? "", out key))
        {
            error = null;
            return true;
        }

        error = $"tecla desconhecida \"{text}\".";
        return false;
    }

    private static bool TryParsePhysical(string? text, out MouseButton button, out string? error)
    {
        if (TryParseButton(text, out button) && button.IsPhysical())
        {
            error = null;
            return true;
        }

        error = $"botão do mouse inválido \"{text}\".";
        return false;
    }

    public static bool TryParseButton(string? text, out MouseButton button)
    {
        button = MouseButton.None;
        return !string.IsNullOrWhiteSpace(text)
            && !char.IsAsciiDigit(text.Trim()[0]) // só nomes, nunca números
            && Enum.TryParse(text.Trim(), ignoreCase: true, out button)
            && Enum.IsDefined(button)
            && button != MouseButton.None;
    }
}
