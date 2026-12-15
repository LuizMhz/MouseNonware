using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Mapping;

namespace MouseNonware.Engine.Profiles;

/// <summary>
/// Monta a tabela final de uma camada a partir das regras dela e (opcionalmente) da base.
/// </summary>
/// <remarks>
/// <para><b>Herança:</b> numa camada com herança, um botão sem regra própria usa a regra da base.
/// Assim a camada "Edição" só precisa listar o que MUDA.</para>
/// <para><b>Caminho de volta:</b> mesmo sem herança, os botões que trocam de camada na base
/// continuam valendo, para nunca ficar "preso" numa camada sem saída.</para>
/// <para>A mistura é feita UMA vez, ao carregar; o hook só consulta a tabela pronta.</para>
/// </remarks>
public static class LayerComposer
{
    public static MappingTable Compose(
        IReadOnlyList<DirectRule> own,
        IReadOnlyList<ChordRule> ownChords,
        MappingTable? baseTable,
        bool inheritBase,
        bool ignoreAllInjectedInput,
        ICollection<string> warnings,
        string where)
    {
        var direct = new List<DirectRule>(own);
        var chords = new List<ChordRule>(ownChords);

        if (baseTable is not null)
        {
            foreach (DirectRule rule in baseTable.DirectRules)
            {
                bool overridden = direct.Exists(r => r.Trigger == rule.Trigger);
                if (!overridden && (inheritBase || rule.Binding.Action is LayerAction))
                {
                    direct.Add(rule);
                }
            }

            if (inheritBase)
            {
                foreach (ChordRule rule in baseTable.ChordRules)
                {
                    if (!chords.Exists(c => c.HeldButton == rule.HeldButton && c.Trigger == rule.Trigger))
                    {
                        chords.Add(rule);
                    }
                }
            }
        }

        // Um botão segurado em combinações (ex.: X1 em "X1 + roda") só dispara a ação própria
        // uma vez, ao soltar. Então ele não pode repetir, nem trocar de camada.
        for (int i = direct.Count - 1; i >= 0; i--)
        {
            DirectRule rule = direct[i];
            if (!chords.Exists(c => c.HeldButton == rule.Trigger))
            {
                continue;
            }

            if (rule.Binding.Action is LayerAction)
            {
                warnings.Add($"{where}: {rule.Trigger} é usado em combinações e não pode trocar de camada; a regra foi ignorada.");
                direct.RemoveAt(i);
            }
            else if (rule.Binding.Mode != TriggerMode.Once)
            {
                warnings.Add($"{where}: {rule.Trigger} é usado em combinações, então só pode disparar \"uma vez\" (ao soltar). O modo foi trocado.");
                direct[i] = new DirectRule(rule.Trigger, new ButtonBinding(rule.Binding.Action));
            }
        }

        return new MappingTable(direct, chords, ignoreAllInjectedInput);
    }
}
