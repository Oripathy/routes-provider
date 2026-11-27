using WRoutes.Core;

namespace WRoutes.Data.Osm.Pbf;

/// <summary>Чтение protobuf wire-формата: ровно то, что нужно для OSM PBF, без библиотек.</summary>
internal ref struct ProtoReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;

    public ProtoReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _position = 0;
    }

    public bool Eof => _position >= _data.Length;

    public int Position => _position;

    public bool TryReadTag(out int field, out int wire)
    {
        if (Eof)
        {
            field = 0;
            wire = 0;
            return false;
        }

        var key = ReadVarint();
        field = (int)(key >> 3);
        wire = (int)(key & 0x7);
        return true;
    }

    public ulong ReadVarint()
    {
        ulong result = 0;
        var shift = 0;
        while (true)
        {
            if (_position >= _data.Length)
            {
                throw new CoreException(ErrorCode.InvalidScenario, "PBF: неожиданный конец блока");
            }

            var b = _data[_position++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                return result;
            }

            shift += 7;
            if (shift > 63)
            {
                throw new CoreException(ErrorCode.InvalidScenario, "PBF: слишком длинный varint");
            }
        }
    }

    public long ReadSInt64()
    {
        var value = ReadVarint();
        return (long)(value >> 1) ^ -(long)(value & 1);
    }

    public ReadOnlySpan<byte> ReadLengthDelimited()
    {
        var length = (int)ReadVarint();
        if (length < 0 || _position + length > _data.Length)
        {
            throw new CoreException(ErrorCode.InvalidScenario, "PBF: длина поля выходит за границы блока");
        }

        var slice = _data.Slice(_position, length);
        _position += length;
        return slice;
    }

    public void Skip(int wire)
    {
        switch (wire)
        {
            case 0:
                ReadVarint();
                return;
            case 1:
                _position += 8;
                return;
            case 2:
                var length = (int)ReadVarint();
                _position += length;
                return;
            case 5:
                _position += 4;
                return;
            default:
                throw new CoreException(
                    ErrorCode.InvalidScenario,
                    $"PBF: неизвестный тип поля {wire} в позиции {_position} из {_data.Length}");
        }
    }

    /// <summary>Перебирает упакованные varint (packed repeated).</summary>
    public static ulong[] ReadPacked(ReadOnlySpan<byte> packed)
    {
        var values = new List<ulong>();
        var reader = new ProtoReader(packed);
        while (!reader.Eof)
        {
            values.Add(reader.ReadVarint());
        }

        return values.ToArray();
    }
}
