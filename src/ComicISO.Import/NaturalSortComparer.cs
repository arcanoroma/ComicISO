namespace ComicISO.Import;

/// <summary>
/// Compares strings using natural numeric ordering (e.g. "page2.jpg" before "page10.jpg").
/// </summary>
public sealed class NaturalSortComparer : IComparer<string?>
{
    public static NaturalSortComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        var ix = 0;
        var iy = 0;

        while (ix < x.Length && iy < y.Length)
        {
            if (char.IsDigit(x[ix]) && char.IsDigit(y[iy]))
            {
                var startX = ix;
                while (ix < x.Length && char.IsDigit(x[ix])) ix++;

                var startY = iy;
                while (iy < y.Length && char.IsDigit(y[iy])) iy++;

                var numX = x[startX..ix].TrimStart('0');
                var numY = y[startY..iy].TrimStart('0');

                if (numX.Length != numY.Length)
                    return numX.Length.CompareTo(numY.Length);

                var cmp = string.CompareOrdinal(numX, numY);
                if (cmp != 0)
                    return cmp;
            }
            else
            {
                var cx = char.ToLowerInvariant(x[ix]);
                var cy = char.ToLowerInvariant(y[iy]);
                if (cx != cy)
                    return cx.CompareTo(cy);

                ix++;
                iy++;
            }
        }

        return x.Length.CompareTo(y.Length);
    }
}
