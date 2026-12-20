using System.Text;
using WRoutes.Core.Units;

namespace WRoutes.Data.Addressing;

/// <summary>Одна адресная точка: строка для поиска и координаты.</summary>
public sealed record AddressEntry(string Text, GeoPoint Position);

/// <summary>Форматирование и нормализация адресных строк.</summary>
public static class AddressText
{
    /// <summary>
    /// Приводит строку к виду для поиска: нижний регистр, ё→е, знаки препинания → пробел.
    /// </summary>
    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        var space = true;
        foreach (var raw in text.ToLowerInvariant())
        {
            var ch = raw == 'ё' ? 'е' : raw;
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
                space = false;
            }
            else if (!space)
            {
                builder.Append(' ');
                space = true;
            }
        }

        return builder.ToString().Trim();
    }

    /// <summary>
    /// Собирает строку адреса из тегов OSM. Без номера дома или ориентира — null.
    /// </summary>
    public static string? Format(string? city, string? place, string? street, string? house, string? name = null)
    {
        house = house?.Trim();
        street = street?.Trim();
        city = city?.Trim();
        place = place?.Trim();
        name = name?.Trim();

        if (string.IsNullOrEmpty(house))
        {
            return null;
        }

        if (string.IsNullOrEmpty(street) && string.IsNullOrEmpty(place) && string.IsNullOrEmpty(name))
        {
            return null;
        }

        var parts = new List<string>();
        var locality = !string.IsNullOrEmpty(city) ? city : place;
        if (!string.IsNullOrEmpty(locality))
        {
            parts.Add(locality);
        }

        if (!string.IsNullOrEmpty(street))
        {
            parts.Add(street);
        }
        else if (!string.IsNullOrEmpty(place) && !string.Equals(place, locality, StringComparison.Ordinal))
        {
            parts.Add(place);
        }

        parts.Add(house);

        if (!string.IsNullOrEmpty(name)
            && !string.Equals(name, house, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(name, street, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(name);
        }

        return string.Join(", ", parts);
    }
}
