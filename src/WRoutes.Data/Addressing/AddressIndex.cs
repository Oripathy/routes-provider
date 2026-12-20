using WRoutes.Core.Units;

namespace WRoutes.Data.Addressing;

/// <summary>Поиск адресных точек: все слова запроса должны встречаться в адресе.</summary>
public sealed class AddressIndex
{
    private readonly AddressEntry[] _entries;
    private readonly string[] _keys;

    public AddressIndex(IEnumerable<AddressEntry> entries)
    {
        var unique = new Dictionary<string, AddressEntry>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Text))
            {
                continue;
            }

            var key = AddressText.Normalize(entry.Text);
            if (key.Length > 0 && !unique.ContainsKey(key))
            {
                unique[key] = entry;
            }
        }

        _entries = unique.Values
            .OrderBy(entry => entry.Text, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _keys = _entries.Select(entry => AddressText.Normalize(entry.Text)).ToArray();
    }

    public int Count => _entries.Length;

    /// <summary>
    /// Возвращает подсказки: сначала совпадения с начала/границы слова, затем по вхождению слов.
    /// </summary>
    public IReadOnlyList<AddressEntry> Search(string? query, int limit = 8)
    {
        if (limit <= 0)
        {
            return Array.Empty<AddressEntry>();
        }

        var normalized = AddressText.Normalize(query ?? string.Empty);
        if (normalized.Length == 0)
        {
            return Array.Empty<AddressEntry>();
        }

        var tokens = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = new List<(AddressEntry Entry, int Score, int Length)>();
        for (var i = 0; i < _entries.Length; i++)
        {
            var key = _keys[i];
            var index = key.IndexOf(normalized, StringComparison.Ordinal);
            int score;
            if (index >= 0)
            {
                var atWord = index == 0 || key[index - 1] == ' ';
                score = (atWord ? 2000 : 1000) - Math.Min(index, 500);
            }
            else
            {
                var all = true;
                var boundaries = 0;
                foreach (var token in tokens)
                {
                    var position = key.IndexOf(token, StringComparison.Ordinal);
                    if (position < 0)
                    {
                        all = false;
                        break;
                    }

                    if (position == 0 || key[position - 1] == ' ')
                    {
                        boundaries++;
                    }
                }

                if (!all)
                {
                    continue;
                }

                score = 500 + (boundaries * 100) - Math.Min(key.Length, 100);
            }

            found.Add((_entries[i], score - Math.Min(key.Length / 20, 20), key.Length));
        }

        return found
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Length)
            .Take(limit)
            .Select(item => item.Entry)
            .ToList();
    }
}
