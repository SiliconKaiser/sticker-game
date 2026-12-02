using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using StickerGame.Core;

namespace StickerGame.Tests
{
    public class CuttingTests
    {
        [Test]
        public void ChildrensRoomWallsCutIntoValidPieces()
        {
            var config = new GameConfig();
            var rng = new Pcg32(7, 1);
            foreach (WallSpec wall in Levels.ChildrensRoom())
            {
                int[] colors = TestLevels.PaintingLikeColors(wall, 11);
                CutResult cut = MuralCutter.Cut(wall, colors, config, rng);
                Assert.IsEmpty(MuralCutter.InvalidPieces(cut, colors, config), wall.Name);

                int muralCells = 0;
                for (int y = 0; y < wall.Height; y++)
                for (int x = 0; x < wall.Width; x++)
                {
                    bool mural = wall.IsMural(x, y);
                    if (mural) muralCells++;
                    Assert.AreEqual(mural, cut.OwnerAt(x, y) >= 0, $"{wall.Name} cell {x},{y}");
                }
                Assert.AreEqual((muralCells + 200) / 400, cut.PieceCount, wall.Name);
            }
        }

        [TestCase(1UL)]
        [TestCase(2UL)]
        [TestCase(3UL)]
        public void ChildrensRoomCutsWithOtherSeeds(ulong seed)
        {
            var config = new GameConfig();
            var rng = new Pcg32(seed, 1);
            foreach (WallSpec wall in Levels.ChildrensRoom())
            {
                int[] colors = TestLevels.PaintingLikeColors(wall, seed + 20);
                CutResult cut = MuralCutter.Cut(wall, colors, config, rng);
                Assert.IsEmpty(MuralCutter.InvalidPieces(cut, colors, config), wall.Name);
            }
        }

        [Test]
        public void SingleColorWallStillAvoidsLookAlikes()
        {
            var wall = new WallSpec("Flat", "none", StickerTexture.Matte, 80, 60);
            int[] colors = Enumerable.Repeat(0x808080, wall.CellCount).ToArray();
            var config = new GameConfig();
            CutResult cut = MuralCutter.Cut(wall, colors, config, new Pcg32(3));
            Assert.IsEmpty(MuralCutter.InvalidPieces(cut, colors, config));
        }

        [Test]
        public void SameSeedCutsTheSameWay()
        {
            WallSpec wall = Levels.ChildrensRoom()[1];
            int[] colors = TestLevels.PaintingLikeColors(wall, 5);
            var config = new GameConfig();
            CutResult a = MuralCutter.Cut(wall, colors, config, new Pcg32(42));
            CutResult b = MuralCutter.Cut(wall, colors, config, new Pcg32(42));
            CollectionAssert.AreEqual(a.Owner, b.Owner);
        }

        [Test]
        public void AspectRuleRejectsSkinnyPieces()
        {
            // Two pieces: a 30x4 strip and the rest. The strip breaks the 2:1 limit.
            var wall = new WallSpec("Strip", "none", StickerTexture.Matte, 30, 8);
            var owner = new int[wall.CellCount];
            for (int y = 0; y < wall.Height; y++)
            for (int x = 0; x < wall.Width; x++)
                owner[wall.Index(x, y)] = y < 4 ? 0 : 1;
            var cut = new CutResult(wall, owner, new[] { new Int2(15, 1), new Int2(15, 6) }, new int[2]);
            int[] colors = TestLevels.PaintingLikeColors(wall, 1);
            var config = new GameConfig { AreaTolerancePercent = 100 };
            CollectionAssert.AreEquivalent(new[] { 0, 1 }, MuralCutter.InvalidPieces(cut, colors, config));
        }
    }

    public class SessionTests
    {
        [Test]
        public void AnchorsAreInnerPiecesAndStartCorrect()
        {
            Session session = TestLevels.Room();
            for (int w = 0; w < session.Walls.Count; w++)
            {
                int total = session.PieceCount(w);
                int expected = System.Math.Max(1, (total * 50 + 500) / 1000);
                var anchors = session.Groups.Where(g => g.HomeWall == w && g.State == GroupState.Correct).ToList();
                Assert.AreEqual(expected, anchors.Count);
                Assert.AreEqual(expected, session.CorrectCount(w));
                foreach (Group anchor in anchors)
                    Assert.IsFalse(session.Pieces[anchor.Pieces[0]].IsEdge);
            }
        }

        [Test]
        public void EveryLoosePieceIsScattered()
        {
            Session session = TestLevels.Room();
            int loose = session.Groups.Count(g => g.State == GroupState.Loose);
            Assert.AreEqual(loose, session.Scatter.Count);
            Assert.That(session.Scatter.All(s => s.Surface >= 0 && s.Surface < 2));
        }

        [Test]
        public void SameSeedsReplayTheSameGame()
        {
            Session a = TestLevels.Room(), b = TestLevels.Room();
            CollectionAssert.AreEqual(a.Scatter.Select(s => (s.Group, s.Surface, s.UPermille, s.YawDegrees)),
                b.Scatter.Select(s => (s.Group, s.Surface, s.UPermille, s.YawDegrees)));
            CollectionAssert.AreEqual(a.Groups.Select(g => g.Rotation), b.Groups.Select(g => g.Rotation));
        }

        [Test]
        public void HandHoldsAtMostFive()
        {
            Session session = TestLevels.Room();
            var loose = session.Groups.Where(g => g.State == GroupState.Loose).Take(6).ToList();
            for (int i = 0; i < 5; i++)
                Assert.IsTrue(session.PickUp(loose[i].Id));
            Assert.IsFalse(session.PickUp(loose[5].Id));
            Assert.AreEqual(4, session.SelectedSlot);
            session.Cycle(1);
            Assert.AreEqual(0, session.SelectedSlot);
            session.Cycle(-1);
            Assert.AreEqual(4, session.SelectedSlot);
            session.SelectSlot(2);
            Assert.AreEqual(loose[2].Id, session.SelectedGroup);
            Assert.AreEqual(loose[2].Id, session.Release());
            Assert.AreEqual(GroupState.Loose, loose[2].State);
            Assert.AreEqual(4, session.Hand.Count);
        }

        [Test]
        public void RotationWrapsInQuarterTurns()
        {
            Session session = TestLevels.Room();
            Group g = TestLevels.Hold(session, TestLevels.LoosePiece(session, 0));
            int start = g.Rotation;
            session.Rotate(1);
            Assert.AreEqual((start + 1) % 4, g.Rotation);
            session.Rotate(-2);
            Assert.AreEqual((start + 3) % 4, g.Rotation);
            session.Rotate(1);
            Assert.AreEqual(start, g.Rotation);
        }

        [Test]
        public void SnapsIntoItsOwnSpotWithinHalfAPieceWidth()
        {
            Session session = TestLevels.Room();
            Piece piece = TestLevels.LoosePiece(session, 0);
            Group g = TestLevels.Hold(session, piece, rotation: 0);
            int tolerance = session.SnapToleranceMm(g);
            Assert.GreaterOrEqual(tolerance, 80);

            Int2 nearAim = session.CenterMm(piece.Centroid) + new Int2(tolerance - 1, 0);
            PlacementPreview preview = session.PreviewPlacement(0, nearAim, 1000);
            Assert.AreEqual(PlacementKind.Correct, preview.Kind);
            Assert.AreEqual(Int2.Zero, preview.Offset);

            Assert.IsTrue(session.Place(0, nearAim, 1000));
            Assert.AreEqual(GroupState.Correct, g.State);
            Assert.AreEqual(piece.Id, session.PieceAt(0, session.CenterMm(piece.Cells[0])));
            Assert.IsFalse(session.Peel(g.Id), "Correct pieces are permanent.");
            Assert.That(session.DrainEvents().Any(e => e.Kind == GameEventKind.PlacedCorrect));
        }

        [Test]
        public void NoSnapWithWrongRotationOrOnAnotherWall()
        {
            Session session = TestLevels.Room();
            Piece piece = TestLevels.LoosePiece(session, 0);
            TestLevels.Hold(session, piece, rotation: 1);
            Assert.AreNotEqual(PlacementKind.Correct, session.PreviewPlacement(0, session.CenterMm(piece.Centroid), 1000).Kind);

            session.Rotate(-1);
            Assert.AreNotEqual(PlacementKind.Correct, session.PreviewPlacement(1, session.CenterMm(piece.Centroid), 1000).Kind);
            Assert.AreEqual(PlacementKind.Correct, session.PreviewPlacement(0, session.CenterMm(piece.Centroid), 1000).Kind);
        }

        [Test]
        public void NothingSticksBeyondArmsReach()
        {
            Session session = TestLevels.Room();
            Piece piece = TestLevels.LoosePiece(session, 0);
            TestLevels.Hold(session, piece, rotation: 0);
            Assert.AreEqual(PlacementKind.OutOfReach, session.PreviewPlacement(0, session.CenterMm(piece.Centroid), 1501).Kind);
            Assert.IsFalse(session.Place(0, session.CenterMm(piece.Centroid), 1501));
        }

        [Test]
        public void MisplacedStickerBlocksTheRightSpot()
        {
            Session session = TestLevels.Room();
            Piece target = TestLevels.LoosePiece(session, 0, inner: true);
            Piece blocker = session.Pieces.First(p => p.HomeWall == 1 &&
                                                     session.GroupOfPiece(p.Id).State == GroupState.Loose);
            TestLevels.Hold(session, blocker, rotation: 0);
            Assert.AreEqual(PlacementKind.Misplaced, session.PreviewPlacement(0, session.CenterMm(target.Centroid), 1000).Kind);
            Assert.IsTrue(session.Place(0, session.CenterMm(target.Centroid), 1000));
            Assert.AreEqual(GroupState.Misplaced, session.GroupOfPiece(blocker.Id).State);

            TestLevels.Hold(session, target, rotation: 0);
            Assert.AreEqual(PlacementKind.Blocked, session.PreviewPlacement(0, session.CenterMm(target.Centroid), 1000).Kind);
            Assert.IsFalse(session.Place(0, session.CenterMm(target.Centroid), 1000));

            // Peel the blocker off and the spot is free again.
            Assert.IsTrue(session.Peel(session.GroupOfPiece(blocker.Id).Id));
            session.SelectSlot(0);
            Assert.AreEqual(target.Id, session.GetGroup(session.SelectedGroup).Pieces[0]);
            Assert.AreEqual(PlacementKind.Correct, session.PreviewPlacement(0, session.CenterMm(target.Centroid), 1000).Kind);
        }

        [Test]
        public void MisplacedStickersCannotOverlap()
        {
            Session session = TestLevels.Room();
            var loose = TestLevels.LoosePieces(session, 1).ToList();
            Piece a = loose[0], b = loose[1];
            TestLevels.Hold(session, a, rotation: 2);
            Int2 aim = TestLevels.FreeAim(session, 0, a, 2);
            Assert.IsTrue(session.Place(0, aim, 1000));

            TestLevels.Hold(session, b, rotation: 2);
            Assert.AreEqual(PlacementKind.Invalid, session.PreviewPlacement(0, aim, 1000).Kind);
        }

        [Test]
        public void MisplacedStickersGoExactlyWhereAimed()
        {
            Session session = TestLevels.Room();
            Piece piece = TestLevels.LoosePiece(session, 1);
            TestLevels.Hold(session, piece, rotation: 1);
            Int2 aim = TestLevels.FreeAim(session, 0, piece, 1);
            Assert.AreNotEqual(0, aim.X % session.Config.CellMm, "the aim is between cell centres");
            Assert.IsTrue(session.Place(0, aim, 1000));

            Group group = session.GroupOfPiece(piece.Id);
            Assert.AreEqual(GroupState.Misplaced, group.State);
            Assert.AreEqual(aim, session.PosedCenter(piece.Centroid, 1, group.Offset), "its centroid is at the aim");
            foreach (Int2 cell in piece.Cells)
                Assert.AreEqual(piece.Id, session.PieceAt(0, session.PosedCenter(cell, 1, group.Offset)));

            // Peeling it off frees the spot again.
            Int2 offset = group.Offset;
            Assert.IsTrue(session.Peel(group.Id));
            foreach (Int2 cell in piece.Cells)
                Assert.AreEqual(-1, session.PieceAt(0, session.PosedCenter(cell, 1, offset)));
            Assert.AreEqual(PlacementKind.Misplaced, session.PreviewPlacement(0, aim, 1000).Kind);
            Assert.IsTrue(session.Place(0, aim, 1000));
        }

        [Test]
        public void StickersMayTouchButNotOverlapByAMillimetre()
        {
            // A small size limit keeps the neighbors from joining, so the overlap rule decides.
            Session session = TestLevels.Room(new GameConfig { MaxGroupDiameterMm = 300 });
            (Piece a, Piece b, Int2 shift) = TestLevels.NeighborPairWithFreeShift(session, 0);
            Int2 toward = TestLevels.StepFromTo(b, a);
            TestLevels.Hold(session, a, rotation: 0);
            Assert.IsTrue(session.Place(0, session.CenterMm(a.Centroid + shift), 1000));

            TestLevels.Hold(session, b, rotation: 0);
            Int2 touching = session.CenterMm(b.Centroid + shift);
            Assert.AreEqual(PlacementKind.Misplaced, session.PreviewPlacement(0, touching, 1000).Kind);
            Assert.AreEqual(PlacementKind.Invalid, session.PreviewPlacement(0, touching + toward, 1000).Kind);
            Assert.AreEqual(PlacementKind.Misplaced,
                session.PreviewPlacement(0, touching - toward, 1000).Kind, "a millimetre gap is fine");
        }

        [Test]
        public void NeighborsJoinIntoAGroupThatMovesAndSnapsAsOne()
        {
            Session session = TestLevels.Room();
            (Piece a, Piece b, Int2 shift) = TestLevels.NeighborPairWithFreeShift(session, 0);

            TestLevels.Hold(session, a, rotation: 0);
            Assert.IsTrue(session.Place(0, session.CenterMm(a.Centroid + shift), 1000));
            TestLevels.Hold(session, b, rotation: 0);
            // Slightly off: still within half a piece width.
            Int2 aim = session.CenterMm(b.Centroid + shift) + new Int2(23, -17);
            Assert.AreEqual(PlacementKind.Join, session.PreviewPlacement(0, aim, 1000).Kind);
            session.DrainEvents();
            Assert.IsTrue(session.Place(0, aim, 1000));

            GameEvent joined = session.DrainEvents().Single(e => e.Kind == GameEventKind.Joined);
            Group group = session.GetGroup(joined.Group);
            CollectionAssert.AreEquivalent(new[] { a.Id, b.Id }, group.Pieces);
            Assert.AreEqual(GroupState.Misplaced, group.State);
            Assert.AreSame(group, session.GroupOfPiece(b.Id));

            // Peel the pair and stick it into its own spot in one go.
            Assert.IsTrue(session.Peel(group.Id));
            Assert.AreEqual(PlacementKind.Correct, session.PreviewPlacement(0, session.CenterMm(group.Centroid), 1000).Kind);
            Assert.IsTrue(session.Place(0, session.CenterMm(group.Centroid), 1000));
            Assert.AreEqual(GroupState.Correct, group.State);
            Assert.AreEqual(a.Id, session.PieceAt(0, session.CenterMm(a.Cells[0])));
            Assert.AreEqual(b.Id, session.PieceAt(0, session.CenterMm(b.Cells[0])));
        }

        [Test]
        public void NonNeighborsDoNotJoin()
        {
            Session session = TestLevels.Room();
            (Piece a, Piece _, Int2 shift) = TestLevels.NeighborPairWithFreeShift(session, 0);
            Piece stranger = session.Pieces.First(p => p.HomeWall == 0 && p.Id != a.Id &&
                                                      !a.Neighbors.Contains(p.Id) &&
                                                      session.GroupOfPiece(p.Id).State == GroupState.Loose);
            TestLevels.Hold(session, a, rotation: 0);
            Assert.IsTrue(session.Place(0, session.CenterMm(a.Centroid + shift), 1000));
            TestLevels.Hold(session, stranger, rotation: 0);
            PlacementPreview preview = session.PreviewPlacement(0, session.CenterMm(stranger.Centroid + shift), 1000);
            Assert.AreNotEqual(PlacementKind.Join, preview.Kind);
        }

        [Test]
        public void GroupsStopGrowingAtTheSizeLimit()
        {
            Session session = TestLevels.Room(new GameConfig { MaxGroupDiameterMm = 300 });
            (Piece a, Piece b, Int2 shift) = TestLevels.NeighborPairWithFreeShift(session, 0);
            TestLevels.Hold(session, a, rotation: 0);
            Assert.IsTrue(session.Place(0, session.CenterMm(a.Centroid + shift), 1000));
            TestLevels.Hold(session, b, rotation: 0);
            Assert.AreNotEqual(PlacementKind.Join, session.PreviewPlacement(0, session.CenterMm(b.Centroid + shift), 1000).Kind);
        }

        [Test]
        public void JoiningNeedsTheSameRotation()
        {
            Session session = TestLevels.Room();
            (Piece a, Piece b, Int2 shift) = TestLevels.NeighborPairWithFreeShift(session, 0);
            TestLevels.Hold(session, a, rotation: 0);
            Assert.IsTrue(session.Place(0, session.CenterMm(a.Centroid + shift), 1000));
            TestLevels.Hold(session, b, rotation: 1);
            Assert.AreNotEqual(PlacementKind.Join, session.PreviewPlacement(0, session.CenterMm(b.Centroid + shift), 1000).Kind);
        }

        [Test]
        public void FinishingEveryPieceCompletesSectionsAndTheGame()
        {
            Session session = TestLevels.Room();
            for (int w = 0; w < session.Walls.Count; w++)
            {
                foreach (Piece piece in session.Pieces.Where(p => p.HomeWall == w).ToList())
                {
                    if (session.GroupOfPiece(piece.Id).State == GroupState.Correct)
                        continue;
                    TestLevels.Hold(session, piece, rotation: 0);
                    Assert.IsTrue(session.Place(w, session.CenterMm(piece.Centroid), 1000), $"piece {piece.Id}");
                }
                Assert.IsTrue(session.IsSectionComplete(w));
                Assert.That(session.DrainEvents().Count(e => e.Kind == GameEventKind.SectionCompleted && e.Wall == w),
                    Is.EqualTo(1));
            }
            Assert.IsTrue(session.IsComplete);
        }
    }

    static class TestLevels
    {
        /// <summary>A small two-wall room with 200 mm pieces, quick to cut.</summary>
        public static Session Room(GameConfig config = null)
        {
            config ??= new GameConfig();
            config.TargetPieceSideMm = 200;
            var walls = new[]
            {
                new WallSpec("A", "none", StickerTexture.Matte, 60, 40,
                    new Obstacle(ObstacleKind.Window, new CellRect(25, 15, 12, 12))),
                new WallSpec("B", "none", StickerTexture.Glossy, 50, 40)
            };
            int[][] colors = walls.Select((w, i) => PaintingLikeColors(w, (ulong)i + 1)).ToArray();
            return Session.Create(config, walls, colors, 1234, 99, new[] { 3, 1 });
        }

        /// <summary>Smooth gradients plus noise, like a painting.</summary>
        public static int[] PaintingLikeColors(WallSpec wall, ulong seed)
        {
            var rng = new Pcg32(seed, 7);
            var colors = new int[wall.CellCount];
            for (int y = 0; y < wall.Height; y++)
            for (int x = 0; x < wall.Width; x++)
            {
                int r = (x * 255 / wall.Width + rng.Range(0, 40)) & 0xFF;
                int g = (y * 255 / wall.Height + rng.Range(0, 40)) & 0xFF;
                int b = ((x + y) * 3 + rng.Range(0, 40)) & 0xFF;
                colors[wall.Index(x, y)] = (r << 16) | (g << 8) | b;
            }
            return colors;
        }

        public static IEnumerable<Piece> LoosePieces(Session session, int wall) =>
            session.Pieces.Where(p => p.HomeWall == wall && session.GroupOfPiece(p.Id).State == GroupState.Loose);

        public static Piece LoosePiece(Session session, int wall, bool inner = false) =>
            LoosePieces(session, wall).First(p => !inner || !p.IsEdge);

        public static Group Hold(Session session, Piece piece, int? rotation = null)
        {
            Group group = session.GroupOfPiece(piece.Id);
            Assert.IsTrue(session.PickUp(group.Id), $"pick up piece {piece.Id}");
            if (rotation.HasValue)
                session.Rotate(rotation.Value - group.Rotation);
            return group;
        }

        /// <summary>An aim (wall mm, off the cell centres) where the held piece sticks misplaced.</summary>
        public static Int2 FreeAim(Session session, int wall, Piece held, int rotation)
        {
            WallSpec spec = session.Walls[wall];
            for (int y = 0; y < spec.Height; y++)
            for (int x = 0; x < spec.Width; x++)
            {
                Int2 aim = session.CenterMm(new Int2(x, y)) + new Int2(7, -3);
                if (session.PreviewPlacement(wall, aim, 1000).Kind == PlacementKind.Misplaced)
                    return aim;
            }
            Assert.Fail($"No free spot for piece {held.Id} at rotation {rotation}.");
            return default;
        }

        /// <summary>A one-millimetre step from a cell of <paramref name="from"/> into a cell of <paramref name="to"/> next to it.</summary>
        public static Int2 StepFromTo(Piece from, Piece to)
        {
            var target = new HashSet<Int2>(to.Cells);
            var steps = new[] { new Int2(1, 0), new Int2(-1, 0), new Int2(0, 1), new Int2(0, -1) };
            foreach (Int2 cell in from.Cells)
            foreach (Int2 step in steps)
                if (target.Contains(cell + step))
                    return step;
            Assert.Fail($"Pieces {from.Id} and {to.Id} don't touch.");
            return default;
        }

        /// <summary>Two loose neighbors and a shift (beyond snapping range) where both fit, misplaced.</summary>
        public static (Piece, Piece, Int2) NeighborPairWithFreeShift(Session session, int wall)
        {
            WallSpec spec = session.Walls[wall];
            foreach (Piece a in LoosePieces(session, wall))
            foreach (int bId in a.Neighbors)
            {
                Piece b = session.Pieces[bId];
                if (session.GroupOfPiece(b.Id).State != GroupState.Loose)
                    continue;
                for (int dy = -30; dy <= 30; dy += 3)
                for (int dx = -50; dx <= 50; dx += 3)
                {
                    if (dx * dx + dy * dy < 15 * 15)
                        continue;
                    var shift = new Int2(dx, dy);
                    bool fits = a.Cells.Concat(b.Cells).All(c =>
                        spec.IsMural(c + shift) && session.PieceAt(wall, session.CenterMm(c + shift)) < 0);
                    if (fits)
                        return (a, b, shift);
                }
            }
            Assert.Fail("No neighbor pair with a free shift.");
            return default;
        }
    }
}
