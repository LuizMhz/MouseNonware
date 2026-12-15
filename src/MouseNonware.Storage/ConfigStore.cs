namespace MouseNonware.Storage;

/// <summary>Resultado de carregar a configuração.</summary>
/// <param name="Document">A configuração lida (ou a padrão, se o arquivo não existia).</param>
/// <param name="CreatedDefault">O arquivo não existia e foi criado com o padrão.</param>
/// <param name="Error">Mensagem de erro se o arquivo existe mas não pôde ser lido.</param>
/// <param name="Notice">Aviso informativo (ex.: o arquivo foi convertido de uma versão antiga).</param>
public sealed record ConfigLoadResult(ConfigDocument? Document, bool CreatedDefault, string? Error, string? Notice = null);

/// <summary>Lê e grava o config.json no disco, com backups automáticos.</summary>
/// <remarks>
/// <para><b>Backup antes de salvar:</b> a versão anterior do arquivo é copiada para a pasta
/// "backups" com data e hora no nome (config-20261214-233000-1234567.json). Ficam as
/// <see cref="MaxBackups"/> mais recentes.</para>
/// <para><b>Antes de migrar:</b> o arquivo antigo é guardado como "pre-migracao-v1-....json",
/// que nunca é apagado automaticamente (é a última cópia no formato antigo).</para>
/// </remarks>
public sealed class ConfigStore
{
    public const int MaxBackups = 10;

    public ConfigStore(string filePath)
    {
        FilePath = filePath;
        BackupDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(filePath))!, "backups");
    }

    public string FilePath { get; }

    public string BackupDirectory { get; }

    /// <summary>Lê o arquivo. Se ele não existir, cria um com o mapeamento padrão.</summary>
    public ConfigLoadResult LoadOrCreateDefault()
    {
        if (!File.Exists(FilePath))
        {
            ConfigDocument defaults = ConfigDocument.CreateForNewInstall();
            Save(defaults);
            return new ConfigLoadResult(defaults, CreatedDefault: true, Error: null);
        }

        try
        {
            string json = File.ReadAllText(FilePath);
            ConfigDocument document = ConfigSerializer.Deserialize(json, out int originalVersion, out IReadOnlyList<string> notes);
            if (originalVersion == ConfigDocument.CurrentFormatVersion)
            {
                return new ConfigLoadResult(document, CreatedDefault: false, Error: null);
            }

            // Arquivo antigo: guarda o original e grava já no formato novo.
            string backup = CreateBackup($"pre-migracao-v{originalVersion}");
            Save(document, backupPrevious: false);
            return new ConfigLoadResult(document, CreatedDefault: false, Error: null,
                Notice: $"A configuração foi convertida do formato {originalVersion} para o {ConfigDocument.CurrentFormatVersion}. O original foi guardado em {backup}."
                    + string.Concat(notes.Select(note => Environment.NewLine + "• " + note)));
        }
        catch (Exception ex) when (ex is ConfigFormatException or IOException or UnauthorizedAccessException)
        {
            return new ConfigLoadResult(null, CreatedDefault: false, Error: ex.Message);
        }
    }

    /// <summary>
    /// Grava de forma segura: escreve num arquivo temporário e só depois troca pelo original.
    /// Se o app cair no meio, o config.json antigo continua inteiro.
    /// </summary>
    /// <param name="backupPrevious">Copiar a versão anterior para a pasta de backups antes.</param>
    public void Save(ConfigDocument document, bool backupPrevious = true)
    {
        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, ConfigSerializer.Serialize(document));
        if (backupPrevious && File.Exists(FilePath))
        {
            CreateBackup("config");
            PruneBackups();
        }

        File.Move(temp, FilePath, overwrite: true);
    }

    /// <summary>Backups automáticos, do mais novo para o mais antigo.</summary>
    public IReadOnlyList<string> ListBackups() =>
        Directory.Exists(BackupDirectory)
            ? [.. Directory.GetFiles(BackupDirectory, "config-*.json").OrderByDescending(Path.GetFileName, StringComparer.Ordinal)]
            : [];

    private string CreateBackup(string prefix)
    {
        Directory.CreateDirectory(BackupDirectory);
        // Data com 7 casas de fração de segundo: o nome ordena pela data e não se repete.
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fffffff");
        string path = Path.Combine(BackupDirectory, $"{prefix}-{stamp}.json");
        for (int n = 2; File.Exists(path); n++)
        {
            path = Path.Combine(BackupDirectory, $"{prefix}-{stamp}-{n}.json");
        }

        File.Copy(FilePath, path);
        return path;
    }

    private void PruneBackups()
    {
        foreach (string old in ListBackups().Skip(MaxBackups))
        {
            File.Delete(old);
        }
    }
}
