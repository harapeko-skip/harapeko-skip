using System.IO.Compression;

namespace QbSim.Render;

/// <summary>
/// マスコットのアニメ素材(.qdl)の展開。形式: "QBM1"(Brotli)または "QBM2"(Deflate) + 幅/高さ/コマ数(各int32) + 圧縮された差分。
/// QBM2 はブラウザ版用(WebAssembly の .NET には Brotli が無いため。tools/convert_qdl_for_web.js が変換する)。中身は同じ。
/// 差分は「R,G,B,Aの平面ごとに、全コマ分を並べたもの」で、各コマ = 前のコマ + 差分(mod 256)。
/// 書き出しは tools/export_mascots.py(前のコマとほぼ同じ画素を据え置く不可逆の差分符号化)。展開はBCL標準のBrotliのみで、外部ライブラリ・動画コーデックは不要。
/// </summary>
public static class ClipCodec
{
    /// <summary>全コマを縦に並べた1枚の画像(幅=W、高さ=H×コマ数)として返す。</summary>
    public static (Bitmap Strip, int Width, int Height, int Frames) Load(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 16 || data[0] != 'Q' || data[1] != 'B' || data[2] != 'M' || (data[3] != '1' && data[3] != '2'))
            throw new InvalidDataException($"マスコット素材の形式が不正です: {path}");
        int w = BitConverter.ToInt32(data, 4), h = BitConverter.ToInt32(data, 8), n = BitConverter.ToInt32(data, 12);
        int fs = w * h, plane = fs * n;
        var planar = new byte[plane * 4];
        var src = new MemoryStream(data, 16, data.Length - 16);
        using (Stream br = data[3] == '2' ? new DeflateStream(src, CompressionMode.Decompress) : new BrotliStream(src, CompressionMode.Decompress))
        {
            int read = 0;
            while (read < planar.Length)
            {
                int k = br.Read(planar, read, planar.Length - read);
                if (k <= 0) break;
                read += k;
            }
            if (read != planar.Length) throw new InvalidDataException($"マスコット素材が途中で終わっています: {path}");
        }

        var strip = new Bitmap(w, h * n);
        var px = strip.Px; // BGRA
        // 平面順: 0=R 1=G 2=B 3=A
        for (int i = 0; i < n; i++)
        {
            int baseIdx = i * fs;
            for (int p = 0; p < fs; p++)
            {
                int di = (baseIdx + p) * 4;
                if (i == 0)
                {
                    px[di + 2] = planar[baseIdx + p];                 // R
                    px[di + 1] = planar[plane + baseIdx + p];         // G
                    px[di] = planar[2 * plane + baseIdx + p];         // B
                    px[di + 3] = planar[3 * plane + baseIdx + p];     // A
                }
                else
                {
                    int pi = di - fs * 4; // 前のコマの同じ画素
                    px[di + 2] = (byte)(px[pi + 2] + planar[baseIdx + p]);
                    px[di + 1] = (byte)(px[pi + 1] + planar[plane + baseIdx + p]);
                    px[di] = (byte)(px[pi] + planar[2 * plane + baseIdx + p]);
                    px[di + 3] = (byte)(px[pi + 3] + planar[3 * plane + baseIdx + p]);
                }
            }
        }
        return (strip, w, h, n);
    }

    /// <summary>展開結果(RGBA順に並べ直したもの)のCRC32。Python側が書き出した値と一致するかの検証用。</summary>
    public static uint RgbaCrc32(Bitmap strip)
    {
        var rgba = new byte[strip.Px.Length];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = strip.Px[i + 2]; rgba[i + 1] = strip.Px[i + 1]; rgba[i + 2] = strip.Px[i]; rgba[i + 3] = strip.Px[i + 3];
        }
        return Png.Crc32(rgba);
    }
}
