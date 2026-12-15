using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Execution;
using MouseNonware.Engine.Profiles;

namespace MouseNonware.Engine.Mapping;

/// <summary>
/// Decide, para cada evento de mouse, se ele passa ou é bloqueado, e avisa a fila de execução.
/// É o "cérebro" que o callback do hook consulta.
/// </summary>
/// <remarks>
/// <para><b>Regras de desempenho</b> (este código roda DENTRO do callback do hook):
/// nada de alocação, I/O, log ou lock. Só leitura de arrays e uma escrita na fila.</para>
///
/// <para><b>Thread:</b> <see cref="OnMouseEvent"/> só é chamado pela thread do hook, então o
/// estado por botão não precisa de lock. <see cref="UpdateTable"/> e <see cref="SetPaused"/>
/// podem vir de outras threads e só trocam um campo volátil.</para>
///
/// <para><b>Máquina de estados por botão</b> (garante que não sobra botão "preso"):</para>
/// <code>
///            apertou, mapeado            soltou (bloqueia SEMPRE)
///   Idle ───────────────────────► Blocked ─────────────────────────► Idle
///     │
///     │ apertou, não mapeado/pausado   soltou (repassa SEMPRE)
///     └───────────────────────────► Passed ─────────────────────────► Idle
/// </code>
/// <para>A decisão do "soltar" depende só do estado gravado no "apertar", nunca da tabela atual.
/// Se o mapeamento mudar ou o app for pausado com o botão segurado, o par continua consistente:
/// um aplicativo nunca recebe um "soltar" sem ter recebido o "apertar" (ou o contrário).</para>
///
/// <para><b>Eventos para a fila:</b> o roteador não executa nada. Ele avisa "apertou" (Pressed)
/// e "soltou" (Released) com o binding gravado no apertar, e o despachante aplica o modo
/// (uma vez, repetir, alternar, curto/longo).</para>
///
/// <para><b>Botão modificador</b> (segurado numa combinação, ex.: X1 em "X1 + roda"):
/// a ação própria dele dispara ao SOLTAR (uma vez), e só se nenhuma combinação foi usada.
/// Se ele não tiver ação própria, o clique original é reenviado ao soltar.</para>
///
/// <para><b>Perfis e camadas</b> (Fase 3): o roteador guarda o perfil ativo (trocado por outra
/// thread quando o programa em foco muda) e qual camada dele está valendo. Trocar de camada é
/// feito AQUI, na thread do hook, para o próximo clique já usar a camada nova. A camada efetiva é:
/// a do botão/atalho "segurar" apertado mais recentemente; se não houver nenhum, a escolhida pelo
/// "alternar" (ou a base). Quando o perfil muda, a camada volta para a base.</para>
/// </remarks>
public sealed class InputRouter
{
    private enum ButtonState : byte
    {
        Idle,
        Blocked,
        Passed,
    }

    private readonly ITriggerSink _sink;
    private readonly ButtonState[] _state = new ButtonState[MouseButtons.Count];
    private readonly bool[] _chordUsed = new bool[MouseButtons.Count];

    // Binding de um botão modificador, disparado ao soltar se não houve combinação.
    private readonly ButtonBinding?[] _deferred = new ButtonBinding?[MouseButtons.Count];

    // Binding de um botão normal enquanto está apertado (para o Released usar o MESMO binding).
    private readonly ButtonBinding?[] _active = new ButtonBinding?[MouseButtons.Count];

    // Camadas "segurar" ativas: uma posição por botão + uma para o atalho de teclado.
    // _holdTarget = camada que o botão ativou (-1 = nenhum); _holdOrder = ordem do aperto.
    private const int HotkeySlot = MouseButtons.Count;
    private readonly int[] _holdTarget = new int[MouseButtons.Count + 1];
    private readonly long[] _holdOrder = new long[MouseButtons.Count + 1];
    private long _holdCounter;

    private CompiledProfile _profile;      // escrito por outras threads (troca de referência)
    private CompiledProfile _layerOwner;   // perfil ao qual _layer se refere (só a thread do hook)
    private int _toggledLayer;             // camada escolhida pelos "alternar" (0 = base)
    private int _layer;                    // camada efetiva agora
    private volatile bool _paused;

    // Cópias para a interface ler de outra thread (escritas só quando a camada muda).
    private CompiledProfile _publishedOwner;
    private volatile int _publishedLayer;
    private volatile int _layerChangeCount;

    public InputRouter(ITriggerSink sink, MappingTable? table = null)
    {
        _sink = sink;
        _profile = table is null ? CompiledProfile.Empty : CompiledProfile.FromTable(table);
        _layerOwner = _profile;
        _publishedOwner = _profile;
        Array.Fill(_holdTarget, -1);
    }

    public bool IsPaused => _paused;

    public CompiledProfile ActiveProfile => Volatile.Read(ref _profile);

    /// <summary>Índice da camada ativa do <see cref="ActiveProfile"/> (0 = base).</summary>
    public int ActiveLayerIndex
    {
        get
        {
            int layer = _publishedLayer;
            CompiledProfile profile = ActiveProfile;
            return ReferenceEquals(Volatile.Read(ref _publishedOwner), profile) && layer < profile.Layers.Length ? layer : 0;
        }
    }

    /// <summary>Aumenta a cada troca de camada (a interface usa para mostrar o aviso).</summary>
    public int LayerChangeCount => _layerChangeCount;

    /// <summary>Tabela que vale agora (perfil e camada ativos).</summary>
    public MappingTable Table => ActiveProfile.Layers[ActiveLayerIndex].Table;

    /// <summary>Troca o perfil de uma vez (operação atômica de referência). Qualquer thread.</summary>
    public void UpdateProfile(CompiledProfile profile) => Volatile.Write(ref _profile, profile);

    /// <summary>Atalho para um perfil de uma camada só com esta tabela.</summary>
    public void UpdateTable(MappingTable table) => UpdateProfile(CompiledProfile.FromTable(table));

    /// <summary>Pausado: todo evento NOVO passa direto. Botões já bloqueados continuam em par.</summary>
    public void SetPaused(bool paused) => _paused = paused;

    /// <summary>Chamado pelo hook para cada evento de botão ou roda (nunca para movimento).</summary>
    public HookDecision OnMouseEvent(in MouseInputEvent e)
    {
        // Anti-loop: o que o próprio app simulou nunca é remapeado de novo.
        if (e.IsOwnInjection)
        {
            return HookDecision.Pass;
        }

        MappingTable table = CurrentTable();
        if (e.IsInjected && table.IgnoreAllInjectedInput)
        {
            return HookDecision.Pass;
        }

        return e.Transition switch
        {
            MouseTransition.Down => OnDown(e.Button, table),
            MouseTransition.Up => OnUp(e.Button),
            MouseTransition.Wheel => OnWheel(e.Button, table),
            _ => HookDecision.Pass,
        };
    }

    private HookDecision OnDown(MouseButton button, MappingTable table)
    {
        int i = (int)button;
        if (_holdTarget[i] >= 0)
        {
            EndHold(i); // "apertar" de novo sem ter visto o "soltar": encerra a camada antiga
        }

        _chordUsed[i] = false;
        _deferred[i] = null;
        _active[i] = null;

        if (_paused)
        {
            _state[i] = ButtonState.Passed;
            return HookDecision.Pass;
        }

        // 1) Este botão completa uma combinação? (ex.: X1 segurado + X2)
        if (TryFireChord(button, table))
        {
            _state[i] = ButtonState.Blocked;
            return HookDecision.Block;
        }

        ButtonBinding? direct = table.GetDirect(button);

        // Troca de camada: aplicada aqui mesmo, sem passar pela fila.
        if (direct?.Action is LayerAction layerAction)
        {
            _state[i] = ButtonState.Blocked;
            if (layerAction.Mode == LayerSwitchMode.Hold)
            {
                BeginHold(i, layerAction.LayerIndex);
            }
            else
            {
                ToggleLayer(layerAction.LayerIndex);
            }

            return HookDecision.Block;
        }

        bool isModifier = table.IsChordModifier(button);

        // 2) Botão sem regra nenhuma: segue normal para o Windows.
        if (direct is null && !isModifier)
        {
            _state[i] = ButtonState.Passed;
            return HookDecision.Pass;
        }

        _state[i] = ButtonState.Blocked;
        if (isModifier)
        {
            // 3) Modificador: espera o "soltar" para saber se houve combinação.
            _deferred[i] = direct ?? MappingTable.GetReplayBinding(button);
        }
        else
        {
            // 4) Mapeamento simples: avisa "apertou"; o modo decide o resto.
            _active[i] = direct;
            _sink.TryEnqueue(new TriggerEvent(TriggerSignal.Pressed, button, direct!));
        }

        return HookDecision.Block;
    }

    private HookDecision OnUp(MouseButton button)
    {
        int i = (int)button;
        ButtonState previous = _state[i];
        _state[i] = ButtonState.Idle;

        if (previous != ButtonState.Blocked)
        {
            // Passed (ou Idle: o app começou com o botão já segurado) => repassa.
            return HookDecision.Pass;
        }

        // Botão de camada "segurar": soltar devolve a camada anterior.
        if (_holdTarget[i] >= 0)
        {
            EndHold(i);
            return HookDecision.Block;
        }

        ButtonBinding? deferred = _deferred[i];
        ButtonBinding? active = _active[i];
        _deferred[i] = null;
        _active[i] = null;

        if (deferred is not null)
        {
            if (!_chordUsed[i] && !_paused)
            {
                _sink.TryEnqueue(new TriggerEvent(TriggerSignal.Fired, button, deferred));
            }
        }
        else if (active is not null)
        {
            // Pausado no meio: "Aborted" para o que estiver rodando sem disparar o clique curto.
            TriggerSignal signal = _paused ? TriggerSignal.Aborted : TriggerSignal.Released;
            _sink.TryEnqueue(new TriggerEvent(signal, button, active));
        }

        return HookDecision.Block; // o "apertar" foi bloqueado, então o "soltar" também é.
    }

    private HookDecision OnWheel(MouseButton direction, MappingTable table)
    {
        if (_paused)
        {
            return HookDecision.Pass;
        }

        if (TryFireChord(direction, table))
        {
            return HookDecision.Block;
        }

        ButtonBinding? direct = table.GetDirect(direction);
        if (direct is null)
        {
            return HookDecision.Pass;
        }

        if (direct.Action is LayerAction layerAction)
        {
            ToggleLayer(layerAction.LayerIndex); // a roda não tem "soltar": só alterna
            return HookDecision.Block;
        }

        _sink.TryEnqueue(new TriggerEvent(TriggerSignal.Fired, direction, direct));
        return HookDecision.Block;
    }

    private bool TryFireChord(MouseButton trigger, MappingTable table)
    {
        foreach (ChordRule rule in table.GetChords(trigger))
        {
            int held = (int)rule.HeldButton;
            // O modificador precisa ter sido CAPTURADO (Blocked). Se ele passou direto
            // (ex.: app estava pausado quando foi apertado), não vale como modificador.
            if (_state[held] == ButtonState.Blocked && _deferred[held] is not null)
            {
                _chordUsed[held] = true;
                _sink.TryEnqueue(new TriggerEvent(TriggerSignal.Fired, trigger, rule.Binding));
                return true;
            }
        }

        return false;
    }

    // ---------------------------------------------------------------------------------------
    // Camadas (tudo isto roda só na thread do hook)
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// Atalho de teclado de camada (WM_HOTKEY). Chamado pela thread do hook.
    /// </summary>
    /// <param name="pressed">Verdadeiro ao apertar; falso quando o atalho "segurar" é solto.</param>
    public void OnLayerHotkey(int layerIndex, LayerSwitchMode mode, bool pressed)
    {
        SyncProfile();
        if (!pressed)
        {
            if (_holdTarget[HotkeySlot] >= 0)
            {
                EndHold(HotkeySlot);
            }

            return;
        }

        if (_paused || (uint)layerIndex >= (uint)_layerOwner.Layers.Length)
        {
            return;
        }

        if (mode == LayerSwitchMode.Hold)
        {
            BeginHold(HotkeySlot, layerIndex);
        }
        else
        {
            ToggleLayer(layerIndex);
        }
    }

    /// <summary>
    /// Esquece botões segurados e camadas. Usado quando o hook volta depois de ficar desligado
    /// (programa excluído): os "soltar" desse período nunca chegaram. Chamar na thread do hook.
    /// </summary>
    public void ResetButtons()
    {
        Array.Clear(_state);
        Array.Clear(_chordUsed);
        Array.Clear(_deferred);
        Array.Clear(_active);
        Array.Fill(_holdTarget, -1);
        _toggledLayer = 0;
        SetLayer(0);
    }

    private MappingTable CurrentTable()
    {
        SyncProfile();
        return _layerOwner.Layers[_layer].Table;
    }

    /// <summary>Se o perfil mudou desde o último evento, volta para a camada base.</summary>
    private void SyncProfile()
    {
        CompiledProfile profile = Volatile.Read(ref _profile);
        if (ReferenceEquals(profile, _layerOwner))
        {
            return;
        }

        _layerOwner = profile;
        _toggledLayer = 0;
        // Botões de camada ainda segurados continuam "Blocked" (o soltar deles segue bloqueado),
        // mas não mandam mais na camada do perfil novo.
        Array.Fill(_holdTarget, -1);
        SetLayer(0);
    }

    private void BeginHold(int slot, int layerIndex)
    {
        if ((uint)layerIndex >= (uint)_layerOwner.Layers.Length)
        {
            return;
        }

        _holdTarget[slot] = layerIndex;
        _holdOrder[slot] = ++_holdCounter;
        SetLayer(layerIndex);
    }

    private void EndHold(int slot)
    {
        _holdTarget[slot] = -1;
        SetLayer(EffectiveLayer());
    }

    private void ToggleLayer(int layerIndex)
    {
        if ((uint)layerIndex >= (uint)_layerOwner.Layers.Length)
        {
            return;
        }

        _toggledLayer = _toggledLayer == layerIndex ? 0 : layerIndex;
        SetLayer(EffectiveLayer());
    }

    /// <summary>O "segurar" mais recente ainda apertado vence; sem nenhum, vale o "alternar".</summary>
    private int EffectiveLayer()
    {
        int layer = _toggledLayer;
        long newest = 0;
        for (int slot = 0; slot < _holdTarget.Length; slot++)
        {
            if (_holdTarget[slot] >= 0 && _holdOrder[slot] > newest)
            {
                newest = _holdOrder[slot];
                layer = _holdTarget[slot];
            }
        }

        return layer;
    }

    private void SetLayer(int layer)
    {
        bool changed = layer != _layer;
        _layer = layer;
        Volatile.Write(ref _publishedOwner, _layerOwner);
        _publishedLayer = layer;
        if (changed)
        {
            _layerChangeCount++; // só esta thread escreve; a interface só lê
        }
    }
}
