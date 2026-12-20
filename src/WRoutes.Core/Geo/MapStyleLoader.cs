using System.IO;

namespace WRoutes.Core.Geo;

/// <summary>
/// Готовит стиль карты: локальный офлайн-набор (папка map рядом с приложением)
/// или онлайн-фолбэк, если набора нет.
/// </summary>
public static class MapStyleLoader
{
    public const string OnlineFallback = "https://tiles.openfreemap.org/styles/liberty";

    /// <summary>
    /// Если задан override (URL или JSON) — возвращает его как есть. Иначе ищет
    /// style.template.json в папке map и подставляет в плейсхолдеры file://-пути.
    /// </summary>
    public static string Resolve(string? overrideStyle) => Resolve(false, overrideStyle);

    /// <summary>
    /// Возвращает стиль карты: override (URL/JSON), иначе локальный шаблон
    /// (style.dark.template.json для тёмной темы, style.template.json для светлой),
    /// иначе онлайн-фолбэк.
    /// </summary>
    public static string Resolve(bool dark, string? overrideStyle)
    {
        if (!string.IsNullOrWhiteSpace(overrideStyle))
        {
            return overrideStyle!;
        }

        var directory = FindMapDirectory();
        return directory is null ? OnlineFallback : ResolveFrom(directory, dark, overrideStyle);
    }

    /// <summary>Собирает стиль из указанной папки map (удобно для проверок и тестов).</summary>
    public static string ResolveFrom(string directory, bool dark, string? overrideStyle)
    {
        if (!string.IsNullOrWhiteSpace(overrideStyle))
        {
            return overrideStyle!;
        }

        var templatePath = Path.Combine(directory, dark ? "style.dark.template.json" : "style.template.json");
        if (!File.Exists(templatePath) && dark)
        {
            templatePath = Path.Combine(directory, "style.template.json");
        }

        if (!File.Exists(templatePath))
        {
            return OnlineFallback;
        }

        try
        {
            var baseUri = new Uri(directory + Path.DirectorySeparatorChar).AbsoluteUri.TrimEnd('/');
            return File.ReadAllText(templatePath)
                .Replace("__TILES__", baseUri + "/tiles/{z}/{x}/{y}.pbf")
                .Replace("__GLYPHS__", baseUri + "/glyphs")
                .Replace("__SPRITE__", baseUri + "/sprites/ofm");
        }
        catch (Exception)
        {
            return OnlineFallback;
        }
    }

    /// <summary>Ищет папку map рядом с exe или в исходниках (при отладке).</summary>
    public static string? FindMapDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(baseDir, "map"),
            Path.Combine(baseDir, "..", "..", "..", "..", "..", "assets", "map"),
        };

        foreach (var candidate in candidates)
        {
            try
            {
                var full = Path.GetFullPath(candidate);
                if (File.Exists(Path.Combine(full, "style.template.json")))
                {
                    return full;
                }
            }
            catch (Exception)
            {
                // не критично: попробуем следующий вариант
            }
        }

        return null;
    }
}
