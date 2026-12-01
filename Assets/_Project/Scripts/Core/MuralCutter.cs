using System;
using System.Collections.Generic;

namespace StickerGame.Core
{
    /// <summary>
    /// A wall cut into pieces: each mural cell's owning piece (-1 off the mural), and each piece's seed and weight. A
    /// cell belongs to the seed with the smallest power distance |cell − seed|² − weight (ties: the lower index), so
    /// pieces are convex polygons clipped by the mural, with straight cut lines.
    /// </summary>
    public sealed class CutResult
    {
        public readonly WallSpec Wall;
        public readonly int[] Owner;
        public readonly Int2[] Seeds;
        public readonly int[] Weights;

        public CutResult(WallSpec wall, int[] owner, Int2[] seeds, int[] weights)
        {
            Wall = wall;
            Owner = owner;
            Seeds = seeds;
            Weights = weights;
        }

        public int PieceCount => Seeds.Length;
        public int OwnerAt(int x, int y) => Wall.InBounds(x, y) ? Owner[Wall.Index(x, y)] : -1;
    }

    /// <summary>
    /// Cuts a wall's mural into Voronoi pieces: random seeds and Lloyd relaxation to even out the sizes. Then, until
    /// every piece passes the rules, pieces that are too small or too large get their seed weight adjusted (a power
    /// diagram) and pieces that break the other rules (aspect ratio, connectedness, looking alike when rotated) get
    /// their seed nudged.
    /// </summary>
    public static class MuralCutter
    {
        const int MaxColorDifference = 765;

        /// <param name="cellColors">0xRRGGBB per cell (row-major, as WallSpec.Index); used for the look-alike rule.</param>
        public static CutResult Cut(WallSpec wall, int[] cellColors, GameConfig config, Pcg32 rng)
        {
            if (cellColors.Length != wall.CellCount)
                throw new ArgumentException($"{wall.Name}: {cellColors.Length} colors for {wall.CellCount} cells.");

            var muralCells = new List<Int2>();
            for (int y = 0; y < wall.Height; y++)
            for (int x = 0; x < wall.Width; x++)
                if (wall.IsMural(x, y))
                    muralCells.Add(new Int2(x, y));
            if (muralCells.Count == 0)
                throw new ArgumentException($"{wall.Name} has no mural cells.");

            int side = config.CellsFromMm(config.TargetPieceSideMm);
            int targetArea = side * side;
            int pieceCount = Math.Max(1, (muralCells.Count + targetArea / 2) / targetArea);
            var cutter = new Cutter(wall, cellColors, config, rng, muralCells, pieceCount, Math.Max(1, side / 6));

            for (int restart = 0; restart < config.CutRestarts; restart++)
            {
                if (cutter.TryCut())
                    return new CutResult(wall, cutter.Owner, cutter.Seeds, cutter.Weights);
            }
            throw new InvalidOperationException(
                $"Could not cut {wall.Name} into {pieceCount} valid pieces after {config.CutRestarts} restarts; " +
                $"after relaxing: {cutter.FirstFailures}; last attempt: {cutter.LastFailures}.");
        }

        /// <summary>Indices of the pieces that break a cutting rule; empty when the cut is valid.</summary>
        public static List<int> InvalidPieces(CutResult cut, int[] cellColors, GameConfig config)
        {
            var cells = CellsByPiece(cut.Wall, cut.Owner, cut.PieceCount);
            int muralCount = 0;
            foreach (int owner in cut.Owner)
                if (owner >= 0)
                    muralCount++;
            var invalid = new List<int>();
            for (int p = 0; p < cut.PieceCount; p++)
                if (!IsValid(p, cells[p], cut.Wall, cut.Owner, cellColors, config, muralCount, cut.PieceCount))
                    invalid.Add(p);
            return invalid;
        }

        static List<Int2>[] CellsByPiece(WallSpec wall, int[] owner, int pieceCount)
        {
            var cells = new List<Int2>[pieceCount];
            for (int p = 0; p < pieceCount; p++)
                cells[p] = new List<Int2>();
            for (int y = 0; y < wall.Height; y++)
            for (int x = 0; x < wall.Width; x++)
            {
                int o = owner[wall.Index(x, y)];
                if (o >= 0)
                    cells[o].Add(new Int2(x, y));
            }
            return cells;
        }

        public enum Rule
        {
            Valid,
            Empty,
            TooSmall,
            TooLarge,
            TooSkinny,
            Disconnected,
            LooksAlikeRotated
        }

        static bool IsValid(int piece, List<Int2> cells, WallSpec wall, int[] owner, int[] colors, GameConfig config,
            int muralCount, int pieceCount) =>
            Check(piece, cells, wall, owner, colors, config, muralCount, pieceCount) == Rule.Valid;

        static Rule Check(int piece, List<Int2> cells, WallSpec wall, int[] owner, int[] colors, GameConfig config,
            int muralCount, int pieceCount)
        {
            if (cells.Count == 0)
                return Rule.Empty;

            // Area within ±tolerance of the mean: count / (muralCount / pieceCount) in [1 - t, 1 + t].
            long scaled = (long)cells.Count * pieceCount * 100;
            if (scaled < (long)muralCount * (100 - config.AreaTolerancePercent))
                return Rule.TooSmall;
            if (scaled > (long)muralCount * (100 + config.AreaTolerancePercent))
                return Rule.TooLarge;
            if (!HasAllowedAspect(cells, config.MaxAspectPercent))
                return Rule.TooSkinny;
            if (!IsConnected(cells, wall, owner, piece))
                return Rule.Disconnected;
            if (LooksAlikeRotated(cells, wall, owner, colors, piece, config.LookAlikeThreshold))
                return Rule.LooksAlikeRotated;
            return Rule.Valid;
        }

        /// <summary>
        /// Compares the eigenvalues of the cells' covariance: (λ1/λ2) ≤ k with k = aspect², rewritten without square
        /// roots as D·(1 + k)² ≤ t²·(k − 1)², where t is the trace and D = t² − 4·det.
        /// </summary>
        static bool HasAllowedAspect(List<Int2> cells, int maxAspectPercent)
        {
            long n = cells.Count, sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;
            foreach (Int2 c in cells)
            {
                sx += c.X;
                sy += c.Y;
                sxx += (long)c.X * c.X;
                syy += (long)c.Y * c.Y;
                sxy += (long)c.X * c.Y;
            }
            // n × covariance, small enough to square without overflow.
            long a = (n * sxx - sx * sx) / n;
            long c2 = (n * syy - sy * sy) / n;
            long b = (n * sxy - sx * sy) / n;
            long trace = a + c2;
            long d = (a - c2) * (a - c2) + 4 * b * b;

            long num = maxAspectPercent, den = 100;
            long g = Gcd(num, den);
            num /= g;
            den /= g;
            long kNum = num * num, kDen = den * den; // k = kNum / kDen
            long left = kDen + kNum;
            long right = kNum - kDen;
            return d * left * left <= trace * trace * right * right;
        }

        static long Gcd(long a, long b)
        {
            while (b != 0)
            {
                long t = a % b;
                a = b;
                b = t;
            }
            return a;
        }

        static bool IsConnected(List<Int2> cells, WallSpec wall, int[] owner, int piece)
        {
            var visited = new HashSet<Int2> { cells[0] };
            var queue = new Queue<Int2>();
            queue.Enqueue(cells[0]);
            while (queue.Count > 0)
            {
                Int2 c = queue.Dequeue();
                foreach (Int2 n in Neighbors4(c))
                    if (wall.InBounds(n.X, n.Y) && owner[wall.Index(n.X, n.Y)] == piece && visited.Add(n))
                        queue.Enqueue(n);
            }
            return visited.Count == cells.Count;
        }

        static bool LooksAlikeRotated(List<Int2> cells, WallSpec wall, int[] owner, int[] colors, int piece,
            int threshold)
        {
            Int2 center = Centroid(cells);
            for (int turns = 1; turns < 4; turns++)
            {
                long difference = 0;
                foreach (Int2 c in cells)
                {
                    Int2 rotated = center + Int2.Rotate(c - center, turns);
                    if (wall.InBounds(rotated.X, rotated.Y) && owner[wall.Index(rotated.X, rotated.Y)] == piece)
                        difference += ColorDifference(colors[wall.Index(c.X, c.Y)],
                            colors[wall.Index(rotated.X, rotated.Y)]);
                    else
                        difference += MaxColorDifference;
                }
                if (difference < (long)threshold * cells.Count)
                    return true;
            }
            return false;
        }

        static int ColorDifference(int a, int b) =>
            Math.Abs(((a >> 16) & 0xFF) - ((b >> 16) & 0xFF))
            + Math.Abs(((a >> 8) & 0xFF) - ((b >> 8) & 0xFF))
            + Math.Abs((a & 0xFF) - (b & 0xFF));

        /// <summary>Mean cell, rounded to the nearest cell.</summary>
        public static Int2 Centroid(IReadOnlyCollection<Int2> cells)
        {
            long sx = 0, sy = 0;
            foreach (Int2 c in cells)
            {
                sx += c.X;
                sy += c.Y;
            }
            return new Int2(RoundedDivide(sx, cells.Count), RoundedDivide(sy, cells.Count));
        }

        /// <summary>Rounds half away from zero.</summary>
        public static int RoundedDivide(long value, long divisor)
        {
            if (divisor <= 0)
                throw new ArgumentException("Divisor must be positive.");
            return value >= 0
                ? (int)((2 * value + divisor) / (2 * divisor))
                : -(int)((-2 * value + divisor) / (2 * divisor));
        }

        public static IEnumerable<Int2> Neighbors4(Int2 c)
        {
            yield return new Int2(c.X + 1, c.Y);
            yield return new Int2(c.X - 1, c.Y);
            yield return new Int2(c.X, c.Y + 1);
            yield return new Int2(c.X, c.Y - 1);
        }

        sealed class Cutter
        {
            readonly WallSpec _wall;
            readonly int[] _colors;
            readonly GameConfig _config;
            readonly Pcg32 _rng;
            readonly List<Int2> _muralCells;
            readonly int _pieceCount;
            readonly int _jitterRadius;

            public int[] Owner;
            public Int2[] Seeds;
            public int[] Weights;
            public string LastFailures = "";
            public string FirstFailures = "";

            public Cutter(WallSpec wall, int[] colors, GameConfig config, Pcg32 rng, List<Int2> muralCells,
                int pieceCount, int jitterRadius)
            {
                _wall = wall;
                _colors = colors;
                _config = config;
                _rng = rng;
                _muralCells = muralCells;
                _pieceCount = pieceCount;
                _jitterRadius = Math.Max(1, jitterRadius);
            }

            public bool TryCut()
            {
                Owner = new int[_wall.CellCount];
                Seeds = new Int2[_pieceCount];
                Weights = new int[_pieceCount];
                for (int i = 0; i < _pieceCount; i++)
                    Seeds[i] = _muralCells[_rng.Range(0, _muralCells.Count)];
                Assign();
                for (int i = 0; i < _config.LloydIterations; i++)
                {
                    MoveSeedsToCentroids();
                    Assign();
                }

                FirstFailures = "";
                for (int attempt = 0; attempt < _config.CutAttemptsPerRestart; attempt++)
                {
                    var cells = CellsByPiece(_wall, Owner, _pieceCount);
                    var invalid = new List<int>();
                    for (int p = 0; p < _pieceCount; p++)
                        if (!IsValid(p, cells[p], _wall, Owner, _colors, _config, _muralCells.Count, _pieceCount))
                            invalid.Add(p);
                    if (invalid.Count == 0)
                        return true;
                    LastFailures = string.Join(", ", invalid.ConvertAll(p =>
                        $"{p}:{Check(p, cells[p], _wall, Owner, _colors, _config, _muralCells.Count, _pieceCount)}"));

                    if (attempt == 0)
                        FirstFailures = LastFailures;
                    int meanArea = _muralCells.Count / _pieceCount;
                    foreach (int p in invalid)
                    {
                        Rule rule = Check(p, cells[p], _wall, Owner, _colors, _config, _muralCells.Count, _pieceCount);
                        if (rule == Rule.TooSmall || rule == Rule.TooLarge)
                            // Moving a cut line by one cell changes the area by about its length; a weight change of
                            // Δ moves it by Δ / (2 · seed distance). Both are about one piece side, so Δ ≈ Δarea / 2.
                            Weights[p] += (meanArea - cells[p].Count) / 2;
                        else
                            Seeds[p] = Jitter(Seeds[p]);
                    }
                    Assign();
                }
                return false;
            }

            Int2 Jitter(Int2 seed)
            {
                int x = Math.Clamp(seed.X + _rng.Range(-_jitterRadius, _jitterRadius + 1), 0, _wall.Width - 1);
                int y = Math.Clamp(seed.Y + _rng.Range(-_jitterRadius, _jitterRadius + 1), 0, _wall.Height - 1);
                return new Int2(x, y);
            }

            void Assign()
            {
                for (int i = 0; i < Owner.Length; i++)
                    Owner[i] = -1;
                foreach (Int2 cell in _muralCells)
                {
                    int best = -1;
                    long bestDistance = long.MaxValue;
                    for (int s = 0; s < Seeds.Length; s++)
                    {
                        long d = cell.DistanceSquared(Seeds[s]) - Weights[s];
                        if (d < bestDistance)
                        {
                            bestDistance = d;
                            best = s;
                        }
                    }
                    Owner[_wall.Index(cell.X, cell.Y)] = best;
                }
            }

            void MoveSeedsToCentroids()
            {
                var cells = CellsByPiece(_wall, Owner, _pieceCount);
                for (int p = 0; p < _pieceCount; p++)
                    Seeds[p] = cells[p].Count > 0 ? Centroid(cells[p]) : _muralCells[_rng.Range(0, _muralCells.Count)];
            }
        }
    }
}
