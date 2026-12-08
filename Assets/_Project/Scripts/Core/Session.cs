using System;
using System.Collections.Generic;

namespace StickerGame.Core
{
    public enum PlacementKind
    {
        /// <summary>Nothing held.</summary>
        None,
        /// <summary>The wall is farther than arm's reach.</summary>
        OutOfReach,
        /// <summary>Sticks where aimed, not in its own spot.</summary>
        Misplaced,
        /// <summary>Snaps onto misplaced groups it belongs next to.</summary>
        Join,
        /// <summary>Snaps into its own spot.</summary>
        Correct,
        /// <summary>
        /// The aim found its own spot (or the spot next to misplaced pieces it belongs with), but something is in the
        /// way: PlacementPreview.Blockers lists the stuck groups that overlap it. When only misplaced stickers are in
        /// the way (PlacementPreview.Clearable), placing knocks them off the wall and snaps it in.
        /// </summary>
        Blocked,
        /// <summary>Overlaps stickers or leaves open wall (past the wall's ends, onto furniture or a window).</summary>
        Invalid
    }

    public readonly struct PlacementPreview
    {
        public readonly PlacementKind Kind;
        public readonly int Wall;
        public readonly int Rotation;
        /// <summary>In wall millimetres (see Group.Offset).</summary>
        public readonly Int2 Offset;
        /// <summary>
        /// For Join, and for Blocked when the blocked snap is a join: the groups it merges with (would merge with);
        /// the first one survives.
        /// </summary>
        public readonly int[] JoinGroups;
        /// <summary>For Blocked: the stuck groups in the way (empty when only the wall's edge, furniture or a window is).</summary>
        public readonly int[] Blockers;
        /// <summary>For Blocked: the snap it would be if nothing were in the way (Correct or Join).</summary>
        public readonly PlacementKind BlockedSnap;
        /// <summary>
        /// For Blocked: only misplaced stickers are in the way and it fits once they're gone, so placing knocks them off
        /// the wall (they fall, loose) and snaps it in. False when a correctly placed piece, the wall's edge, furniture
        /// or a window is in the way.
        /// </summary>
        public readonly bool Clearable;

        public PlacementPreview(PlacementKind kind, int wall = -1, int rotation = 0, Int2 offset = default,
            int[] joinGroups = null, int[] blockers = null, PlacementKind blockedSnap = PlacementKind.None,
            bool clearable = false)
        {
            if ((kind == PlacementKind.Blocked) != (blockedSnap == PlacementKind.Correct || blockedSnap == PlacementKind.Join))
                throw new ArgumentException($"A {kind} preview with blocked snap {blockedSnap}.");
            if (clearable && (kind != PlacementKind.Blocked || blockers == null || blockers.Length == 0))
                throw new ArgumentException($"A clearable {kind} preview needs stickers in the way.");
            Kind = kind;
            Wall = wall;
            Rotation = rotation;
            Offset = offset;
            JoinGroups = joinGroups ?? Array.Empty<int>();
            Blockers = blockers ?? Array.Empty<int>();
            BlockedSnap = blockedSnap;
            Clearable = clearable;
        }

        public bool CanPlace => Kind == PlacementKind.Misplaced || Kind == PlacementKind.Join ||
                                Kind == PlacementKind.Correct || Clearable;

        /// <summary>True when there is a pose to show a ghost at (valid or not).</summary>
        public bool HasPose => CanPlace || Kind == PlacementKind.Blocked || Kind == PlacementKind.Invalid;
    }

    /// <summary>
    /// The whole game state and its rules: walls, pieces, groups and the player's hand. The Unity layer calls the
    /// actions below and renders the state and the events they queue.
    /// <para>
    /// Positions on a wall are whole millimetres ("wall mm"), origin at the mural's lower-left corner, so stickers go
    /// exactly where they're aimed. Pieces are made of mural cells (CellMm squares); a stuck cell is the same square
    /// centred wherever its group's pose puts it.
    /// </para>
    /// </summary>
    public sealed class Session
    {
        /// <summary>A cell of a stuck piece: a CellMm square centred at Center (wall mm).</summary>
        readonly struct StuckCell
        {
            public readonly int PieceId;
            public readonly Int2 Center;

            public StuckCell(int pieceId, Int2 center)
            {
                PieceId = pieceId;
                Center = center;
            }
        }

        readonly GameConfig _config;
        readonly Level _level;
        readonly WallSpec[] _walls;
        readonly WallArea[] _areas;
        readonly int[] _sectionPieceCount;
        readonly List<StuckCell>[][] _cover; // per wall area cell: the stuck cells that cover part of it (null = none)
        readonly int[] _correctCount;
        readonly Piece[] _pieces;
        readonly Group[] _groups; // by id; null once merged away
        readonly int[] _groupOfPiece;
        readonly List<int> _hand = new List<int>();
        readonly List<GameEvent> _events = new List<GameEvent>();
        readonly ScatterSpot[] _scatter;

        public GameConfig Config => _config;
        public IReadOnlyList<WallSpec> Walls => _walls;
        /// <summary>Where stickers can go on each wall (the band and free wall around it).</summary>
        public IReadOnlyList<WallArea> Areas => _areas;
        public IReadOnlyList<Section> Sections => _level.Sections;
        public IReadOnlyList<Piece> Pieces => _pieces;
        public IReadOnlyList<int> Hand => _hand;
        public int SelectedSlot { get; private set; } = -1;
        public IReadOnlyList<ScatterSpot> Scatter => _scatter;
        public bool IsComplete { get; private set; }

        Session(GameConfig config, Level level, WallArea[] areas, Pcg32 levelRng, Pcg32 scatterRng,
            int[] surfaceWeights)
        {
            if (config.CellMm <= 0 || config.CellMm % 2 != 0)
                throw new ArgumentException($"CellMm must be positive and even (cell centres are whole mm), not {config.CellMm}.");
            _config = config;
            _level = level;
            _walls = level.Walls;
            WallSpec[] walls = _walls;
            if (areas.Length != walls.Length)
                throw new ArgumentException($"{areas.Length} wall areas for {walls.Length} walls.");
            for (int w = 0; w < walls.Length; w++)
                if (areas[w].Width != walls[w].Width || areas[w].Height != walls[w].Height)
                    throw new ArgumentException($"{walls[w].Name}'s area doesn't match its band.");
            _areas = areas;
            _cover = new List<StuckCell>[walls.Length][];
            _correctCount = new int[level.Sections.Length];
            _sectionPieceCount = new int[level.Sections.Length];

            var pieces = new List<Piece>();
            var firstPiece = new int[walls.Length];
            for (int w = 0; w < walls.Length; w++)
            {
                _cover[w] = new List<StuckCell>[areas[w].CellCount];
                firstPiece[w] = pieces.Count;
                pieces.AddRange(BuildPieces(level, w, pieces.Count, (config.FrameMm + config.CellMm - 1) / config.CellMm));
            }
            _pieces = pieces.ToArray();
            foreach (Piece piece in _pieces)
                _sectionPieceCount[piece.Section]++;
            for (int s = 0; s < _sectionPieceCount.Length; s++)
                if (_sectionPieceCount[s] == 0)
                    throw new ArgumentException($"Section {level.Sections[s].Name} has no pieces.");
            _groups = new Group[_pieces.Length];
            _groupOfPiece = new int[_pieces.Length];
            foreach (Piece piece in _pieces)
            {
                var group = new Group(piece.Id, piece.HomeWall);
                group.Add(piece);
                _groups[piece.Id] = group;
                _groupOfPiece[piece.Id] = piece.Id;
            }

            if (config.PreSolveWallCorners)
                foreach (int corner in CornerPieces(firstPiece))
                    if (_groups[corner].State != GroupState.Correct)
                        StickCorrect(_groups[corner]);
            foreach (Piece piece in _pieces)
                if (_groups[piece.Id].State == GroupState.Correct)
                    foreach (int neighbor in piece.Neighbors)
                        if (_groups[neighbor].State == GroupState.Correct)
                            throw new InvalidOperationException(
                                $"Corner pieces {piece.Id} and {neighbor} touch; pre-solved pieces never do.");
            foreach (int anchor in ChooseAnchors(levelRng))
                StickCorrect(_groups[anchor]);

            _scatter = ScatterLoose(scatterRng, surfaceWeights);
        }

        /// <param name="level">The walls, already cut into pieces, and their sections.</param>
        /// <param name="areas">Per wall, where stickers can go (the band plus free wall above and below it).</param>
        /// <param name="levelSeed">Seeds the anchors.</param>
        /// <param name="scatterSeed">Seeds where the loose pieces start and their rotations.</param>
        /// <param name="surfaceWeights">Relative size of each surface the pieces are scattered over.</param>
        public static Session Create(GameConfig config, Level level, WallArea[] areas, ulong levelSeed,
            ulong scatterSeed, int[] surfaceWeights)
        {
            if (surfaceWeights.Length == 0)
                throw new ArgumentException("At least one scatter surface is required.");
            return new Session(config, level, areas, new Pcg32(levelSeed, 1), new Pcg32(scatterSeed, 2), surfaceWeights);
        }

        /// <param name="frameRows">How many rows of wall the band's frame covers above and below it.</param>
        static IEnumerable<Piece> BuildPieces(Level level, int wallIndex, int firstId, int frameRows)
        {
            WallSpec wall = level.Walls[wallIndex];
            var cells = new List<Int2>[wall.PieceCount];
            var neighbors = new SortedSet<int>[wall.PieceCount];
            var edge = new bool[wall.PieceCount];
            for (int p = 0; p < wall.PieceCount; p++)
            {
                cells[p] = new List<Int2>();
                neighbors[p] = new SortedSet<int>();
            }
            for (int y = 0; y < wall.Height; y++)
            for (int x = 0; x < wall.Width; x++)
            {
                int owner = wall.OwnerAt(x, y);
                if (owner < 0)
                    continue;
                var cell = new Int2(x, y);
                cells[owner].Add(cell);
                foreach (Int2 n in Int2.Neighbors4(cell))
                {
                    int other = wall.OwnerAt(n.X, n.Y);
                    if (other < 0)
                        edge[owner] = true;
                    else if (other != owner)
                        neighbors[owner].Add(firstId + other);
                }
            }
            for (int p = 0; p < wall.PieceCount; p++)
            {
                var ids = new int[neighbors[p].Count];
                neighbors[p].CopyTo(ids);
                int section = level.SectionAt(level.StripStart(wallIndex) + Int2.Centroid(cells[p]).X);
                var frame = new List<Int2>();
                foreach (Int2 c in cells[p])
                    for (int r = 1; r <= frameRows; r++)
                    {
                        if (c.Y == wall.Height - 1)
                            frame.Add(new Int2(c.X, c.Y + r));
                        if (c.Y == 0)
                            frame.Add(new Int2(c.X, c.Y - r));
                    }
                yield return new Piece(firstId + p, wallIndex, p, section, cells[p].ToArray(), frame.ToArray(), edge[p], ids);
            }
        }

        /// <summary>The pieces in the four corners of each wall's band (ids; a piece in two corners is listed twice).</summary>
        IEnumerable<int> CornerPieces(int[] firstPiece)
        {
            for (int w = 0; w < _walls.Length; w++)
            {
                WallSpec wall = _walls[w];
                foreach (Int2 corner in new[]
                         {
                             new Int2(0, 0), new Int2(wall.Width - 1, 0), new Int2(0, wall.Height - 1),
                             new Int2(wall.Width - 1, wall.Height - 1)
                         })
                {
                    int owner = wall.OwnerAt(corner.X, corner.Y);
                    if (owner < 0)
                        throw new InvalidOperationException($"{wall.Name}: no piece in its band's corner {corner}.");
                    yield return firstPiece[w] + owner;
                }
            }
        }

        /// <summary>
        /// About AnchorPermille of all pieces become anchors: never on an edge and never next to another correctly placed
        /// piece (a corner or another anchor). They're chosen one at a time, each to cover the piece (any, edges included)
        /// farthest from every correctly placed one: the free candidate nearest to it (distances between the pieces'
        /// strip centroids, across walls and sections), so they go where the biggest empty patch is. Every section gets at least one correctly placed piece (a corner counts):
        /// once the picks left are only enough for the sections still without one, they go there, and no pick may take
        /// or block the last free candidates of such a section. The level seed picks among the candidates within
        /// AnchorSpreadSlackPercent of the nearest one (and a piece's width), so layouts vary.
        /// </summary>
        List<int> ChooseAnchors(Pcg32 rng)
        {
            int sections = _level.Sections.Length;
            var hasCorrect = new bool[sections];
            var blocked = new bool[_pieces.Length]; // correctly placed or next to one
            var nearest = new long[_pieces.Length]; // squared distance to the nearest correctly placed piece
            for (int i = 0; i < nearest.Length; i++)
                nearest[i] = long.MaxValue;
            void Place(Piece piece)
            {
                hasCorrect[piece.Section] = true;
                blocked[piece.Id] = true;
                foreach (int neighbor in piece.Neighbors)
                    blocked[neighbor] = true;
                Int2 at = StripCentroid(piece);
                foreach (Piece other in _pieces)
                    nearest[other.Id] = Math.Min(nearest[other.Id], StripCentroid(other).DistanceSquared(at));
            }
            foreach (Piece piece in _pieces)
                if (_groups[piece.Id].State == GroupState.Correct)
                    Place(piece);

            int total = Math.Max(1, (_pieces.Length * _config.AnchorPermille + 500) / 1000);
            var chosen = new List<int>();
            var candidates = new List<Piece>();
            var free = new List<Piece>[sections];
            for (int s = 0; s < sections; s++)
                free[s] = new List<Piece>();
            // Whether picking this piece would take or block every free candidate of another section still without a
            // correctly placed piece.
            bool Starves(Piece pick)
            {
                for (int s = 0; s < sections; s++)
                {
                    if (hasCorrect[s] || s == pick.Section)
                        continue;
                    bool left = false;
                    foreach (Piece other in free[s])
                        if (other.Id != pick.Id && Array.IndexOf(pick.Neighbors, other.Id) < 0)
                        {
                            left = true;
                            break;
                        }
                    if (!left)
                        return true;
                }
                return false;
            }
            while (chosen.Count < total || Array.IndexOf(hasCorrect, false) >= 0)
            {
                foreach (List<Piece> list in free)
                    list.Clear();
                foreach (Piece piece in _pieces)
                    if (!piece.IsEdge && !blocked[piece.Id])
                        free[piece.Section].Add(piece);
                int empty = 0;
                for (int s = 0; s < sections; s++)
                {
                    if (hasCorrect[s])
                        continue;
                    if (free[s].Count == 0)
                        throw new InvalidOperationException(
                            $"{_level.Sections[s].Name}: no inner piece left that doesn't touch a correctly placed one.");
                    empty++;
                }
                bool onlyEmpty = total - chosen.Count <= empty;
                candidates.Clear();
                foreach (Piece piece in _pieces)
                    if (!piece.IsEdge && !blocked[piece.Id] && !(onlyEmpty && hasCorrect[piece.Section]) && !Starves(piece))
                        candidates.Add(piece);
                if (candidates.Count == 0)
                    throw new InvalidOperationException("No inner piece left that doesn't touch a correctly placed one.");
                // The piece to cover: the one farthest from every correctly placed piece (among the sections this
                // pick may go to); with none placed yet, a random one.
                Piece worst = null;
                foreach (Piece piece in _pieces)
                    if (!(onlyEmpty && hasCorrect[piece.Section]) &&
                        (worst == null || nearest[piece.Id] > nearest[worst.Id]))
                        worst = piece;
                Int2 target = StripCentroid(nearest[worst.Id] == long.MaxValue ? _pieces[rng.Range(0, _pieces.Length)] : worst);
                long closest = long.MaxValue;
                foreach (Piece piece in candidates)
                    closest = Math.Min(closest, StripCentroid(piece).DistanceSquared(target));
                long reach = ISqrt64(closest) * (100 + _config.AnchorSpreadSlackPercent) / 100 + MeanPieceWidthCells();
                candidates.RemoveAll(piece => StripCentroid(piece).DistanceSquared(target) > reach * reach);
                Piece pick = candidates[rng.Range(0, candidates.Count)];
                chosen.Add(pick.Id);
                Place(pick);
            }
            return chosen;
        }

        long ISqrt64(long n)
        {
            long r = (long)Math.Sqrt(n);
            while (r * r > n) r--;
            while ((r + 1) * (r + 1) <= n) r++;
            return r;
        }

        /// <summary>The square root of the mean piece area, in cells.</summary>
        int MeanPieceWidthCells()
        {
            long cells = 0;
            foreach (Piece piece in _pieces)
                cells += piece.Cells.Length;
            return ISqrt((int)(cells / _pieces.Length));
        }

        Int2 StripCentroid(Piece piece) =>
            new Int2(_level.StripStart(piece.HomeWall) + piece.Centroid.X, piece.Centroid.Y);

        ScatterSpot[] ScatterLoose(Pcg32 rng, int[] surfaceWeights)
        {
            long totalWeight = 0;
            foreach (int weight in surfaceWeights)
            {
                if (weight <= 0)
                    throw new ArgumentException("Surface weights must be positive.");
                totalWeight += weight;
            }
            var spots = new List<ScatterSpot>();
            foreach (Group group in _groups)
            {
                if (group.State != GroupState.Loose)
                    continue;
                group.Rotation = rng.Range(0, 4);
                int pick = rng.Range(0, (int)totalWeight);
                int surface = 0;
                while (pick >= surfaceWeights[surface])
                {
                    pick -= surfaceWeights[surface];
                    surface++;
                }
                spots.Add(new ScatterSpot(group.Id, surface, rng.Range(0, 1001), rng.Range(0, 1001),
                    rng.Range(0, 360)));
            }
            return spots.ToArray();
        }

        // ------------------------------------------------------------------ queries

        public Group GetGroup(int id) => _groups[id] ?? throw new InvalidOperationException($"Group {id} was merged.");
        public bool GroupExists(int id) => id >= 0 && id < _groups.Length && _groups[id] != null;
        public Group GroupOfPiece(int pieceId) => _groups[_groupOfPiece[pieceId]];

        public IEnumerable<Group> Groups
        {
            get
            {
                foreach (Group group in _groups)
                    if (group != null)
                        yield return group;
            }
        }

        /// <summary>The piece stuck on this wall point (wall mm), or -1.</summary>
        public int PieceAt(int wall, Int2 pointMm)
        {
            int cellMm = _config.CellMm, half = cellMm / 2;
            int x = FloorDivide(pointMm.X, cellMm), y = FloorDivide(pointMm.Y, cellMm);
            if (!_areas[wall].InBounds(x, y))
                return -1;
            List<StuckCell> cover = _cover[wall][_areas[wall].Index(x, y)];
            if (cover == null)
                return -1;
            foreach (StuckCell stuck in cover)
                if (pointMm.X >= stuck.Center.X - half && pointMm.X < stuck.Center.X + half &&
                    pointMm.Y >= stuck.Center.Y - half && pointMm.Y < stuck.Center.Y + half)
                    return stuck.PieceId;
            return -1;
        }

        /// <summary>The centre of a mural cell, in wall mm.</summary>
        public Int2 CenterMm(Int2 cell) =>
            new Int2(cell.X * _config.CellMm + _config.CellMm / 2, cell.Y * _config.CellMm + _config.CellMm / 2);

        /// <summary>Where a mural cell's centre goes on the wall (wall mm) for a pose.</summary>
        public Int2 PosedCenter(Int2 cell, int rotation, Int2 offsetMm) => Int2.Rotate(CenterMm(cell), rotation) + offsetMm;

        /// <summary>Pieces of a section in their own spot.</summary>
        public int CorrectCount(int section) => _correctCount[section];
        public int SectionPieceCount(int section) => _sectionPieceCount[section];
        public bool IsSectionComplete(int section) => _correctCount[section] == _sectionPieceCount[section];
        public bool HandFull => _hand.Count >= _config.HandCapacity;
        public int SelectedGroup => SelectedSlot >= 0 ? _hand[SelectedSlot] : -1;

        /// <summary>Half the held item's mean piece width, in mm.</summary>
        public int SnapToleranceMm(Group group)
        {
            int meanArea = group.CellCount / group.Pieces.Count;
            return Math.Max(1, ISqrt(meanArea) * _config.CellMm * _config.SnapTolerancePercentOfWidth / 100);
        }

        public List<GameEvent> DrainEvents()
        {
            var drained = new List<GameEvent>(_events);
            _events.Clear();
            return drained;
        }

        // ------------------------------------------------------------------ hand actions

        /// <summary>
        /// Takes a loose group into the hand, turned to <paramref name="rotation"/> (quarter turns, 0..3): the
        /// Unity layer passes the turn the player sees it at, so it comes up the way it lay.
        /// </summary>
        public bool PickUp(int groupId, int rotation)
        {
            if (rotation < 0 || rotation > 3)
                throw new ArgumentOutOfRangeException(nameof(rotation), rotation, "Rotations are 0..3 quarter turns.");
            Group group = GetGroup(groupId);
            if (group.State != GroupState.Loose || HandFull)
                return false;
            group.Rotation = rotation;
            TakeIntoHand(group);
            _events.Add(new GameEvent(GameEventKind.PickedUp, group.Id));
            return true;
        }

        /// <summary>Peels a misplaced group off its wall into the hand.</summary>
        public bool Peel(int groupId)
        {
            Group group = GetGroup(groupId);
            if (group.State != GroupState.Misplaced || HandFull)
                return false;
            int wall = group.Wall;
            SetCover(group, wall, group.Rotation, group.Offset, stuck: false);
            group.Wall = -1;
            TakeIntoHand(group);
            _events.Add(new GameEvent(GameEventKind.Peeled, group.Id, wall));
            return true;
        }

        /// <summary>Lets go of the selected item (dropped, tossed or set down); returns its group id or -1.</summary>
        public int Release()
        {
            if (SelectedSlot < 0)
                return -1;
            Group group = GetGroup(_hand[SelectedSlot]);
            RemoveFromHand(group);
            group.State = GroupState.Loose;
            _events.Add(new GameEvent(GameEventKind.Released, group.Id));
            return group.Id;
        }

        public void Cycle(int delta)
        {
            if (_hand.Count == 0)
                return;
            SelectedSlot = ((SelectedSlot + delta) % _hand.Count + _hand.Count) % _hand.Count;
            _events.Add(new GameEvent(GameEventKind.HandChanged, _hand[SelectedSlot]));
        }

        public void SelectSlot(int slot)
        {
            if (slot < 0 || slot >= _hand.Count)
                return;
            SelectedSlot = slot;
            _events.Add(new GameEvent(GameEventKind.HandChanged, _hand[SelectedSlot]));
        }

        /// <summary>Turns the selected item by quarter turns (positive = counter-clockwise).</summary>
        public void Rotate(int quarterTurns)
        {
            if (SelectedSlot < 0)
                return;
            Group group = GetGroup(_hand[SelectedSlot]);
            group.Rotation = ((group.Rotation + quarterTurns) % 4 + 4) % 4;
            _events.Add(new GameEvent(GameEventKind.HandChanged, group.Id));
        }

        /// <summary>
        /// A new item goes in just before the selected one and becomes selected, so the one that was selected comes
        /// right after it (in the held stack: just below the new one).
        /// </summary>
        void TakeIntoHand(Group group)
        {
            group.State = GroupState.Held;
            int slot = Math.Max(0, SelectedSlot);
            _hand.Insert(slot, group.Id);
            SelectedSlot = slot;
        }

        void RemoveFromHand(Group group)
        {
            int slot = _hand.IndexOf(group.Id);
            if (slot < 0)
                throw new InvalidOperationException($"Group {group.Id} is not in the hand.");
            _hand.RemoveAt(slot);
            if (_hand.Count == 0)
                SelectedSlot = -1;
            else if (SelectedSlot >= _hand.Count || SelectedSlot > slot)
                SelectedSlot = Math.Max(0, SelectedSlot - 1);
        }

        // ------------------------------------------------------------------ placing

        /// <summary>
        /// What sticking the selected item at <paramref name="aim"/> (the wall point under the crosshair, in wall mm,
        /// where the item's centroid goes) would do. Snaps to the item's own spot or to misplaced groups it belongs
        /// next to when the aim is within half a piece width and the rotation matches; otherwise it sticks exactly
        /// where aimed. A snap spot that something is in the way of is still shown (Blocked, with what's in the way), so
        /// the player learns the spot and what to move. The own spot only counts once the item would touch a correctly placed piece, so a lucky
        /// guess in open wall isn't rewarded (nor told it's the spot). An aim that would put part of the item past the
        /// edge of the wall's area (its outer rectangle: the wall's ends, the free wall's top and bottom) is first moved
        /// back just far enough to keep it inside, so aiming past an edge pins the item to it; nothing else is moved for
        /// (furniture, the window or other stickers still block). <paramref name="distanceMm"/> is how far the aimed
        /// point is from the player (see ReachMm).
        /// </summary>
        public PlacementPreview PreviewPlacement(int wall, Int2 aim, int distanceMm)
        {
            if (SelectedSlot < 0)
                return new PlacementPreview(PlacementKind.None);
            if (distanceMm > _config.ReachMm)
                return new PlacementPreview(PlacementKind.OutOfReach);

            Group held = GetGroup(_hand[SelectedSlot]);
            int rotation = held.Rotation;
            long tolerance = SnapToleranceMm(held);
            long toleranceSquared = tolerance * tolerance;
            Int2 centroid = held.Centroid;

            // Its own spot, next to the finished part of the mural (aimed as is: its frame may reach past the area).
            bool ownSpot = aim.DistanceSquared(CenterMm(centroid)) <= toleranceSquared;
            aim = KeepInsideArea(held, wall, rotation, aim);
            if (wall == held.HomeWall && rotation == 0 && (ownSpot || aim.DistanceSquared(CenterMm(centroid)) <= toleranceSquared) &&
                TouchesCorrect(held))
            {
                return Fits(held, wall, 0, Int2.Zero) == Fit.Ok
                    ? new PlacementPreview(PlacementKind.Correct, wall, 0, Int2.Zero)
                    : BlockedPreview(held, wall, 0, Int2.Zero, null, PlacementKind.Correct);
            }

            // Next to a misplaced group it belongs with.
            Group nearest = null;
            long nearestDistance = long.MaxValue;
            foreach (Group other in _groups)
            {
                if (other == null || other.State != GroupState.Misplaced || other.Wall != wall ||
                    other.Rotation != rotation || other.HomeWall != held.HomeWall)
                    continue;
                long d = aim.DistanceSquared(PosedCenter(centroid, rotation, other.Offset));
                if (d <= toleranceSquared && d < nearestDistance && AreAdjacent(held, other))
                {
                    nearest = other;
                    nearestDistance = d;
                }
            }
            if (nearest != null)
            {
                var joins = new List<int> { nearest.Id };
                foreach (Group other in _groups)
                    if (other != null && other != nearest && other.State == GroupState.Misplaced &&
                        other.Wall == wall && other.Rotation == rotation && other.Offset == nearest.Offset &&
                        AreAdjacent(held, other))
                        joins.Add(other.Id);
                // Too big a group never joins; a join spot that's in the way is shown, like a blocked own spot.
                if (FitsSizeLimit(held, joins))
                    return Fits(held, wall, rotation, nearest.Offset) == Fit.Ok
                        ? new PlacementPreview(PlacementKind.Join, wall, rotation, nearest.Offset, joins.ToArray())
                        : BlockedPreview(held, wall, rotation, nearest.Offset, joins.ToArray(), PlacementKind.Join);
            }

            // Exactly where aimed.
            Int2 offset = aim - Int2.Rotate(CenterMm(centroid), rotation);
            return Fits(held, wall, rotation, offset) == Fit.Ok
                ? new PlacementPreview(PlacementKind.Misplaced, wall, rotation, offset)
                : new PlacementPreview(PlacementKind.Invalid, wall, rotation, offset);
        }

        /// <summary>A snap spot that something is in the way of; clearable when only misplaced stickers are.</summary>
        PlacementPreview BlockedPreview(Group held, int wall, int rotation, Int2 offset, int[] joins, PlacementKind snap)
        {
            int[] blockers = Blockers(held, wall, rotation, offset);
            bool clearable = blockers.Length > 0 && Fits(held, wall, rotation, offset, blockers) == Fit.Ok;
            foreach (int id in blockers)
                clearable &= _groups[id].State == GroupState.Misplaced;
            return new PlacementPreview(PlacementKind.Blocked, wall, rotation, offset, joins, blockers, snap, clearable);
        }

        /// <summary>
        /// Every cell a group's pieces cover when stuck: their own cells, and their frame's cells (Piece.FrameCells), which
        /// it tells apart.
        /// </summary>
        IEnumerable<(int PieceId, Int2 Cell, bool Frame)> Footprint(Group group)
        {
            foreach (int pieceId in group.Pieces)
            {
                Piece piece = _pieces[pieceId];
                foreach (Int2 cell in piece.Cells)
                    yield return (pieceId, cell, false);
                foreach (Int2 cell in piece.FrameCells)
                    yield return (pieceId, cell, true);
            }
        }

        /// <summary>
        /// Moves an aim (where the group's centroid goes) so the group, posed there, lies within the wall area's outer
        /// rectangle: a bounding-box shift, by at most how far it pokes out on each axis.
        /// </summary>
        Int2 KeepInsideArea(Group group, int wall, int rotation, Int2 aim)
        {
            WallArea area = _areas[wall];
            int cellMm = _config.CellMm, half = cellMm / 2;
            Int2 offset = aim - Int2.Rotate(CenterMm(group.Centroid), rotation);
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach ((int _, Int2 cell, bool _) in Footprint(group))
            {
                Int2 c = PosedCenter(cell, rotation, offset);
                minX = Math.Min(minX, c.X - half);
                maxX = Math.Max(maxX, c.X + half);
                minY = Math.Min(minY, c.Y - half);
                maxY = Math.Max(maxY, c.Y + half);
            }
            return aim + new Int2(ShiftInside(minX, maxX, 0, area.Width * cellMm),
                ShiftInside(minY, maxY, -area.Below * cellMm, (area.Height + area.Above) * cellMm));
        }

        /// <summary>How far to move the span [lo, hi] to bring it inside [min, max] (its low end wins if it can't fit).</summary>
        static int ShiftInside(int lo, int hi, int min, int max) => lo < min ? min - lo : hi > max ? max - hi : 0;

        /// <summary>Whether a piece of the group shares a cell edge (in the finished mural) with a correctly placed piece.</summary>
        public bool TouchesCorrect(Group group)
        {
            foreach (int id in group.Pieces)
                foreach (int neighbor in _pieces[id].Neighbors)
                    if (GroupOfPiece(neighbor).State == GroupState.Correct)
                        return true;
            return false;
        }

        /// <summary>
        /// Sticks the selected item as PreviewPlacement describes (aim in wall mm); false when it can't go there. A
        /// clearable blocked snap first knocks the misplaced stickers in the way off the wall (KnockedOff: they're loose).
        /// </summary>
        public bool Place(int wall, Int2 aim, int distanceMm)
        {
            PlacementPreview preview = PreviewPlacement(wall, aim, distanceMm);
            if (!preview.CanPlace)
                return false;

            Group held = GetGroup(_hand[SelectedSlot]);
            RemoveFromHand(held);
            PlacementKind kind = preview.Kind;
            if (kind == PlacementKind.Blocked)
            {
                foreach (int id in preview.Blockers)
                    KnockOff(GetGroup(id));
                kind = preview.BlockedSnap;
            }
            switch (kind)
            {
                case PlacementKind.Correct:
                    held.Rotation = 0;
                    StickCorrect(held);
                    _events.Add(new GameEvent(GameEventKind.PlacedCorrect, held.Id, wall));
                    // A group can span sections; each one it fills up completes now (it just gained pieces).
                    var touched = new SortedSet<int>();
                    foreach (int id in held.Pieces)
                        touched.Add(_pieces[id].Section);
                    foreach (int section in touched)
                        if (IsSectionComplete(section))
                            _events.Add(new GameEvent(GameEventKind.SectionCompleted, -1, wall, section: section));
                    if (AllSectionsComplete())
                    {
                        IsComplete = true;
                        _events.Add(new GameEvent(GameEventKind.AllCompleted));
                    }
                    break;

                case PlacementKind.Join:
                    StickMisplaced(held, wall, preview.Rotation, preview.Offset);
                    Group survivor = GetGroup(preview.JoinGroups[0]);
                    var merged = new List<int> { held.Id };
                    for (int i = 1; i < preview.JoinGroups.Length; i++)
                        merged.Add(preview.JoinGroups[i]);
                    foreach (int id in merged)
                        MergeInto(survivor, GetGroup(id));
                    _events.Add(new GameEvent(GameEventKind.Joined, survivor.Id, wall, merged.ToArray()));
                    break;

                case PlacementKind.Misplaced:
                    StickMisplaced(held, wall, preview.Rotation, preview.Offset);
                    _events.Add(new GameEvent(GameEventKind.PlacedMisplaced, held.Id, wall));
                    break;

                default:
                    throw new InvalidOperationException($"Unexpected placement {preview.Kind}.");
            }
            return true;
        }

        void KnockOff(Group group)
        {
            if (group.State != GroupState.Misplaced)
                throw new InvalidOperationException($"Only misplaced stickers are knocked off, not group {group.Id} ({group.State}).");
            int wall = group.Wall;
            SetCover(group, wall, group.Rotation, group.Offset, stuck: false);
            group.Wall = -1;
            group.State = GroupState.Loose;
            _events.Add(new GameEvent(GameEventKind.KnockedOff, group.Id, wall));
        }

        bool AllSectionsComplete()
        {
            for (int s = 0; s < _correctCount.Length; s++)
                if (!IsSectionComplete(s))
                    return false;
            return true;
        }

        void StickCorrect(Group group)
        {
            group.State = GroupState.Correct;
            group.Wall = group.HomeWall;
            group.Rotation = 0;
            group.Offset = Int2.Zero;
            SetCover(group, group.Wall, 0, Int2.Zero, stuck: true);
            foreach (int id in group.Pieces)
                _correctCount[_pieces[id].Section]++;
        }

        void StickMisplaced(Group group, int wall, int rotation, Int2 offset)
        {
            group.State = GroupState.Misplaced;
            group.Wall = wall;
            group.Rotation = rotation;
            group.Offset = offset;
            SetCover(group, wall, rotation, offset, stuck: true);
        }

        void MergeInto(Group survivor, Group merged)
        {
            foreach (int pieceId in merged.Pieces)
            {
                survivor.Add(_pieces[pieceId]);
                _groupOfPiece[pieceId] = survivor.Id;
            }
            _groups[merged.Id] = null;
        }

        void SetCover(Group group, int wall, int rotation, Int2 offset, bool stuck)
        {
            WallArea area = _areas[wall];
            foreach ((int pieceId, Int2 cell, bool frame) in Footprint(group))
            {
                Int2 center = PosedCenter(cell, rotation, offset);
                CoveredCells(center, out int x0, out int y0, out int x1, out int y1);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (frame && !area.InBounds(x, y))
                        continue; // a correct piece's frame past the wall area (Fits): nothing else can go there
                    int i = area.Index(x, y);
                    if (stuck)
                    {
                        (_cover[wall][i] ??= new List<StuckCell>()).Add(new StuckCell(pieceId, center));
                        continue;
                    }
                    // Remove just this square: other squares of the same piece can cover the same wall cell.
                    List<StuckCell> cover = _cover[wall][i];
                    int index = cover.FindIndex(c => c.PieceId == pieceId && c.Center == center);
                    if (index < 0)
                        throw new InvalidOperationException($"Piece {pieceId} wasn't stuck at {center} over cell ({x}, {y}).");
                    cover.RemoveAt(index);
                }
            }
        }

        /// <summary>The wall cells a square centred at a wall-mm point covers part of.</summary>
        void CoveredCells(Int2 center, out int x0, out int y0, out int x1, out int y1)
        {
            int cellMm = _config.CellMm, half = cellMm / 2;
            x0 = FloorDivide(center.X - half, cellMm);
            y0 = FloorDivide(center.Y - half, cellMm);
            x1 = FloorDivide(center.X + half - 1, cellMm);
            y1 = FloorDivide(center.Y + half - 1, cellMm);
        }

        enum Fit
        {
            Ok,
            OffArea,
            Overlaps
        }

        /// <summary>
        /// Whether a group fits at a pose: every cell of its footprint (its frame's too) on open wall (the mural, or free
        /// wall above or below it; no edge, window or furniture under any part of it) and none overlapping a stuck cell
        /// (but those of the <paramref name="ignored"/> groups). Squares that only touch don't overlap. In its own spot
        /// its frame needn't be on open wall: the room is built round it there.
        /// </summary>
        Fit Fits(Group group, int wall, int rotation, Int2 offset, int[] ignored = null)
        {
            WallArea area = _areas[wall];
            int cellMm = _config.CellMm;
            bool home = wall == group.HomeWall && rotation == 0 && offset == Int2.Zero;
            foreach ((int _, Int2 cell, bool frame) in Footprint(group))
            {
                Int2 center = PosedCenter(cell, rotation, offset);
                CoveredCells(center, out int x0, out int y0, out int x1, out int y1);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (frame && home && !area.InBounds(x, y))
                        continue;
                    if (!area.IsOpen(x, y) && !(frame && home))
                        return Fit.OffArea;
                    List<StuckCell> cover = _cover[wall][area.Index(x, y)];
                    if (cover == null)
                        continue;
                    foreach (StuckCell stuck in cover)
                        if (Math.Abs(stuck.Center.X - center.X) < cellMm && Math.Abs(stuck.Center.Y - center.Y) < cellMm &&
                            (ignored == null || Array.IndexOf(ignored, _groupOfPiece[stuck.PieceId]) < 0))
                            return Fit.Overlaps;
                }
            }
            return Fit.Ok;
        }

        /// <summary>The stuck groups (sorted ids) with a cell overlapping the group posed this way.</summary>
        int[] Blockers(Group group, int wall, int rotation, Int2 offset)
        {
            WallArea area = _areas[wall];
            int cellMm = _config.CellMm;
            var found = new SortedSet<int>();
            foreach ((int _, Int2 cell, bool _) in Footprint(group))
            {
                Int2 center = PosedCenter(cell, rotation, offset);
                CoveredCells(center, out int x0, out int y0, out int x1, out int y1);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (!area.InBounds(x, y))
                        continue;
                    List<StuckCell> cover = _cover[wall][area.Index(x, y)];
                    if (cover == null)
                        continue;
                    foreach (StuckCell stuck in cover)
                        if (Math.Abs(stuck.Center.X - center.X) < cellMm && Math.Abs(stuck.Center.Y - center.Y) < cellMm)
                            found.Add(_groupOfPiece[stuck.PieceId]);
                }
            }
            var ids = new int[found.Count];
            found.CopyTo(ids);
            return ids;
        }

        static int FloorDivide(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        bool AreAdjacent(Group a, Group b)
        {
            foreach (int pieceId in a.Pieces)
            foreach (int neighbor in _pieces[pieceId].Neighbors)
                if (_groupOfPiece[neighbor] == b.Id)
                    return true;
            return false;
        }

        /// <summary>The merged group's diameter (its two farthest cells) must stay within MaxGroupDiameterMm.</summary>
        bool FitsSizeLimit(Group held, List<int> joins)
        {
            // Per mural row, only the leftmost and rightmost cells can be on the convex hull.
            var rowMin = new Dictionary<int, int>();
            var rowMax = new Dictionary<int, int>();
            void AddGroup(Group g)
            {
                foreach (int pieceId in g.Pieces)
                foreach (Int2 c in _pieces[pieceId].Cells)
                {
                    rowMin[c.Y] = rowMin.TryGetValue(c.Y, out int lo) ? Math.Min(lo, c.X) : c.X;
                    rowMax[c.Y] = rowMax.TryGetValue(c.Y, out int hi) ? Math.Max(hi, c.X) : c.X;
                }
            }
            AddGroup(held);
            foreach (int id in joins)
                AddGroup(GetGroup(id));

            var points = new List<Int2>();
            foreach (KeyValuePair<int, int> row in rowMin)
            {
                points.Add(new Int2(row.Value, row.Key));
                points.Add(new Int2(rowMax[row.Key], row.Key));
            }
            long maxCells = _config.CellsFromMm(_config.MaxGroupDiameterMm);
            return Diameter2(points) <= maxCells * maxCells;
        }

        static long Diameter2(List<Int2> points)
        {
            long best = 0;
            for (int i = 0; i < points.Count; i++)
            for (int j = i + 1; j < points.Count; j++)
                best = Math.Max(best, points[i].DistanceSquared(points[j]));
            return best;
        }

        static int ISqrt(int n)
        {
            int lo = 0, hi = Math.Min(n, 46340);
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (mid * mid <= n) lo = mid;
                else hi = mid - 1;
            }
            return lo;
        }
    }
}
