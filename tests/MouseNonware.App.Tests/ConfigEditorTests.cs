using MouseNonware.App.ViewModels;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Engine;
using MouseNonware.Engine.Macros;
using MouseNonware.Engine.Mapping;
using MouseNonware.Storage;

namespace MouseNonware.App.Tests;

/// <summary>
/// O editor da Fase 4 trabalha sobre o MESMO formato do arquivo. Estes testes garantem que abrir e
/// salvar pela tela não muda nada que o usuário não mexeu, e que renomear não quebra referências.
/// </summary>
public class ConfigEditorTests
{
    /// <summary>Configuração com quase tudo: perfis, apps, camadas, atalhos, combinações, modos e macros.</summary>
    private static ConfigDocument Sample() => new()
    {
        EmergencyHotkey = "Ctrl+Alt+F12",
        ShowLayerToast = false,
        IgnoreAllInjectedInput = true,
        ExcludedApps = ["VALORANT-Win64-Shipping.exe", @"D:\Jogos\anticheat.exe"],
        Macros =
        [
            new MacroDocument
            {
                Name = "Assinatura",
                Steps =
                [
                    new KeyDownStepDocument { Key = "LShift" },
                    new ClickStepDocument { Button = "Left" },
                    new DelayStepDocument { Ms = 30 },
                    new RandomDelayStepDocument { MinMs = 10, MaxMs = 20 },
                    new KeyUpStepDocument { Key = "LShift" },
                ],
            },
            new MacroDocument
            {
                Name = "Copiar tudo",
                Mode = "repeatWhileHeld",
                RepeatIntervalMs = 50,
                Steps = [new KeyDownStepDocument { Key = "LControl" }, new KeyDownStepDocument { Key = "A" }, new KeyUpStepDocument { Key = "A" }, new KeyUpStepDocument { Key = "LControl" }],
            },
            new MacroDocument
            {
                Name = "Clique automático",
                Mode = "toggle",
                RepeatIntervalMs = 200,
                Steps = [new ClickStepDocument { Button = "Left" }],
            },
        ],
        Profiles =
        [
            new ProfileDocument
            {
                Name = "Padrão",
                Layers =
                [
                    new LayerDocument
                    {
                        Name = "Base",
                        Bindings =
                        [
                            new() { Button = "Middle", Action = new LaunchActionDocument { Target = "notepad.exe", Arguments = "x.txt" } },
                            new() { Button = "XButton1", Mode = "shortLong", LongPressMs = 500, Action = new KeysActionDocument { Keys = "Ctrl+C" }, LongAction = new MacroActionDocument { Macro = "Assinatura" } },
                            new() { Button = "XButton2", Action = new LayerActionDocument { Layer = "Edição" } },
                            new() { Button = "WheelUp", WhileHeld = "Middle", Action = new MediaActionDocument { Command = "VolumeUp" } },
                        ],
                    },
                    new LayerDocument
                    {
                        Name = "Edição",
                        Hotkey = "Ctrl+Alt+E",
                        HotkeyMode = "hold",
                        InheritBase = false,
                        Bindings =
                        [
                            new() { Button = "Right", Action = new MacroActionDocument { Macro = "Copiar tudo" } },
                            new() { Button = "Middle", Action = new LayerActionDocument { Layer = "Base", Mode = "toggle" } },
                            new() { Button = "XButton1", Action = new KeySequenceActionDocument { Sequence = ["Ctrl+A", "Ctrl+C"], DelayMs = 40 } },
                        ],
                    },
                ],
            },
            new ProfileDocument
            {
                Name = "Chrome",
                Apps = ["chrome.exe"],
                Layers =
                [
                    new LayerDocument
                    {
                        Name = "Base",
                        Bindings =
                        [
                            new() { Button = "XButton1", Action = new MacroActionDocument { Macro = "Clique automático" } },
                            new() { Button = "XButton2", Mode = "shortLong", Action = new MacroActionDocument { Macro = "Clique automático" }, LongAction = new MouseClickActionDocument { Button = "Right" } },
                            new() { Button = "WheelDown", Action = new DisableActionDocument() },
                        ],
                    },
                ],
            },
        ],
    };

    private static ConfigEditorViewModel Load(ConfigDocument document)
    {
        var editor = new ConfigEditorViewModel { ConfirmLeftButton = () => true };
        editor.Load(document);
        return editor;
    }

    [Fact]
    public void OpenAndSave_WithoutEdits_KeepsTheFileIdentical()
    {
        ConfigDocument original = Sample();
        ConfigDocument saved = Load(original).ToDocument();
        Assert.Equal(ConfigSerializer.Serialize(original), ConfigSerializer.Serialize(saved));
    }

    [Fact]
    public void Sample_IsValid() => Assert.Empty(Load(Sample()).Validate());

    [Fact]
    public void Loading_DoesNotCountAsChange()
    {
        ConfigEditorViewModel editor = Load(Sample());
        Assert.False(editor.Tracker.IsDirty);
        editor.ToDocument();
        Assert.False(editor.Tracker.IsDirty);
    }

    [Fact]
    public void EditingAnything_MarksAsChanged()
    {
        ConfigEditorViewModel editor = Load(Sample());
        editor.Profiles[1].Layers[0].GetDirect(MouseButton.Middle).Action.Kind = ActionKind.Keys;
        Assert.True(editor.Tracker.IsDirty);

        editor.Tracker.MarkClean();
        editor.Macros[0].Steps[2].Ms = 99; // editar DENTRO de um passo também conta
        Assert.True(editor.Tracker.IsDirty);

        editor.Tracker.MarkClean();
        editor.ExcludedApps.Add("jogo.exe");
        Assert.True(editor.Tracker.IsDirty);
    }

    [Fact]
    public void RenamingMacro_UpdatesEveryRuleThatUsesIt()
    {
        ConfigEditorViewModel editor = Load(Sample());
        editor.Macros[0].Name = "Assinatura nova";

        BindingDocument rule = editor.ToDocument().Profiles[0].Layers[0].Bindings.Single(b => b.Button == "XButton1");
        Assert.Equal("Assinatura nova", Assert.IsType<MacroActionDocument>(rule.LongAction).Macro);
    }

    [Fact]
    public void RenamingLayer_UpdatesLayerSwitches()
    {
        ConfigEditorViewModel editor = Load(Sample());
        editor.Profiles[0].Layers[1].Name = "Vídeo";

        ConfigDocument document = editor.ToDocument();
        BindingDocument rule = document.Profiles[0].Layers[0].Bindings.Single(b => b.Button == "XButton2");
        Assert.Equal("Vídeo", Assert.IsType<LayerActionDocument>(rule.Action).Layer);
        Assert.Empty(editor.Validate());
    }

    [Fact]
    public void DeletingUsedMacro_IsReportedOnValidation()
    {
        ConfigEditorViewModel editor = Load(Sample());
        Assert.Equal(1, editor.CountUses(editor.Macros[0]));
        editor.Macros.RemoveAt(0);

        Assert.Contains(editor.Validate(), e => e.Contains("Assinatura", StringComparison.Ordinal));
    }

    [Fact]
    public void UnknownButton_IsKeptAsIs_AndReported()
    {
        ConfigDocument document = Sample();
        document.Profiles[1].Layers[0].Bindings.Add(new BindingDocument { Button = "Button7", Action = new KeysActionDocument { Keys = "A" } });

        ConfigEditorViewModel editor = Load(document);
        Assert.Contains(editor.ToDocument().Profiles[1].Layers[0].Bindings, b => b.Button == "Button7");
        Assert.NotEmpty(editor.Validate());
    }

    [Fact]
    public void ClearingAction_RemovesTheRule()
    {
        ConfigEditorViewModel editor = Load(Sample());
        editor.Profiles[1].Layers[0].GetDirect(MouseButton.WheelDown).Action.Kind = ActionKind.None;
        Assert.DoesNotContain(editor.ToDocument().Profiles[1].Layers[0].Bindings, b => b.Button == "WheelDown");
    }

    [Fact]
    public void ModeIsNotWritten_WhenTheActionCannotRepeat()
    {
        ConfigEditorViewModel editor = Load(Sample());
        BindingViewModel binding = editor.Profiles[1].Layers[0].GetDirect(MouseButton.XButton2);
        binding.Action.Kind = ActionKind.Disable; // "desativar" não tem curto/longo

        BindingDocument rule = editor.ToDocument().Profiles[1].Layers[0].Bindings.Single(b => b.Button == "XButton2");
        Assert.Null(rule.Mode);
        Assert.Null(rule.LongAction);
    }

    [Fact]
    public void LeftButton_AsksOnce_AndUndoesWhenRefused()
    {
        int asked = 0;
        var editor = new ConfigEditorViewModel { ConfirmLeftButton = () => ++asked > 1 };
        editor.Load(Sample());
        ActionViewModel left = editor.Profiles[0].Layers[0].GetDirect(MouseButton.Left).Action;

        left.Kind = ActionKind.Keys; // primeira pergunta: "não"
        Assert.Equal(ActionKind.None, left.Kind);

        left.Kind = ActionKind.Keys; // segunda pergunta: "sim"
        Assert.Equal(ActionKind.Keys, left.Kind);

        left.Kind = ActionKind.Media; // já confirmado: não pergunta de novo
        Assert.Equal(2, asked);
    }

    [Fact]
    public void LeftButtonAlreadyInFile_DoesNotAskWhenLoading()
    {
        ConfigDocument document = Sample();
        document.Profiles[1].Layers[0].Bindings.Add(new BindingDocument { Button = "Left", Action = new KeysActionDocument { Keys = "A" } });
        var editor = new ConfigEditorViewModel { ConfirmLeftButton = () => throw new InvalidOperationException("não devia perguntar") };
        editor.Load(document);
        Assert.Equal(ActionKind.Keys, editor.Profiles[1].Layers[0].GetDirect(MouseButton.Left).Action.Kind);
    }

    [Fact]
    public void DuplicateProfile_IsIndependent_AndPointsToItsOwnLayers()
    {
        ConfigEditorViewModel editor = Load(Sample());
        ProfileViewModel copy = editor.DuplicateProfile(editor.Profiles[0]);

        Assert.Equal("Padrão (cópia)", copy.Name);
        Assert.Same(copy.Layers[1], copy.Layers[0].GetDirect(MouseButton.XButton2).Action.Layer);

        copy.Layers[0].GetDirect(MouseButton.Middle).Action.Target = "calc.exe";
        Assert.Equal("notepad.exe", editor.Profiles[0].Layers[0].GetDirect(MouseButton.Middle).Action.Target);
    }

    [Fact]
    public void FirstProfile_IsTheDefault_AfterReordering()
    {
        ConfigEditorViewModel editor = Load(Sample());
        Assert.True(editor.Profiles[0].IsDefault);
        editor.Profiles.Move(1, 0);
        Assert.True(editor.Profiles[0].IsDefault);
        Assert.Equal("Chrome", editor.Profiles[0].Name);
        Assert.False(editor.Profiles[1].IsDefault);
    }

    [Theory]
    [InlineData("Macro 1", new[] { "Macro 2" }, "Macro 1")]
    [InlineData("Macro 1", new[] { "macro 1" }, "Macro 1 (2)")]
    [InlineData("A", new[] { "A", "A (2)" }, "A (3)")]
    public void UniqueName(string wanted, string[] existing, string expected) =>
        Assert.Equal(expected, ConfigEditorViewModel.UniqueName(wanted, existing));

    [Fact]
    public void NewLayer_GetsNextFreeName_AndInheritsBase()
    {
        ConfigEditorViewModel editor = Load(Sample());
        LayerViewModel layer = editor.AddLayer(editor.Profiles[1]);
        Assert.Equal("Camada 2", layer.Name);
        Assert.True(layer.InheritBase);
        Assert.False(layer.IsBase);
        Assert.Null(editor.ToDocument().Profiles[1].Layers[1].InheritBase); // padrão não é escrito
    }

    [Fact]
    public void Summaries_AreReadable()
    {
        ConfigEditorViewModel editor = Load(Sample());
        LayerViewModel baseLayer = editor.Profiles[0].Layers[0];
        Assert.Equal("Ctrl+C · curto/longo (longo: Macro: Assinatura)", baseLayer.GetDirect(MouseButton.XButton1).Summary);
        Assert.Equal("Abrir: notepad.exe", baseLayer.GetDirect(MouseButton.Middle).Summary);
        Assert.Equal("Com Meio segurado: Volume +", baseLayer.Chords[0].Summary);
        Assert.Equal("Camada \"Edição\" (segurar)", baseLayer.GetDirect(MouseButton.XButton2).Summary);
    }

    [Fact]
    public void ButtonModes_AreOnlyNormalAndShortLong() =>
        Assert.Equal([TriggerMode.Once, TriggerMode.ShortLong], Labels.TriggerModes.Select(c => c.Value));

    [Fact]
    public void MacroModeChoices_CoverEveryMacroMode() =>
        Assert.Equal(Enum.GetValues<MacroMode>(), Labels.MacroModes.Select(c => c.Value));

    [Fact]
    public void MacroMode_IsKept_AndCanBeChanged()
    {
        ConfigEditorViewModel editor = Load(Sample());
        MacroItemViewModel copy = editor.FindMacro("Copiar tudo")!;
        Assert.Equal(MacroMode.RepeatWhileHeld, copy.Mode);
        Assert.Equal("4 passos · repete segurando", copy.ModeText);

        copy.Mode = MacroMode.Once;
        MacroDocument saved = editor.ToDocument().Macros.Single(m => m.Name == "Copiar tudo");
        Assert.Null(saved.Mode);
        Assert.Null(saved.RepeatIntervalMs); // sem repetição, o intervalo não vai para o arquivo
        Assert.True(editor.Tracker.IsDirty);
    }
}
