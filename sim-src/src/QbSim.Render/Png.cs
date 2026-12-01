using System.IO.Compression;

namespace QbSim.Render;

/// <summary>PNGの読み書き(外部ライブラリ不要)。読めるのは 8bit RGBA/RGB・非インターレースのみ(同梱アセットは全て8bit RGBA)。</summary>
public static class Png
{
    private static readonly byte[] Sig = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    public static Bitmap Decode(byte[] data)
    {
        for (int i = 0; i < 8; i++) if (data[i] != Sig[i]) throw new InvalidDataException("PNGではありません");
        int pos = 8, w = 0, h = 0, ct = 0;
        var idat = new MemoryStream();
        while (pos + 8 <= data.Length)
        {
            int len = (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3];
            string type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
            int body = pos + 8;
            if (type == "IHDR")
            {
                w = (data[body] << 24) | (data[body + 1] << 16) | (data[body + 2] << 8) | data[body + 3];
                h = (data[body + 4] << 24) | (data[body + 5] << 16) | (data[body + 6] << 8) | data[body + 7];
                int bd = data[body + 8]; ct = data[body + 9]; int il = data[body + 12];
                if (bd != 8 || (ct != 6 && ct != 2) || il != 0) throw new NotSupportedException($"未対応のPNG形式(bit={bd}, color={ct}, interlace={il})");
            }
            else if (type == "IDAT") idat.Write(data, body, len);
            else if (type == "IEND") break;
            pos = body + len + 4;
        }
        int bpp = ct == 6 ? 4 : 3;
        int stride = w * bpp;
        var raw = new byte[(stride + 1) * h];
        idat.Position = 0;
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            int read = 0;
            while (read < raw.Length) { int n = z.Read(raw, read, raw.Length - read); if (n <= 0) break; read += n; }
        }
        var cur = new byte[stride];
        var prev = new byte[stride];
        var bmp = new Bitmap(w, h);
        for (int y = 0; y < h; y++)
        {
            int f = raw[y * (stride + 1)];
            Buffer.BlockCopy(raw, y * (stride + 1) + 1, cur, 0, stride);
            for (int i = 0; i < stride; i++)
            {
                int a = i >= bpp ? cur[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                int add = f switch
                {
                    0 => 0, 1 => a, 2 => b, 3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => throw new InvalidDataException("不正なPNGフィルタ"),
                };
                cur[i] = (byte)(cur[i] + add);
            }
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4, s = x * bpp;
                bmp.Px[o] = cur[s + 2]; bmp.Px[o + 1] = cur[s + 1]; bmp.Px[o + 2] = cur[s];
                bmp.Px[o + 3] = bpp == 4 ? cur[s + 3] : (byte)255;
            }
            (prev, cur) = (cur, prev);
        }
        return bmp;
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    // ---- 書き出し(描画結果の確認・テスト用) ----
    public static byte[] Encode(Bitmap bmp)
    {
        var raw = new byte[(bmp.W * 4 + 1) * bmp.H];
        for (int y = 0; y < bmp.H; y++)
        {
            int ro = y * (bmp.W * 4 + 1);
            raw[ro] = 0;
            for (int x = 0; x < bmp.W; x++)
            {
                int s = (y * bmp.W + x) * 4, d = ro + 1 + x * 4;
                raw[d] = bmp.Px[s + 2]; raw[d + 1] = bmp.Px[s + 1]; raw[d + 2] = bmp.Px[s]; raw[d + 3] = bmp.Px[s + 3];
            }
        }
        var comp = new MemoryStream();
        using (var z = new ZLibStream(comp, CompressionLevel.Fastest, true)) z.Write(raw, 0, raw.Length);
        var o = new MemoryStream();
        o.Write(Sig);
        var ihdr = new byte[13];
        WriteBe(ihdr, 0, bmp.W); WriteBe(ihdr, 4, bmp.H); ihdr[8] = 8; ihdr[9] = 6;
        Chunk(o, "IHDR", ihdr);
        Chunk(o, "IDAT", comp.ToArray());
        Chunk(o, "IEND", Array.Empty<byte>());
        return o.ToArray();
    }

    private static void WriteBe(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

    private static void Chunk(Stream o, string type, byte[] body)
    {
        var len = new byte[4]; WriteBe(len, 0, body.Length); o.Write(len);
        var t = System.Text.Encoding.ASCII.GetBytes(type); o.Write(t); o.Write(body);
        uint crc = Crc(t, 0xFFFFFFFF); crc = Crc(body, crc); crc ^= 0xFFFFFFFF;
        var c = new byte[4]; WriteBe(c, 0, (int)crc); o.Write(c);
    }

    private static readonly uint[] Table = MakeTable();
    private static uint[] MakeTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[n] = c; }
        return t;
    }
    /// <summary>CRC32(zlib.crc32と同じ値)。</summary>
    public static uint Crc32(byte[] d) => Crc(d, 0xFFFFFFFF) ^ 0xFFFFFFFF;
    private static uint Crc(byte[] d, uint c) { foreach (var b in d) c = Table[(c ^ b) & 0xFF] ^ (c >> 8); return c; }
}
