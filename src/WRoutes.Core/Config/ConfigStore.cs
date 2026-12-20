using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WRoutes.Core.Config;

/// <summary>Чтение и запись WRoutes.config.json (рядом с exe).</summary>
public static class ConfigStore
{
    public const string FileName = "WRoutes.config.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Путь по умолчанию — папка, где лежит exe.</summary>
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, FileName);

    /// <summary>
    /// Если файла нет — значения по умолчанию. Битый JSON или неверные значения дают
    /// CoreException(InvalidScenario); вызывающий сам решает, продолжить со значениями по умолчанию.
    /// </summary>
    public static SimulationConfig Load(string path)
    {
        if (!File.Exists(path))
        {
            return new SimulationConfig();
        }

        SimulationConfig? config;
        try
        {
            config = JsonSerializer.Deserialize<SimulationConfig>(File.ReadAllText(path), Options);
        }
        catch (JsonException error)
        {
            throw new CoreException(
                ErrorCode.InvalidScenario,
                $"конфиг «{path}»: некорректный JSON ({error.Message})");
        }

        if (config is null)
        {
            throw new CoreException(ErrorCode.InvalidScenario, $"конфиг «{path}» пуст");
        }

        config.Validate();
        return config;
    }

    /// <summary>Проверяет и атомарно сохраняет конфиг (через временный файл).</summary>
    public static void Save(SimulationConfig config, string path)
    {
        config.Validate();
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = path + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(config, Options));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
