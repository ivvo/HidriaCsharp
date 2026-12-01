namespace AuroraVisionGenerator.Core.Merge;

/// <summary>Konflikt pri spajanju: obe strani sta spremenili isto mesto; obdržana je trenutna (uporabnikova) različica.</summary>
public sealed record MergeConflict(string File, string Where, string Detail)
{
    public override string ToString() => $"{File} – {Where}: {Detail}";
}

/// <summary>Tristransko spajanje po vrsticah (diff3): baseline → trenutno (uporabnik) in baseline → novo (generator).</summary>
public static class LineMerge
{
    /// <summary>Pari indeksov (a, b) enakih vrstic najdaljšega skupnega podzaporedja (Myers, O((N+M)·D)).</summary>
    public static List<(int A, int B)> Matches(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var result = new List<(int, int)>();
        // skupni začetek in konec
        var pre = 0;
        while (pre < a.Count && pre < b.Count && a[pre] == b[pre]) { result.Add((pre, pre)); pre++; }
        var suf = 0;
        while (suf < a.Count - pre && suf < b.Count - pre && a[a.Count - 1 - suf] == b[b.Count - 1 - suf]) suf++;
        var n = a.Count - pre - suf;
        var m = b.Count - pre - suf;
        if (n > 0 && m > 0)
        {
            // vrstice → števila (hitrejše primerjanje)
            var ids = new Dictionary<string, int>();
            int Id(string s) { if (!ids.TryGetValue(s, out var v)) { v = ids.Count; ids[s] = v; } return v; }
            var x = new int[n];
            var y = new int[m];
            for (var i = 0; i < n; i++) x[i] = Id(a[pre + i]);
            for (var j = 0; j < m; j++) y[j] = Id(b[pre + j]);
            foreach (var (i, j) in Myers(x, y)) result.Add((pre + i, pre + j));
        }
        else if (n > 0 || m > 0) { /* samo vstavljanje ali brisanje */ }
        for (var s = suf; s > 0; s--) result.Add((a.Count - s, b.Count - s));
        return result;
    }

    private static List<(int, int)> Myers(int[] x, int[] y)
    {
        int n = x.Length, m = y.Length, max = n + m, off = max;
        var v = new int[2 * max + 2];
        var trace = new List<int[]>();
        int d;
        for (d = 0; d <= max; d++)
        {
            // shrani le del k ∈ [-d, d] (pomnilnik ~D²)
            var snap = new int[2 * d + 1];
            Array.Copy(v, off - d, snap, 0, 2 * d + 1);
            trace.Add(snap);
            var done = false;
            for (var k = -d; k <= d; k += 2)
            {
                int xi = (k == -d || (k != d && v[off + k - 1] < v[off + k + 1])) ? v[off + k + 1] : v[off + k - 1] + 1;
                var yi = xi - k;
                while (xi < n && yi < m && x[xi] == y[yi]) { xi++; yi++; }
                v[off + k] = xi;
                if (xi >= n && yi >= m) { done = true; break; }
            }
            if (done) break;
        }
        // nazaj po sledi
        var pairs = new List<(int, int)>();
        int cx = n, cy = m;
        for (var dd = d; dd > 0; dd--)
        {
            var snap = trace[dd]; // stanje V pred korakom dd (k ∈ [-dd, dd])
            int V(int k) => snap[k + dd];
            var k = cx - cy;
            var prevK = (k == -dd || (k != dd && V(k - 1) < V(k + 1))) ? k + 1 : k - 1;
            var prevX = V(prevK);
            var prevY = prevX - prevK;
            while (cx > prevX && cy > prevY) { cx--; cy--; pairs.Add((cx, cy)); }
            cx = prevX; cy = prevY;
        }
        while (cx > 0 && cy > 0) { cx--; cy--; pairs.Add((cx, cy)); }
        pairs.Reverse();
        return pairs;
    }

    /// <summary>
    /// diff3: kjer je spremenila samo ena stran, vzame njeno spremembo; kjer sta obe enako, eno; kjer različno – konflikt:
    /// obdrži trenutno (uporabnikovo) različico in ga zabeleži.
    /// </summary>
    public static List<string> Merge3(IReadOnlyList<string> baseLines, IReadOnlyList<string> current, IReadOnlyList<string> next,
        List<MergeConflict> conflicts, string file, string where)
    {
        var mc = Matches(baseLines, current).ToDictionary(p => p.A, p => p.B);
        var mn = Matches(baseLines, next).ToDictionary(p => p.A, p => p.B);
        var output = new List<string>();
        int bi = 0, ci = 0, ni = 0;
        void Chunk(int bEnd, int cEnd, int nEnd)
        {
            var b = Slice(baseLines, bi, bEnd);
            var c = Slice(current, ci, cEnd);
            var nx = Slice(next, ni, nEnd);
            if (c.SequenceEqual(b)) output.AddRange(nx);
            else if (nx.SequenceEqual(b) || c.SequenceEqual(nx)) output.AddRange(c);
            else
            {
                output.AddRange(c);
                var first = c.Concat(nx).FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
                conflicts.Add(new MergeConflict(file, where, $"obe strani spremenili okolico vrstice {ci + 1} (tvoja različica obdržana): {Short(first)}"));
            }
        }
        for (var i = 0; i < baseLines.Count; i++)
        {
            if (!mc.TryGetValue(i, out var cj) || !mn.TryGetValue(i, out var nj)) continue;
            if (cj < ci || nj < ni) continue;
            Chunk(i, cj, nj);
            output.Add(baseLines[i]);
            bi = i + 1; ci = cj + 1; ni = nj + 1;
        }
        Chunk(baseLines.Count, current.Count, next.Count);
        return output;
    }

    private static List<string> Slice(IReadOnlyList<string> l, int from, int to) => Enumerable.Range(from, Math.Max(0, to - from)).Select(i => l[i]).ToList();
    private static string Short(string s) => s.Length > 90 ? s[..90] + "…" : s;
}
