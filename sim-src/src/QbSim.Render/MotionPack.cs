using System.Buffers.Binary;
using System.Text;

namespace QbSim.Render;

/// <summary>
/// 「キャラ+武器」事前合成画像(1258枚)を1つにまとめた assets/sprites/weapons_motion.pak(tools/pack_weapons_motion.py が作成)。
/// 形式(リトルエンディアン): 'QBWM'(4) | 個数 uint32 | [名前の長さ uint16 | 名前(UTF-8) | 先頭からの位置 uint32 | 長さ uint32]×個数 | PNGの並び。
/// 画像の中身はPNGのまま。小さいファイル1258個のディスク上の余白(約4MB)と、起動時のファイルアクセスを減らす。
/// </summary>
internal sealed class MotionPack
{
    private readonly byte[] _data;
    private readonly Dictionary<string, (int Off, int Len)> _index = new(StringComparer.Ordinal);

    public MotionPack(string path)
    {
        _data = File.ReadAllBytes(path);
        if (_data.Length < 8 || _data[0] != (byte)'Q' || _data[1] != (byte)'B' || _data[2] != (byte)'W' || _data[3] != (byte)'M')
            throw new InvalidDataException($"weapons_motion.pak の形式が違います: {path}");
        int count = BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(4));
        int pos = 8;
        for (int i = 0; i < count; i++)
        {
            int nameLen = BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(pos)); pos += 2;
            string name = Encoding.UTF8.GetString(_data, pos, nameLen); pos += nameLen;
            int off = BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(pos));
            int len = BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(pos + 4)); pos += 8;
            if (off < 0 || len < 0 || (long)off + len > _data.Length) throw new InvalidDataException($"weapons_motion.pak が壊れています: {name}");
            _index[name] = (off, len);
        }
    }

    public bool Contains(string fileName) => _index.ContainsKey(fileName);

    /// <summary>画像(PNG)のバイト列。無ければnull。</summary>
    public byte[]? Get(string fileName) =>
        _index.TryGetValue(fileName, out var e) ? _data.AsSpan(e.Off, e.Len).ToArray() : null;
}
