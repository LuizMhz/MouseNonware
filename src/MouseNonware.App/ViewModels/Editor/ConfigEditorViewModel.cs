using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MouseNonware.Engine.Devices;
using MouseNonware.Storage;
using MouseNonware.Storage.Catalog;

namespace MouseNonware.App.ViewModels.Editor;

/// <summary>
/// A configuração inteira em forma editável (perfis, camadas, regras, macros, exclusões e opções).
/// </summary>
/// <remarks>
/// <para>Trabalha numa CÓPIA, que a janela aplica sozinha logo depois de cada mudança (Fase 5). Ao aplicar, <see cref="ToDocument"/> monta
/// o mesmo formato do config.json, que passa pela MESMA validação usada ao abrir o arquivo
/// (ConfigMapper). Assim a tela nunca grava algo que o app não aceitaria.</para>
/// <para>Esta classe não conhece janelas nem WPF: dá para testar sem abrir a interface.</para>
/// </remarks>
public sealed partial class ConfigEditorViewModel : ObservableObject
{
    public const int MaxLayers = ConfigMapper.MaxLayers;

    private bool _leftButtonConfirmed;

    public ConfigEditorViewModel()
    {
        Profiles.CollectionChanged += (_, _) =>
        {
            for (int i = 0; i < Profiles.Count; i++)
            {
                Profiles[i].IsDefault = i == 0;
            }

            Tracker.MarkDirty();
        };
        Macros.CollectionChanged += (_, _) => Tracker.MarkDirty();
        Mice.CollectionChanged += (_, _) =>
        {
            foreach (MouseItemViewModel mouse in Mice)
            {
                mouse.RefreshDevicesText();
            }

            Tracker.MarkDirty();
        };
        ExcludedApps.CollectionChanged += (_, _) => Tracker.MarkDirty();
    }

    public ChangeTracker Tracker { get; } = new();

    /// <summary>Os cartões da tela inicial (Fase 6).</summary>
    public ObservableCollection<MouseItemViewModel> Mice { get; } = [];

    /// <summary>O mouse aberto: <see cref="Profiles"/> são os perfis dele.</summary>
    [ObservableProperty]
    public partial MouseItemViewModel? SelectedMouse { get; private set; }

    /// <summary>Perfis do mouse aberto (<see cref="SelectedMouse"/>).</summary>
    public ObservableCollection<ProfileViewModel> Profiles { get; } = [];

    public ObservableCollection<MacroItemViewModel> Macros { get; } = [];

    public ObservableCollection<string> ExcludedApps { get; } = [];

    [ObservableProperty]
    public partial string EmergencyHotkey { get; set; } = "Ctrl+Alt+Pause";

    [ObservableProperty]
    public partial bool ShowLayerToast { get; set; } = true;

    [ObservableProperty]
    public partial bool IgnoreAllInjectedInput { get; set; }

    /// <summary>Aviso ao trocar sozinho de mouse (Fase 6).</summary>
    [ObservableProperty]
    public partial bool ShowMouseToast { get; set; } = true;

    /// <summary>Pergunta ao usuário se aceita remapear o botão esquerdo (a janela preenche).</summary>
    public Func<bool>? ConfirmLeftButton { get; set; }

    /// <summary>O usuário confirmou o botão esquerdo nesta edição.</summary>
    public bool LeftButtonConfirmed => _leftButtonConfirmed;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(EmergencyHotkey) or nameof(ShowLayerToast) or nameof(IgnoreAllInjectedInput) or nameof(ShowMouseToast))
        {
            Tracker.MarkDirty();
        }
    }

    /// <summary>Confirma (uma vez por edição) o uso do botão esquerdo. Ao carregar, não pergunta.</summary>
    public bool ConfirmLeftButtonOnce()
    {
        if (_leftButtonConfirmed || Tracker.IsSuspended)
        {
            return true;
        }

        _leftButtonConfirmed = ConfirmLeftButton?.Invoke() ?? false;
        return _leftButtonConfirmed;
    }

    /// <summary>Marca o botão esquerdo como já confirmado (ex.: confirmado ao abrir o app).</summary>
    public void MarkLeftButtonConfirmed() => _leftButtonConfirmed = true;

    /// <summary>Troca todo o conteúdo pelo documento (sem marcar como alterado). Mantém aberto o mesmo mouse, se ele existir.</summary>
    public void Load(ConfigDocument document)
    {
        string? selectedId = SelectedMouse?.Id;
        using (Tracker.Suspend())
        {
            SelectedMouse = null;
            Profiles.Clear();
            Mice.Clear();
            Macros.Clear();
            ExcludedApps.Clear();
            EmergencyHotkey = document.EmergencyHotkey;
            ShowLayerToast = document.ShowLayerToast;
            ShowMouseToast = document.ShowMouseToast;
            IgnoreAllInjectedInput = document.IgnoreAllInjectedInput;
            foreach (string app in document.ExcludedApps)
            {
                ExcludedApps.Add(app);
            }

            // Macros primeiro: as regras dos perfis apontam para elas.
            foreach (MacroDocument macro in document.Macros)
            {
                var item = new MacroItemViewModel(this, macro.Name);
                item.Load(macro);

                Macros.Add(item);
            }

            foreach (MouseDocument mouseDocument in document.Mice)
            {
                string id = string.IsNullOrWhiteSpace(mouseDocument.Id) || Mice.Any(m => m.Id == mouseDocument.Id)
                    ? MouseDocument.NewId()
                    : mouseDocument.Id;
                var mouse = new MouseItemViewModel(this, id, mouseDocument.Name, mouseDocument.Model);
                mouse.Load(mouseDocument);
                foreach (ProfileDocument profile in mouseDocument.Profiles)
                {
                    var item = new ProfileViewModel(this, profile.Name);
                    item.Load(profile);
                    mouse.StashedProfiles.Add(item);
                }

                Mice.Add(mouse);
            }

            SelectMouse(Mice.FirstOrDefault(m => m.Id == selectedId) ?? Mice.FirstOrDefault());
        }

        Tracker.MarkClean();
    }

    /// <summary>Abre um mouse: as telas passam a mostrar os perfis dele (não conta como alteração).</summary>
    public void SelectMouse(MouseItemViewModel? mouse)
    {
        if (ReferenceEquals(mouse, SelectedMouse) && (mouse is null || Profiles.Count > 0))
        {
            return;
        }

        using (Tracker.Suspend())
        {
            if (SelectedMouse is not null && !ReferenceEquals(mouse, SelectedMouse))
            {
                SelectedMouse.StashedProfiles.Clear();
                SelectedMouse.StashedProfiles.AddRange(Profiles);
            }

            Profiles.Clear();
            if (mouse is not null)
            {
                foreach (ProfileViewModel profile in mouse.StashedProfiles)
                {
                    Profiles.Add(profile);
                }

                if (Profiles.Count == 0)
                {
                    AddProfile(ProfileDocument.DefaultName);
                }
            }

            SelectedMouse = mouse;
        }

        RefreshSummaries();
    }

    /// <summary>Perfis de qualquer mouse (os do aberto estão em <see cref="Profiles"/>).</summary>
    public IReadOnlyList<ProfileViewModel> ProfilesOf(MouseItemViewModel mouse) =>
        ReferenceEquals(mouse, SelectedMouse) ? Profiles : mouse.StashedProfiles;

    /// <summary>
    /// Adiciona um mouse do catálogo (com o perfil padrão vazio). Com <paramref name="device"/>,
    /// o aparelho fica ligado ao cartão (e sai de outro cartão que o tivesse).
    /// </summary>
    public MouseItemViewModel AddMouse(CatalogModel model, string? variant = null, MouseDevice? device = null)
    {
        string wanted = string.IsNullOrWhiteSpace(variant) ? model.FullName : $"{model.FullName} {variant.Trim()}";
        var mouse = new MouseItemViewModel(this, MouseDocument.NewId(), UniqueName(wanted, Mice.Select(m => m.Name)), model.Id);
        var profile = new ProfileViewModel(this, ProfileDocument.DefaultName);
        profile.AddLayer(LayerDocument.BaseName);
        mouse.StashedProfiles.Add(profile);
        if (device is not null)
        {
            LinkDevice(mouse, device);
        }

        Mice.Add(mouse);
        return mouse;
    }

    /// <summary>Liga o aparelho ao cartão (tirando de qualquer outro: um aparelho vale para um cartão só).</summary>
    public void LinkDevice(MouseItemViewModel mouse, MouseDevice device)
    {
        foreach (MouseItemViewModel other in Mice)
        {
            foreach (MouseDeviceDocument linked in other.Devices.Where(d => string.Equals(d.Key, device.Key, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                other.Devices.Remove(linked);
            }
        }

        mouse.Devices.Add(new MouseDeviceDocument
        {
            Key = device.Key,
            VendorId = device.VendorId.ToString("X4"),
            ProductId = device.ProductId.ToString("X4"),
            Name = device.Name,
        });
    }

    public void RemoveMouse(MouseItemViewModel mouse)
    {
        int index = Mice.IndexOf(mouse);
        if (index < 0)
        {
            return;
        }

        if (ReferenceEquals(mouse, SelectedMouse))
        {
            using (Tracker.Suspend())
            {
                SelectedMouse = null;
                Profiles.Clear();
            }
        }

        Mice.RemoveAt(index);
        if (SelectedMouse is null && Mice.Count > 0)
        {
            SelectMouse(Mice[Math.Min(index, Mice.Count - 1)]);
        }
    }

    public ConfigDocument ToDocument() => new()
    {
        EmergencyHotkey = EmergencyHotkey.Trim(),
        ShowLayerToast = ShowLayerToast,
        ShowMouseToast = ShowMouseToast,
        IgnoreAllInjectedInput = IgnoreAllInjectedInput,
        ExcludedApps = [.. ExcludedApps],
        Mice = [.. Mice.Select(m => m.ToDocument(ProfilesOf(m)))],
        Macros = [.. Macros.Select(m => m.ToDocument())],
    };

    /// <summary>Problemas que impediriam aplicar (os mesmos que o app mostraria ao abrir o arquivo).</summary>
    public IReadOnlyList<string> Validate() => ConfigMapper.BuildMice(ToDocument()).Errors;

    public MacroItemViewModel? FindMacro(string name) =>
        Macros.FirstOrDefault(m => string.Equals(m.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    public ProfileViewModel AddProfile(string name)
    {
        var profile = new ProfileViewModel(this, UniqueName(name, Profiles.Select(p => p.Name)));
        profile.AddLayer(LayerDocument.BaseName);
        Profiles.Add(profile);
        return profile;
    }

    /// <summary>Cópia completa de um perfil (feita pelo formato do arquivo: ida e volta).</summary>
    public ProfileViewModel DuplicateProfile(ProfileViewModel source)
    {
        ProfileDocument document = source.ToDocument();
        var copy = new ProfileViewModel(this, UniqueName($"{source.Name} (cópia)", Profiles.Select(p => p.Name)));
        using (Tracker.Suspend())
        {
            copy.Load(document);
        }

        Profiles.Insert(Profiles.IndexOf(source) + 1, copy);
        return copy;
    }

    public LayerViewModel AddLayer(ProfileViewModel profile)
    {
        int number = profile.Layers.Count + 1;
        return profile.AddLayer(UniqueName($"Camada {number}", profile.Layers.Select(l => l.Name)));
    }

    public MacroItemViewModel AddMacro()
    {
        var macro = new MacroItemViewModel(this, UniqueName($"Macro {Macros.Count + 1}", Macros.Select(m => m.Name)));
        Macros.Add(macro);
        return macro;
    }

    /// <summary>Regras (em qualquer perfil) que usam a macro.</summary>
    public int CountUses(MacroItemViewModel macro) => AllActions().Count(a => a.Kind == ActionKind.Macro && ReferenceEquals(a.Macro, macro));

    /// <summary>Regras do perfil que trocam para a camada.</summary>
    public static int CountUses(LayerViewModel layer) =>
        layer.Profile.Layers.SelectMany(l => l.AllBindings).SelectMany(b => new[] { b.Action, b.LongAction })
            .Count(a => a.Kind == ActionKind.Layer && ReferenceEquals(a.Layer, layer));

    /// <summary>Uma renomeação mudou textos de resumo em vários lugares.</summary>
    public void RefreshSummaries()
    {
        if (Tracker.IsSuspended)
        {
            return;
        }

        foreach (BindingViewModel binding in Profiles.SelectMany(p => p.Layers).SelectMany(l => l.AllBindings))
        {
            binding.RefreshSummary();
        }
    }

    /// <summary>"Nome", "Nome (2)", "Nome (3)"... o primeiro que ainda não existe.</summary>
    public static string UniqueName(string wanted, IEnumerable<string> existing)
    {
        var names = new HashSet<string>(existing.Select(n => n.Trim()), StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(wanted))
        {
            return wanted;
        }

        for (int i = 2; ; i++)
        {
            string candidate = $"{wanted} ({i})";
            if (!names.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>Ações de todos os mouses (uma macro pode estar em botões de mouses diferentes).</summary>
    private IEnumerable<ActionViewModel> AllActions() =>
        Mice.SelectMany(ProfilesOf).SelectMany(p => p.Layers).SelectMany(l => l.AllBindings).SelectMany(b => new[] { b.Action, b.LongAction });
}
