using System.Text.Json.Serialization;

namespace MouseNonware.Storage;

/// <summary>
/// Formato do arquivo config.json, exatamente como fica no disco.
/// </summary>
/// <remarks>
/// Estas classes são só "caixas de dados" (DTOs). Elas são separadas dos modelos da Engine
/// de propósito: o formato do arquivo pode evoluir (com <see cref="FormatVersion"/> e migrações)
/// sem mudar a Engine, e a Engine pode mudar sem quebrar arquivos antigos.
/// <para>Histórico: versão 1 (Fases 1 e 2) tinha uma lista "bindings" só. A versão 2 (Fase 3)
/// organiza as regras em perfis e camadas; arquivos da versão 1 são convertidos ao abrir
/// (veja ConfigMigrations). A versão 3 (Fase 5) passa o modo de repetição do botão para a
/// macro (como no G Hub); a regra do botão guarda só "once" ou "shortLong". A versão 4 (Fase 6)
/// guarda uma lista de MOUSES ("mice"), cada um com os próprios perfis; macros, exclusões e
/// opções continuam valendo para todos.</para>
/// </remarks>
public sealed class ConfigDocument
{
    /// <summary>Versão atual do formato. Suba este número quando o formato mudar e escreva uma migração.</summary>
    public const int CurrentFormatVersion = 4;

    /// <summary>Exclusões sugeridas: jogos com anti-cheat que proíbe macros.</summary>
    public static IReadOnlyList<string> DefaultExcludedApps { get; } = ["VALORANT-Win64-Shipping.exe"];

    public int FormatVersion { get; set; } = CurrentFormatVersion;

    /// <summary>Ignorar TODA entrada simulada (de qualquer programa). Padrão: não.</summary>
    public bool IgnoreAllInjectedInput { get; set; }

    /// <summary>Atalho que pausa tudo, ex.: "Ctrl+Alt+Pause".</summary>
    public string EmergencyHotkey { get; set; } = "Ctrl+Alt+Pause";

    /// <summary>Mostrar um aviso discreto na tela ao trocar de camada.</summary>
    public bool ShowLayerToast { get; set; } = true;

    /// <summary>Mostrar um aviso discreto quando o app troca sozinho para outro mouse (Fase 6).</summary>
    public bool ShowMouseToast { get; set; } = true;

    /// <summary>
    /// Programas em que o app se DESLIGA por completo (sem hook, sem remapear, sem macros).
    /// Ex.: "VALORANT-Win64-Shipping.exe". Tem prioridade sobre qualquer perfil.
    /// </summary>
    public List<string> ExcludedApps { get; set; } = [];

    /// <summary>Os mouses adicionados pelo usuário (os cartões da tela inicial), cada um com seus perfis.</summary>
    public List<MouseDocument> Mice { get; set; } = [];

    /// <summary>
    /// Atalho para os perfis do PRIMEIRO mouse (quem só tem um mouse, e os testes, usam assim).
    /// Se ainda não houver mouse, cria o "Mouse genérico". Não vai para o arquivo.
    /// </summary>
    [JsonIgnore]
    public List<ProfileDocument> Profiles
    {
        get => FirstMouse().Profiles;
        set => FirstMouse().Profiles = value;
    }

    private MouseDocument FirstMouse()
    {
        if (Mice.Count == 0)
        {
            Mice.Add(MouseDocument.CreateGeneric());
        }

        return Mice[0];
    }

    /// <summary>Macros com nome, usadas pelas ações do tipo "macro" de qualquer perfil.</summary>
    public List<MacroDocument> Macros { get; set; } = [];

    /// <summary>
    /// Primeira vez que o app abre (Fase 6): nenhum mouse ainda (a tela inicial mostra
    /// "Adicionar mouse"), só a exclusão sugerida. Nada é remapeado até o usuário adicionar um mouse.
    /// </summary>
    public static ConfigDocument CreateForNewInstall() => new() { ExcludedApps = [.. DefaultExcludedApps] };

    /// <summary>Mouse genérico com o perfil padrão do mapeamento de teste e a exclusão sugerida (usado nos testes).</summary>
    public static ConfigDocument CreateDefault() => new()
    {
        ExcludedApps = [.. DefaultExcludedApps],
        Profiles =
        [
            new ProfileDocument
            {
                Name = ProfileDocument.DefaultName,
                Layers =
                [
                    new LayerDocument
                    {
                        Name = LayerDocument.BaseName,
                        Bindings =
                        [
                            new() { Button = "XButton1", Action = new KeysActionDocument { Keys = "Ctrl+C" } },
                            new() { Button = "XButton2", Action = new KeysActionDocument { Keys = "Ctrl+V" } },
                            new() { Button = "WheelUp", WhileHeld = "XButton1", Action = new MediaActionDocument { Command = "VolumeUp" } },
                            new() { Button = "WheelDown", WhileHeld = "XButton1", Action = new MediaActionDocument { Command = "VolumeDown" } },
                        ],
                    },
                ],
            },
        ],
    };
}

/// <summary>Um mouse adicionado pelo usuário (um cartão da tela inicial).</summary>
public sealed class MouseDocument
{
    public const string GenericName = "Mouse genérico";

    /// <summary>Identificador fixo (não muda ao renomear). Gerado pelo app.</summary>
    public string Id { get; set; } = "";

    /// <summary>Nome do cartão, ex.: "ULX Prophecy" ou "Mouse do notebook".</summary>
    public string Name { get; set; } = "";

    /// <summary>Modelo no catálogo (ex.: "finalmouse-ulx"); "generic" = mouse genérico de 5 botões.</summary>
    public string Model { get; set; } = MouseCatalogIds.Generic;

    /// <summary>Cor do desenho: "black" (padrão) ou "white".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Color { get; set; }

    /// <summary>
    /// Aparelhos ligados a este cartão. VAZIO = vale para qualquer mouse que não esteja ligado a
    /// outro cartão (é assim que o "Mouse genérico" convertido continua funcionando).
    /// </summary>
    public List<MouseDeviceDocument> Devices { get; set; } = [];

    /// <summary>O PRIMEIRO perfil é o padrão (vale quando nenhum outro combina com o programa em foco).</summary>
    public List<ProfileDocument> Profiles { get; set; } = [];

    public static MouseDocument CreateGeneric() => new()
    {
        Id = NewId(),
        Name = GenericName,
        Model = MouseCatalogIds.Generic,
    };

    /// <summary>Identificador curto e único (8 letras/números).</summary>
    public static string NewId() => Guid.NewGuid().ToString("N")[..8];
}

/// <summary>Um aparelho físico ligado a um cartão (guardado só neste arquivo local).</summary>
public sealed class MouseDeviceDocument
{
    /// <summary>Identidade do aparelho (o "contêiner" do Windows).</summary>
    public string Key { get; set; } = "";

    /// <summary>VID em hexadecimal, ex.: "1AF3" (só informativo).</summary>
    public string? VendorId { get; set; }

    /// <summary>PID em hexadecimal, ex.: "0001" (só informativo).</summary>
    public string? ProductId { get; set; }

    /// <summary>Nome que o mouse informa, ex.: "ZOWIE Gaming mouse" (só informativo).</summary>
    public string? Name { get; set; }
}

/// <summary>Identificadores fixos do catálogo usados pelo código.</summary>
public static class MouseCatalogIds
{
    public const string Generic = "generic";
}

/// <summary>Perfil: um conjunto de camadas que vale para certos programas.</summary>
public sealed class ProfileDocument
{
    public const string DefaultName = "Padrão";

    public string Name { get; set; } = "";

    /// <summary>
    /// Programas em que este perfil vale, ex.: ["chrome.exe", "C:\\Apps\\editor.exe"].
    /// Ignorado no primeiro perfil (o padrão).
    /// </summary>
    public List<string> Apps { get; set; } = [];

    /// <summary>A primeira camada é a base; as outras são ativadas por botão ou atalho.</summary>
    public List<LayerDocument> Layers { get; set; } = [];
}

/// <summary>Camada: um conjunto de regras que pode ser ligado por cima da base.</summary>
public sealed class LayerDocument
{
    public const string BaseName = "Base";

    public string Name { get; set; } = "";

    /// <summary>Atalho de teclado global que ativa esta camada, ex.: "Ctrl+Alt+1" (opcional).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Hotkey { get; set; }

    /// <summary>"toggle" (padrão para atalhos) ou "hold".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HotkeyMode { get; set; }

    /// <summary>Botões sem regra nesta camada usam a regra da base. Padrão: sim.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? InheritBase { get; set; }

    public List<BindingDocument> Bindings { get; set; } = [];
}

/// <summary>Uma regra: gatilho (+ botão segurado opcional) → ação, com modo de disparo.</summary>
public sealed class BindingDocument
{
    /// <summary>Left, Right, Middle, XButton1, XButton2, WheelUp, WheelDown, WheelLeft ou WheelRight.</summary>
    public string Button { get; set; } = "";

    /// <summary>Opcional: botão que precisa estar segurado (combinação).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WhileHeld { get; set; }

    /// <summary>
    /// once (padrão) ou shortLong. Repetir e ligar/desligar são modos da MACRO desde o formato 3.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Mode { get; set; }

    /// <summary>A partir de quanto tempo segurado vale como clique longo (shortLong). Padrão 400.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LongPressMs { get; set; }

    public ActionDocument? Action { get; set; }

    /// <summary>Ação do clique longo (só no modo shortLong).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ActionDocument? LongAction { get; set; }
}

/// <summary>
/// Ação no JSON. O campo "type" diz qual classe usar (serialização polimórfica):
/// <c>{ "type": "keys", "keys": "Ctrl+C" }</c>, <c>{ "type": "macro", "macro": "Nome" }</c>...
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(KeysActionDocument), "keys")]
[JsonDerivedType(typeof(KeySequenceActionDocument), "keySequence")]
[JsonDerivedType(typeof(MouseClickActionDocument), "mouseClick")]
[JsonDerivedType(typeof(LaunchActionDocument), "launch")]
[JsonDerivedType(typeof(MediaActionDocument), "media")]
[JsonDerivedType(typeof(DisableActionDocument), "disable")]
[JsonDerivedType(typeof(MacroActionDocument), "macro")]
[JsonDerivedType(typeof(LayerActionDocument), "layer")]
public abstract class ActionDocument;

public sealed class KeysActionDocument : ActionDocument
{
    public string Keys { get; set; } = "";
}

public sealed class KeySequenceActionDocument : ActionDocument
{
    /// <summary>Combinações em ordem, ex.: ["Ctrl+A", "Ctrl+C"].</summary>
    public List<string> Sequence { get; set; } = [];

    /// <summary>Espera entre combinações. Padrão 20.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DelayMs { get; set; }
}

public sealed class MouseClickActionDocument : ActionDocument
{
    public string Button { get; set; } = "";
}

public sealed class LaunchActionDocument : ActionDocument
{
    /// <summary>Programa, arquivo, pasta ou URL. Aceita %VARIAVEIS%.</summary>
    public string Target { get; set; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Arguments { get; set; }
}

public sealed class MediaActionDocument : ActionDocument
{
    /// <summary>PlayPause, NextTrack, PreviousTrack, Stop, VolumeUp, VolumeDown ou Mute.</summary>
    public string Command { get; set; } = "";
}

public sealed class DisableActionDocument : ActionDocument;

public sealed class MacroActionDocument : ActionDocument
{
    /// <summary>Nome de uma macro da lista "macros".</summary>
    public string Macro { get; set; } = "";
}

/// <summary>Troca de camada: <c>{ "type": "layer", "layer": "Edição", "mode": "hold" }</c>.</summary>
public sealed class LayerActionDocument : ActionDocument
{
    /// <summary>Nome de uma camada do MESMO perfil.</summary>
    public string Layer { get; set; } = "";

    /// <summary>"hold" (padrão: segurar para ativar) ou "toggle" (alternar).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Mode { get; set; }
}

public sealed class MacroDocument
{
    public string Name { get; set; } = "";

    /// <summary>once (padrão), repeatWhileHeld, toggle ou sequence (três partes: onPress, whileHolding, onRelease).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Mode { get; set; }

    /// <summary>Intervalo entre repetições (repeatWhileHeld, toggle e a parte whileHolding da sequence). Padrão 100.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RepeatIntervalMs { get; set; }

    /// <summary>Passos (todos os modos, menos sequence, que usa as três listas abaixo).</summary>
    public List<MacroStepDocument> Steps { get; set; } = [];

    /// <summary>Modo sequence: passos ao apertar (uma vez).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<MacroStepDocument>? OnPress { get; set; }

    /// <summary>Modo sequence: passos repetidos enquanto o botão está segurado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<MacroStepDocument>? WhileHolding { get; set; }

    /// <summary>Modo sequence: passos ao soltar (uma vez).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<MacroStepDocument>? OnRelease { get; set; }
}

/// <summary>
/// Passo de macro no JSON, ex.: <c>{ "type": "keyDown", "key": "LShift" }</c>,
/// <c>{ "type": "delay", "ms": 50 }</c>, <c>{ "type": "randomDelay", "minMs": 20, "maxMs": 60 }</c>.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(KeyDownStepDocument), "keyDown")]
[JsonDerivedType(typeof(KeyUpStepDocument), "keyUp")]
[JsonDerivedType(typeof(MouseDownStepDocument), "mouseDown")]
[JsonDerivedType(typeof(MouseUpStepDocument), "mouseUp")]
[JsonDerivedType(typeof(ClickStepDocument), "click")]
[JsonDerivedType(typeof(WheelStepDocument), "wheel")]
[JsonDerivedType(typeof(DelayStepDocument), "delay")]
[JsonDerivedType(typeof(RandomDelayStepDocument), "randomDelay")]
public abstract class MacroStepDocument;

public sealed class KeyDownStepDocument : MacroStepDocument
{
    public string Key { get; set; } = "";
}

public sealed class KeyUpStepDocument : MacroStepDocument
{
    public string Key { get; set; } = "";
}

public sealed class MouseDownStepDocument : MacroStepDocument
{
    public string Button { get; set; } = "";
}

public sealed class MouseUpStepDocument : MacroStepDocument
{
    public string Button { get; set; } = "";
}

public sealed class ClickStepDocument : MacroStepDocument
{
    public string Button { get; set; } = "";
}

public sealed class WheelStepDocument : MacroStepDocument
{
    /// <summary>WheelUp, WheelDown, WheelLeft ou WheelRight.</summary>
    public string Button { get; set; } = "";
}

public sealed class DelayStepDocument : MacroStepDocument
{
    public int Ms { get; set; }
}

public sealed class RandomDelayStepDocument : MacroStepDocument
{
    public int MinMs { get; set; }

    public int MaxMs { get; set; }
}
