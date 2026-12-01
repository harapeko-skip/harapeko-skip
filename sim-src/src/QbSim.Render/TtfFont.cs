namespace QbSim.Render;

/// <summary>
/// TrueTypeフォントの文字送り幅の読み取り(文字の幅の測定用)。cmap(format 4/12)・hmtx・head・hhea だけを読む。
/// 計算機は文字の幅から列の位置を決めるため、UI部品に頼らず同じ幅が得られるようにしている。
/// </summary>
public sealed class TtfFont
{
    private readonly byte[] _d;
    private readonly int _upm, _numH, _hmtx, _cmapSub;
    private readonly int _cmapFormat;

    private static ushort U16(byte[] d, int o) => (ushort)((d[o] << 8) | d[o + 1]);
    private static uint U32(byte[] d, int o) => (uint)((d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3]);

    public TtfFont(string path)
    {
        _d = File.ReadAllBytes(path);
        int n = U16(_d, 4);
        int head = 0, hhea = 0, cmap = 0;
        for (int i = 0; i < n; i++)
        {
            int rec = 12 + i * 16;
            string tag = System.Text.Encoding.ASCII.GetString(_d, rec, 4);
            int off = (int)U32(_d, rec + 8);
            switch (tag) { case "head": head = off; break; case "hhea": hhea = off; break; case "hmtx": _hmtx = off; break; case "cmap": cmap = off; break; }
        }
        _upm = U16(_d, head + 18);
        _numH = U16(_d, hhea + 34);
        // cmapの探索: Windows Unicode(3,10)=format12 → (3,1)=format4 → Unicode(0,*)
        int count = U16(_d, cmap + 2);
        int best = -1, bestScore = -1;
        for (int i = 0; i < count; i++)
        {
            int pid = U16(_d, cmap + 4 + i * 8), eid = U16(_d, cmap + 6 + i * 8);
            int off = cmap + (int)U32(_d, cmap + 8 + i * 8);
            int fmt = U16(_d, off);
            int score = pid == 3 && eid == 10 && fmt == 12 ? 4 : pid == 3 && eid == 1 && fmt == 4 ? 3 : pid == 0 && (fmt == 12 || fmt == 4) ? 2 : -1;
            if (score > bestScore) { bestScore = score; best = off; }
        }
        if (best < 0) throw new InvalidDataException($"対応するcmapがありません: {path}");
        _cmapSub = best;
        _cmapFormat = U16(_d, best);
    }

    private int Glyph(int cp)
    {
        if (_cmapFormat == 12)
        {
            int n = (int)U32(_d, _cmapSub + 12);
            int lo = 0, hi = n - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2, g = _cmapSub + 16 + mid * 12;
                uint s = U32(_d, g), e = U32(_d, g + 4);
                if (cp < s) hi = mid - 1; else if (cp > e) lo = mid + 1; else return (int)(U32(_d, g + 8) + (uint)cp - s);
            }
            return 0;
        }
        if (cp > 0xFFFF) return 0;
        int segX2 = U16(_d, _cmapSub + 6), endO = _cmapSub + 14, startO = endO + segX2 + 2, deltaO = startO + segX2, rangeO = deltaO + segX2;
        for (int i = 0; i < segX2; i += 2)
        {
            if (cp > U16(_d, endO + i)) continue;
            if (cp < U16(_d, startO + i)) return 0;
            int ro = U16(_d, rangeO + i);
            if (ro == 0) return (cp + U16(_d, deltaO + i)) & 0xFFFF;
            int gi = U16(_d, rangeO + i + ro + (cp - U16(_d, startO + i)) * 2);
            return gi == 0 ? 0 : (gi + U16(_d, deltaO + i)) & 0xFFFF;
        }
        return 0;
    }

    private int Advance(int gid) => U16(_d, _hmtx + (gid < _numH ? gid : _numH - 1) * 4);

    /// <summary>
    /// 文字列の幅(px)。<see cref="Width"/>と同じだが、このフォントに無い漢字・かななどは、WPFが標準の日本語フォントで描く(幅はほぼ1文字ぶん=1em)ものとして数える。
    /// 吹き出しのように、文字の幅から大きさを決める所で使う。
    /// </summary>
    public double WidthWithFallback(string text, double px)
    {
        double sum = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int cp = char.ConvertToUtf32(text, i);
            if (char.IsHighSurrogate(text[i])) i++;
            int g = Glyph(cp);
            sum += g == 0 && cp >= 0x2E80 ? _upm : Advance(g);
        }
        return sum * px / _upm;
    }

    /// <summary>文字列の幅(px)。字の送り幅の合計(カーニングなし)。</summary>
    public double Width(string text, double px)
    {
        double sum = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int cp = char.ConvertToUtf32(text, i);
            if (char.IsHighSurrogate(text[i])) i++;
            sum += Advance(Glyph(cp));
        }
        return sum * px / _upm;
    }
}
