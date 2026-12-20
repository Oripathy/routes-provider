using WRoutes.Core;
using WRoutes.Core.Units;
using WRoutes.Data.Addressing;

namespace WRoutes.Core.Checks;

/// <summary>Проверки адресного индекса и хранилища адресов.</summary>
public static class AddressChecks
{
    public static void AddressTextFormatsAndNormalizes()
    {
        Check.Equal("Москва, ул. Тверская, 7", AddressText.Format("Москва", null, "ул. Тверская", "7"));
        Check.Equal("Ивановка, 5", AddressText.Format(null, "Ивановка", null, "5"));
        Check.Equal(
            "Красноярск, ул. Мира, 10, Магазин",
            AddressText.Format("Красноярск", null, "ул. Мира", "10", "Магазин"));
        Check.Equal<string?>(null, AddressText.Format("Москва", null, "ул. Мира", ""));
        Check.Equal<string?>(null, AddressText.Format("Москва", null, null, "7"));

        Check.Equal("ул тверская 7", AddressText.Normalize("  ул. Тверская,  7 "));
        Check.Equal("ул артема 5", AddressText.Normalize("ул. Артёма, 5"));
        Check.Equal("еж", AddressText.Normalize("ЁЖ"));
    }

    public static void AddressIndexSearchRanksAndNormalizes()
    {
        var index = new AddressIndex(new[]
        {
            new AddressEntry("Москва, улица Тверская, 7", GeoPoint.Create(55.757, 37.611)),
            new AddressEntry("Москва, улица Тверская, 12", GeoPoint.Create(55.759, 37.610)),
            new AddressEntry("Москва, проспект Мира, 1", GeoPoint.Create(55.780, 37.633)),
            new AddressEntry("Санкт-Петербург, Невский проспект, 28", GeoPoint.Create(59.936, 30.327)),
            new AddressEntry("Москва, улица Артёма, 5", GeoPoint.Create(55.730, 37.640)),
            new AddressEntry("Москва, улица Тверская, 7", GeoPoint.Create(55.757, 37.611)),
        });

        Check.Equal(5, index.Count);
        var exact = index.Search("тверская 7", 8);
        Check.Equal("Москва, улица Тверская, 7", exact[0].Text);
        Check.Equal(1, index.Search("ТВЕРСКАЯ", 1).Count);
        Check.Equal(true, index.Search("твер", 8).Count >= 2);
        Check.Equal("Санкт-Петербург, Невский проспект, 28", index.Search("невский", 8)[0].Text);
        Check.Equal("Москва, улица Артёма, 5", index.Search("артема 5", 8)[0].Text);
        Check.Equal("Москва, улица Тверская, 7", index.Search("7 тверская", 8)[0].Text);
        Check.Equal(0, index.Search("   ", 8).Count);
        Check.Equal(0, index.Search("такого адреса нет", 8).Count);
    }

    public static void AddressStoreRoundtripAndCorruptFile()
    {
        var path = Path.Combine(CheckTemp.Directory(), $"addr-{Guid.NewGuid():N}.addresses.bin");
        try
        {
            var entries = new[]
            {
                new AddressEntry("Москва, улица Тверская, 7", GeoPoint.Create(55.757, 37.611)),
                new AddressEntry("Москва, улица Тверская, 12", GeoPoint.Create(55.759, 37.610)),
                new AddressEntry("Москва, улица Тверская, 7", GeoPoint.Create(55.757, 37.611)),
            };
            AddressStore.Save(entries, path);
            var loaded = AddressStore.Load(path);
            Check.Equal(2, loaded.Count);
            var seven = loaded.Single(entry => entry.Text == "Москва, улица Тверская, 7");
            Check.Equal(true, Math.Abs(seven.Position.Lat - 55.757) < 1e-9);
            Check.Equal(true, Math.Abs(seven.Position.Lon - 37.611) < 1e-9);
            Check.Equal(true, Path.GetFileName(AddressStore.PathForGraph(@"C:\data\moscow.graph.bin")) == "moscow.graph.addresses.bin");

            var emptyPath = Path.Combine(CheckTemp.Directory(), $"empty-{Guid.NewGuid():N}.bin");
            try
            {
                AddressStore.Save(Array.Empty<AddressEntry>(), emptyPath);
                Check.Equal(0, AddressStore.Load(emptyPath).Count);
            }
            finally
            {
                if (File.Exists(emptyPath))
                {
                    File.Delete(emptyPath);
                }
            }
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        var broken = Path.Combine(CheckTemp.Directory(), $"broken-{Guid.NewGuid():N}.bin");
        try
        {
            File.WriteAllBytes(broken, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
            Check.Equal(ErrorCode.InvalidScenario, Check.Throws<CoreException>(() => AddressStore.Load(broken)).Code);
            Check.Equal(ErrorCode.InvalidScenario, Check.Throws<CoreException>(() => AddressStore.Load(broken + ".missing")).Code);
        }
        finally
        {
            if (File.Exists(broken))
            {
                File.Delete(broken);
            }
        }
    }
}
