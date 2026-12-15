using System.IO;
using MouseNonware.Storage;
using Serilog;

namespace MouseNonware.App.Services;

/// <summary>
/// Preferências da interface: o que o X da janela faz e o tema. Valem na hora: cada mudança
/// é gravada em <c>preferences.json</c> imediatamente.
/// </summary>
public sealed class PreferencesService
{
    private readonly PreferencesStore _store;
    private readonly ILogger? _log;

    public PreferencesService(PreferencesStore store, ILogger? log = null)
    {
        _store = store;
        _log = log;
        Current = store.Load();
    }

    public Preferences Current { get; }

    public CloseAction CloseAction => Current.CloseAction;

    public AppTheme Theme => Current.Theme;

    /// <summary>Guarda a escolha. Se não der para gravar, ela vale até fechar o app (e o log registra).</summary>
    public void SetCloseAction(CloseAction action)
    {
        if (Current.CloseAction == action)
        {
            return;
        }

        Current.CloseAction = action;
        Persist();
    }

    public bool AutoUpdate => Current.AutoUpdate;

    /// <summary>Liga ou desliga a atualização automática (Opções → Atualizações).</summary>
    public void SetAutoUpdate(bool value)
    {
        if (Current.AutoUpdate == value)
        {
            return;
        }

        Current.AutoUpdate = value;
        Persist();
    }

    /// <summary>Guarda o tema escolhido em Opções → Aparência.</summary>
    public void SetTheme(AppTheme theme)
    {
        if (Current.Theme == theme)
        {
            return;
        }

        Current.Theme = theme;
        Persist();
    }

    private void Persist()
    {
        try
        {
            _store.Save(Current);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Warning(ex, "Não foi possível gravar as preferências");
        }
    }
}
