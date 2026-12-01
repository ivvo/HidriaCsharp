using AuroraVisionGenerator.Core.Avcode;
using AuroraVisionGenerator.Core.Text;

namespace AuroraVisionGenerator.Core.Merge;

/// <summary>
/// Tristransko spajanje .avcode po enotah (global ali funkcija + prazne vrstice pred njo), ključ = ime.
/// Neodvisno od vrstnega reda (Aurora ob shranjevanju lahko premeša funkcije). Če sta enoto spremenili obe strani,
/// se poskusi spajanje po vrsticah; če to ni čisto, ostane uporabnikova različica (konflikt).
/// </summary>
public static class AvcodeMerge
{
    private sealed record Unit(string Key, List<string> Lines);

    private static (List<Unit> Units, List<string> Tail) Units(TextFile f)
    {
        var doc = AvcodeDocument.Parse(f);
        var units = new List<Unit>();
        var pending = new List<string>();
        foreach (var item in doc.Items)
        {
            switch (item)
            {
                case AvcodeGlobal g: units.Add(new Unit("G:" + g.Name, pending.Concat(g.ToLines()).ToList())); pending = new(); break;
                case AvcodeFunction fn: units.Add(new Unit("F:" + fn.Name, pending.Concat(fn.ToLines()).ToList())); pending = new(); break;
                default: pending.AddRange(item.ToLines()); break;
            }
        }
        var dup = units.GroupBy(u => u.Key).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) throw new InvalidDataException($".avcode: {dup.Key[2..]} je definiran večkrat.");
        return (units, pending);
    }

    private static string Name(string key) => (key[0] == 'F' ? "funkcija " : "global ") + key[2..];

    public static TextFile Merge(TextFile baseline, TextFile current, TextFile next, string file, List<MergeConflict> conflicts, List<string> notes)
    {
        var (bu, _) = Units(baseline);
        var (cu, _) = Units(current);
        var (nu, nTail) = Units(next);
        var b = bu.ToDictionary(u => u.Key, u => u.Lines);
        var c = cu.ToDictionary(u => u.Key, u => u.Lines);
        var n = nu.ToDictionary(u => u.Key, u => u.Lines);

        var result = new List<Unit>();
        foreach (var u in nu)
        {
            var hasB = b.TryGetValue(u.Key, out var bl);
            var hasC = c.TryGetValue(u.Key, out var cl);
            var nl = u.Lines;
            if (!hasB)
            {
                if (!hasC || cl!.SequenceEqual(nl)) result.Add(u);
                else
                {
                    result.Add(new Unit(u.Key, cl));
                    conflicts.Add(new MergeConflict(file, Name(u.Key), "generator ga na novo dodaja, ti pa si ga že dodal drugače – obdržana tvoja različica"));
                }
                continue;
            }
            if (!hasC)
            {
                if (nl.SequenceEqual(bl!)) { notes.Add($"{Name(u.Key)}: ostane izbrisan (tvoja sprememba)"); continue; }
                result.Add(u);
                conflicts.Add(new MergeConflict(file, Name(u.Key), "izbrisal si ga, generator pa ga je spremenil – dodan nazaj (nova različica)"));
                continue;
            }
            if (cl!.SequenceEqual(bl!)) { result.Add(u); continue; }
            if (nl.SequenceEqual(bl!) || cl.SequenceEqual(nl)) { result.Add(new Unit(u.Key, cl)); notes.Add($"{Name(u.Key)}: tvoja sprememba ohranjena"); continue; }
            var before = conflicts.Count;
            var merged = LineMerge.Merge3(bl!, cl, nl, conflicts, file, Name(u.Key));
            result.Add(new Unit(u.Key, merged));
            if (conflicts.Count == before) notes.Add($"{Name(u.Key)}: tvoja sprememba spojena s spremembo generatorja");
        }

        // enote, ki jih je odstranil generator (npr. manj rezultatov)
        foreach (var key in bu.Select(x => x.Key).Where(k => !n.ContainsKey(k) && c.ContainsKey(k)))
        {
            if (c[key].SequenceEqual(b[key])) continue;
            InsertAfterPredecessor(result, cu, key, c[key]);
            conflicts.Add(new MergeConflict(file, Name(key), "generator ga ne ustvarja več, ti pa si ga spremenil – obdržan (preveri, ali je še potreben)"));
        }
        // uporabnikove nove enote
        foreach (var u in cu.Where(x => !b.ContainsKey(x.Key) && !n.ContainsKey(x.Key)))
        {
            InsertAfterPredecessor(result, cu, u.Key, u.Lines);
            notes.Add($"{Name(u.Key)}: tvoj dodatek ohranjen");
        }

        var lines = result.SelectMany(x => x.Lines).Concat(nTail).ToList();
        return new TextFile { HasBom = current.HasBom, NewLine = current.NewLine, Lines = lines };
    }

    /// <summary>Vstavi enoto za najbližjo predhodno enoto (v vrstnem redu trenutne datoteke), ki je že v rezultatu.</summary>
    private static void InsertAfterPredecessor(List<Unit> result, List<Unit> currentOrder, string key, List<string> lines)
    {
        var idx = currentOrder.FindIndex(x => x.Key == key);
        var at = 0;
        for (var i = idx - 1; i >= 0; i--)
        {
            var pos = result.FindIndex(r => r.Key == currentOrder[i].Key);
            if (pos >= 0) { at = pos + 1; break; }
        }
        result.Insert(at, new Unit(key, lines));
    }
}
