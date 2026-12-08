using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using StickerGame.Core;

namespace StickerGame.Tests
{
    public class WallTests
    {
        static Level ShippedRoom() =>
            Levels.MuralRoom(art => File.ReadAllBytes($"Assets/_Project/Resources/{art}-cells.bytes"));

        static Session StartShippedRoom(int[] surfaceWeights)
        {
            Level level = ShippedRoom();
            return Session.Create(new GameConfig(), level, level.Walls.Select(WallArea.BandOnly).ToArray(), 1, 2,
                surfaceWeights);
        }

        [Test]
        public void ShippedMuralRoomHasFourBandsOfValidPieces()
        {
            WallSpec[] walls = ShippedRoom().Walls;
            Assert.AreEqual(4, walls.Length);
            int pieces = 0;
            foreach (WallSpec wall in walls)
            {
                Assert.AreEqual(60, wall.Height, wall.Name); // 1.2 m of 20 mm cells
                for (int y = 0; y < wall.Height; y++)
                for (int x = 0; x < wall.Width; x++)
                    Assert.IsTrue(wall.IsMural(x, y), $"{wall.Name} cell {x},{y}");
                pieces += wall.PieceCount;
            }
            Assert.That(pieces, Is.InRange(350, 450));

            // Every piece can be reached from its section's anchors through its own section.
            Session session = StartShippedRoom(new[] { 1 });
            for (int s = 0; s < session.Sections.Count; s++)
            {
                var reached = new HashSet<int>(session.Pieces.Where(p => p.Section == s &&
                    session.GroupOfPiece(p.Id).State == GroupState.Correct).Select(p => p.Id));
                var queue = new Queue<int>(reached);
                while (queue.Count > 0)
                    foreach (int n in session.Pieces[queue.Dequeue()].Neighbors)
                        if (session.Pieces[n].Section == s && reached.Add(n))
                            queue.Enqueue(n);
                Assert.AreEqual(session.SectionPieceCount(s), reached.Count, session.Sections[s].Name);
            }
        }

        [Test]
        public void ShippedMuralRoomsPreSolvedPiecesNeverTouchAndLeaveNoBigEmptyPatch()
        {
            var worstBySeed = new List<string>();
            for (ulong seed = 1; seed <= 5; seed++)
            {
                Level level = ShippedRoom();
                Session session = Session.Create(new GameConfig(), level, level.Walls.Select(WallArea.BandOnly).ToArray(),
                    seed, 2, new[] { 1 });
                List<Piece> solved = session.Pieces.Where(p => session.GroupOfPiece(p.Id).State == GroupState.Correct).ToList();
                foreach (Piece piece in solved)
                    Assert.IsFalse(piece.Neighbors.Any(n => session.GroupOfPiece(n).State == GroupState.Correct),
                        $"seed {seed}: pre-solved piece {piece.Id} touches another");

                // Every piece's centroid is within 90 cm (along the strip and up) of a pre-solved piece's: about 20
                // anchors that can't be edge pieces or touch, plus the corners, reach about 82 cm (the old per-section
                // spreading left gaps of 105 cm).
                Int2 At(Piece p) => new Int2(level.StripStart(p.HomeWall) + p.Centroid.X, p.Centroid.Y);
                long worst = session.Pieces.Max(p => solved.Min(s => At(p).DistanceSquared(At(s))));
                worstBySeed.Add($"{Math.Sqrt(worst) * 20:F0}");
            }
            Assert.That(worstBySeed.Select(double.Parse).Max(), Is.LessThan(900), "worst gaps (mm): " + string.Join(", ", worstBySeed));
        }

        [Test]
        public void ShippedMuralRoomStartsAGame()
        {
            Session session = StartShippedRoom(new[] { 5, 1 });
            Assert.AreEqual(session.Walls.Sum(w => w.PieceCount), session.Pieces.Count);
            Assert.IsFalse(session.IsComplete);
            for (int s = 0; s < session.Sections.Count; s++)
                Assert.That(session.SectionPieceCount(s), Is.InRange(20, 70), session.Sections[s].Name);
        }

        [Test]
        public void CellGridIsReadBottomRowFirst()
        {
            // 3 × 2 cells: bottom row 0 0 1, top row none 1 1.
            WallSpec wall = WallSpec.FromCells("Tiny", "none",
                CellBytes(3, 2, 2, 0, 0, 1, 0xFFFF, 1, 1));
            Assert.AreEqual(0, wall.OwnerAt(0, 0));
            Assert.AreEqual(1, wall.OwnerAt(2, 0));
            Assert.AreEqual(-1, wall.OwnerAt(0, 1));
            Assert.IsFalse(wall.IsMural(0, 1));
            Assert.AreEqual(1, wall.OwnerAt(1, 1));
        }

        [Test]
        public void BrokenCellGridsAreRejected()
        {
            // A piece in two parts.
            Assert.Throws<ArgumentException>(() => WallSpec.FromCells("Split", "none",
                CellBytes(3, 1, 2, 0, 1, 0)));
            // A piece without cells.
            Assert.Throws<ArgumentException>(() => WallSpec.FromCells("Missing", "none",
                CellBytes(2, 1, 3, 0, 1)));
            // An owner beyond the piece count.
            Assert.Throws<ArgumentException>(() => WallSpec.FromCells("Range", "none",
                CellBytes(2, 1, 1, 0, 1)));
            // Too few cells for the size.
            Assert.Throws<ArgumentException>(() => WallSpec.FromCells("Short", "none",
                CellBytes(2, 2, 1, 0, 0)));
            // Not a cell grid.
            Assert.Throws<ArgumentException>(() => WallSpec.FromCells("Garbage", "none",
                new byte[20]));
        }

        static byte[] CellBytes(int width, int height, int pieces, params int[] owners)
        {
            var bytes = new List<byte> { (byte)'S', (byte)'T', (byte)'K', (byte)'P' };
            foreach (int value in new[] { width, height, pieces })
                bytes.AddRange(BitConverter.GetBytes(value));
            foreach (int owner in owners)
            {
                bytes.Add((byte)(owner & 0xFF));
                bytes.Add((byte)(owner >> 8));
            }
            return bytes.ToArray();
        }
    }

    public class SessionTests
    {
        [Test]
        public void AnchorsAreInnerPiecesAndStartCorrect()
        {
            Session session = TestLevels.Room(new GameConfig { PreSolveWallCorners = false });
            var anchors = session.Groups.Where(g => g.State == GroupState.Correct).ToList();
            // About 5% of all pieces, more only if a section would otherwise have none.
            Assert.That(anchors.Count, Is.InRange((session.Pieces.Count * 50 + 500) / 1000, (session.Pieces.Count * 50 + 500) / 1000 + session.Sections.Count));
            foreach (Group anchor in anchors)
            {
                Assert.AreEqual(1, anchor.Pieces.Count);
                Assert.IsFalse(session.Pieces[anchor.Pieces[0]].IsEdge);
            }
            for (int s = 0; s < session.Sections.Count; s++)
                Assert.That(session.CorrectCount(s), Is.GreaterThan(0), session.Sections[s].Name);
        }

        [Test]
        public void PreSolvedPiecesNeverTouch()
        {
            for (ulong seed = 1; seed <= 20; seed++)
            {
                Session session = TestLevels.Room(levelSeed: seed);
                foreach (Piece piece in session.Pieces.Where(p => session.GroupOfPiece(p.Id).State == GroupState.Correct))
                    Assert.IsFalse(piece.Neighbors.Any(n => session.GroupOfPiece(n).State == GroupState.Correct),
                        $"seed {seed}: pre-solved piece {piece.Id} touches another");
            }
        }

        [Test]
        public void EachWallsCornersStartCorrectBesidesTheAnchors()
        {
            Session session = TestLevels.Room();
            var corners = new HashSet<int>();
            for (int w = 0; w < session.Walls.Count; w++)
            {
                WallSpec wall = session.Walls[w];
                foreach ((int x, int y) in new[] { (0, 0), (wall.Width - 1, 0), (0, wall.Height - 1), (wall.Width - 1, wall.Height - 1) })
                    corners.Add(session.Pieces.First(p => p.HomeWall == w && p.IndexInWall == wall.OwnerAt(x, y)).Id);
            }
            Assert.AreEqual(8, corners.Count, "two walls, four corner pieces each");
            foreach (int id in corners)
            {
                Assert.AreEqual(GroupState.Correct, session.GroupOfPiece(id).State);
                Assert.IsTrue(session.Pieces[id].IsEdge);
            }

            // The anchors come on top: about 5% of all pieces, all inner pieces.
            var correct = session.Pieces.Where(p => session.GroupOfPiece(p.Id).State == GroupState.Correct).ToList();
            int expected = (session.Pieces.Count * 50 + 500) / 1000;
            Assert.That(correct.Count(p => !corners.Contains(p.Id)), Is.InRange(expected, expected + session.Sections.Count));
            Assert.IsTrue(correct.All(p => corners.Contains(p.Id) || !p.IsEdge));
            for (int s = 0; s < session.Sections.Count; s++)
                Assert.AreEqual(correct.Count(p => p.Section == s), session.CorrectCount(s));

            // A piece next to a corner snaps into its own spot (it touches the finished part).
            int cornerId = corners.First();
            Piece neighbor = session.Pieces[session.Pieces[cornerId].Neighbors
                .First(n => session.GroupOfPiece(n).State == GroupState.Loose)];
            TestLevels.Hold(session, neighbor, rotation: 0);
            Assert.AreEqual(PlacementKind.Correct,
                session.PreviewPlacement(neighbor.HomeWall, session.CenterMm(neighbor.Centroid), 1000).Kind);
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
                Assert.IsTrue(session.PickUp(loose[i].Id, 0));
            Assert.IsFalse(session.PickUp(loose[5].Id, 0));
            Assert.AreEqual(0, session.SelectedSlot);
            session.Cycle(-1);
            Assert.AreEqual(4, session.SelectedSlot);
            session.Cycle(1);
            Assert.AreEqual(0, session.SelectedSlot);
            session.SelectSlot(2);
            Assert.AreEqual(loose[2].Id, session.SelectedGroup);
            Assert.AreEqual(loose[2].Id, session.Release());
            Assert.AreEqual(GroupState.Loose, loose[2].State);
            Assert.AreEqual(4, session.Hand.Count);
        }

        [Test]
        public void ANewPieceGoesJustBeforeTheSelectedOne()
        {
            Session session = TestLevels.Room();
            var loose = session.Groups.Where(g => g.State == GroupState.Loose).Take(4).Select(g => g.Id).ToList();
            session.PickUp(loose[0], 0);
            session.PickUp(loose[1], 0);
            session.PickUp(loose[2], 0);
            CollectionAssert.AreEqual(new[] { loose[2], loose[1], loose[0] }, session.Hand);
            Assert.AreEqual(loose[2], session.SelectedGroup);
            session.SelectSlot(2); // the oldest
            session.PickUp(loose[3], 0);
            CollectionAssert.AreEqual(new[] { loose[2], loose[1], loose[3], loose[0] }, session.Hand);
            Assert.AreEqual(loose[3], session.SelectedGroup); // and the one selected before comes right after it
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
        public void PickingUpTurnsItTheWayThePlayerSeesIt()
        {
            Session session = TestLevels.Room();
            var loose = TestLevels.LoosePieces(session, 0).Select(p => session.GroupOfPiece(p.Id)).Take(2).ToList();
            int seen = (loose[0].Rotation + 3) % 4;
            Assert.IsTrue(session.PickUp(loose[0].Id, seen));
            Assert.AreEqual(GroupState.Held, loose[0].State);
            Assert.AreEqual(seen, loose[0].Rotation);
            Assert.Throws<ArgumentOutOfRangeException>(() => session.PickUp(loose[1].Id, 4));
        }

        [Test]
        public void MisplacedStickersCanGoOnFreeWallAboveAndBelowTheBand()
        {
            Session session = TestLevels.Room();
            WallArea area = session.Areas[0];
            Piece piece = TestLevels.LoosePieces(session, 1).Concat(TestLevels.LoosePieces(session, 0))
                .First(p => p.FrameCells.Length == 0 && p.Max.Y - p.Min.Y < 10 && p.Max.X - p.Min.X < 12);
            TestLevels.Hold(session, piece, rotation: 0);
            // The aim that puts the piece's left column at x and its bottom row at y.
            Int2 AimAt(int x, int y) => session.CenterMm(piece.Centroid + new Int2(x - piece.Min.X, y - piece.Min.Y));

            Int2 above = AimAt(25, area.Height);
            Assert.AreEqual(PlacementKind.Misplaced, session.PreviewPlacement(0, above, 1000).Kind, "just above the band");
            Assert.AreEqual(PlacementKind.Misplaced, session.PreviewPlacement(0, AimAt(25, -area.Below), 1000).Kind,
                "at the bottom of the free wall");
            Assert.AreEqual(PlacementKind.Invalid, session.PreviewPlacement(0, AimAt(2, -area.Below), 1000).Kind,
                "on the furniture under the band");

            Assert.IsTrue(session.Place(0, above, 1000));
            Group group = session.GroupOfPiece(piece.Id);
            Assert.AreEqual(GroupState.Misplaced, group.State);
            Int2 cellMm = session.PosedCenter(piece.Cells[0], 0, group.Offset);
            Assert.AreEqual(piece.Id, session.PieceAt(0, cellMm));
            Assert.IsTrue(session.Peel(group.Id));
            Assert.AreEqual(-1, session.PieceAt(0, cellMm));
        }

        [Test]
        public void AnEdgePiecesFrameCountsForOverlaps()
        {
            Session session = TestLevels.Room();
            WallArea area = session.Areas[0];
            int frameRows = (session.Config.FrameMm + session.Config.CellMm - 1) / session.Config.CellMm;
            // A piece along the band's bottom edge (its frame below it), and a small one off the edges.
            Piece edge = TestLevels.LoosePieces(session, 1).First(p => p.FrameCells.Length > 0 && p.FrameCells.All(c => c.Y < 0) &&
                                                                        p.Max.Y - p.Min.Y < 10);
            Assert.That(edge.FrameCells.Length, Is.EqualTo(frameRows * edge.Cells.Count(c => c.Y == 0)));
            Piece other = TestLevels.LoosePieces(session, 1).First(p => p.FrameCells.Length == 0 && p.Max.Y - p.Min.Y < 10);

            // The edge piece above the band, its frame's rows between it and the band.
            int bottom = area.Height + frameRows + 1;
            TestLevels.Hold(session, edge, rotation: 0);
            Assert.IsTrue(session.Place(0, session.CenterMm(edge.Centroid + new Int2(20 - edge.Min.X, bottom - edge.Min.Y)), 1000));
            Group stuck = session.GroupOfPiece(edge.Id);
            Int2 frameCell = edge.FrameCells.First(c => c.Y == -1);
            Int2 frameMm = session.PosedCenter(frameCell, 0, stuck.Offset);
            Assert.AreEqual(edge.Id, session.PieceAt(0, frameMm), "the frame's wall is the edge piece's");

            // The other piece with its top cell on the frame: in the way. Below the frame's rows: free.
            Int2 top = other.Cells.OrderByDescending(c => c.Y).First();
            TestLevels.Hold(session, other, rotation: 0);
            Int2 Aim(Int2 topMm) => topMm - session.CenterMm(top) + session.CenterMm(other.Centroid);
            Assert.AreEqual(PlacementKind.Invalid, session.PreviewPlacement(0, Aim(frameMm), 1000).Kind, "on the frame");
            Int2 under = session.PosedCenter(frameCell - new Int2(0, frameRows), 0, stuck.Offset);
            Assert.AreEqual(PlacementKind.Misplaced, session.PreviewPlacement(0, Aim(under), 1000).Kind, "just under the frame");
        }

        [Test]
        public void AimingPastTheAreasEdgePinsTheStickerToIt()
        {
            Session session = TestLevels.Room();
            WallArea area = session.Areas[0];
            Piece piece = TestLevels.LoosePieces(session, 1).Concat(TestLevels.LoosePieces(session, 0))
                .First(p => p.FrameCells.Length == 0 && p.Max.Y - p.Min.Y < 10 && p.Max.X - p.Min.X < 12);
            int tall = piece.Max.Y - piece.Min.Y, wide = piece.Max.X - piece.Min.X;
            TestLevels.Hold(session, piece, rotation: 0);
            Int2 AimAt(int x, int y) => session.CenterMm(piece.Centroid + new Int2(x - piece.Min.X, y - piece.Min.Y));
            void AssertPinned(Int2 aim, Int2 pinned, string where)
            {
                PlacementPreview past = session.PreviewPlacement(0, aim, 1000);
                Assert.AreEqual(PlacementKind.Misplaced, past.Kind, where);
                Assert.AreEqual(session.PreviewPlacement(0, pinned, 1000).Offset, past.Offset, where);
            }

            int top = area.Height + area.Above - 1 - tall;
            AssertPinned(AimAt(25, top + 1), AimAt(25, top), "a cell past the top");
            AssertPinned(AimAt(25, top + 40) + new Int2(7, 3), AimAt(25, top) + new Int2(7, 0), "far past the top");
            AssertPinned(AimAt(25, -area.Below - 9), AimAt(25, -area.Below), "past the bottom");
            // (Clear of the frame the pre-solved corner pieces carry above the band.)
            int clear = area.Height + 6;
            AssertPinned(AimAt(-30, clear), AimAt(0, clear), "past the left end");
            AssertPinned(AimAt(area.Width + 5, clear), AimAt(area.Width - 1 - wide, clear), "past the right end");
            // Only the outer edge pins: past the bottom-left corner is the furniture, which still blocks.
            Assert.AreEqual(PlacementKind.Invalid, session.PreviewPlacement(0, AimAt(-30, -area.Below - 9), 1000).Kind);

            Assert.IsTrue(session.Place(0, AimAt(25, top + 40), 1000));
            Group group = session.GroupOfPiece(piece.Id);
            Assert.AreEqual(area.Height + area.Above - 1,
                piece.Cells.Max(c => (session.PosedCenter(c, 0, group.Offset).Y - 10) / 20), "its top row is the area's");
        }

        [Test]
        public void AimingPastTheWallsEndStillFindsAPieceSpotAtTheEnd()
        {
            Session session = TestLevels.Room();
            // A loose piece at wall A's left end whose own spot counts.
            Piece piece = TestLevels.LoosePieces(session, 0).First(p => p.Min.X == 0 && TestLevels.Connected(session, p));
            TestLevels.Hold(session, piece, rotation: 0);
            Int2 beyond = session.CenterMm(piece.Centroid) - new Int2(300, 0);
            Assert.AreEqual(PlacementKind.Correct, session.PreviewPlacement(0, beyond, 1000).Kind);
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
        public void OwnSpotOnlyCountsNextToTheFinishedPart()
        {
            Session session = TestLevels.Room();
            // A loose piece that touches no correct piece, but has a neighbor that does.
            Piece lonely = TestLevels.LoosePieces(session, 0).First(p => !TestLevels.Connected(session, p) &&
                p.Neighbors.Any(n => session.GroupOfPiece(n).State == GroupState.Loose &&
                                     TestLevels.Connected(session, session.Pieces[n])));
            Piece bridge = session.Pieces[lonely.Neighbors.First(n => session.GroupOfPiece(n).State == GroupState.Loose &&
                                                                      TestLevels.Connected(session, session.Pieces[n]))];

            TestLevels.Hold(session, lonely, rotation: 0);
            PlacementPreview guess = session.PreviewPlacement(0, session.CenterMm(lonely.Centroid), 1000);
            Assert.AreEqual(PlacementKind.Misplaced, guess.Kind, "no snap, and no hint that this is its spot");
            session.Release();

            TestLevels.Hold(session, bridge, rotation: 0);
            Assert.IsTrue(session.Place(0, session.CenterMm(bridge.Centroid), 1000));
            TestLevels.Hold(session, lonely, rotation: 0);
            Assert.AreEqual(PlacementKind.Correct, session.PreviewPlacement(0, session.CenterMm(lonely.Centroid), 1000).Kind);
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
        public void PlacingIntoItsSpotKnocksOffMisplacedStickersInTheWay()
        {
            Session session = TestLevels.Room();
            Piece blocker = session.Pieces.First(p => p.HomeWall == 1 &&
                                                     session.GroupOfPiece(p.Id).State == GroupState.Loose);
            TestLevels.Hold(session, blocker, rotation: 0);
            // A spot on wall A where the blocker fits (clear of anchors and the window).
            Piece target = TestLevels.LoosePieces(session, 0).First(p => !p.IsEdge && TestLevels.Connected(session, p) &&
                session.PreviewPlacement(0, session.CenterMm(p.Centroid), 1000).Kind == PlacementKind.Misplaced);
            Assert.IsTrue(session.Place(0, session.CenterMm(target.Centroid), 1000));
            Assert.AreEqual(GroupState.Misplaced, session.GroupOfPiece(blocker.Id).State);

            TestLevels.Hold(session, target, rotation: 0);
            PlacementPreview blocked = session.PreviewPlacement(0, session.CenterMm(target.Centroid), 1000);
            Assert.AreEqual(PlacementKind.Blocked, blocked.Kind);
            Assert.AreEqual(PlacementKind.Correct, blocked.BlockedSnap, "it says it's the piece's own spot");
            int blockerGroup = session.GroupOfPiece(blocker.Id).Id;
            CollectionAssert.AreEqual(new[] { blockerGroup }, blocked.Blockers, "it says what's in the way");
            Assert.IsTrue(blocked.Clearable, "only a misplaced sticker is in the way");
            Assert.IsTrue(blocked.CanPlace);
            session.DrainEvents();

            Assert.IsTrue(session.Place(0, session.CenterMm(target.Centroid), 1000));
            Assert.AreEqual(GroupState.Correct, session.GroupOfPiece(target.Id).State);
            Assert.AreEqual(GroupState.Loose, session.GetGroup(blockerGroup).State, "the blocker fell off");
            Assert.AreEqual(-1, session.GetGroup(blockerGroup).Wall);
            Assert.IsFalse(blocker.Cells.Any(c => session.PieceAt(0, session.CenterMm(c)) == blocker.Id), "it no longer covers the wall");
            List<GameEvent> events = session.DrainEvents();
            Assert.AreEqual(GameEventKind.KnockedOff, events[0].Kind, "knocked off first, then placed");
            Assert.AreEqual(blockerGroup, events[0].Group);
            Assert.AreEqual(0, events[0].Wall);
            Assert.AreEqual(GameEventKind.PlacedCorrect, events[1].Kind);

            // It can be picked up again like any loose piece.
            Assert.IsTrue(session.PickUp(blockerGroup, 0));
        }

        [Test]
        public void ACorrectlyPlacedPieceInTheWayBlocksAndNothingIsKnockedOff()
        {
            Session session = TestLevels.Room();
            const int wall = 0;
            WallSpec spec = session.Walls[wall];
            // A misplaced piece a, and its neighbor b's join spot next to it overlapping a correctly placed piece.
            foreach (Piece a in TestLevels.LoosePieces(session, wall))
            foreach (int bId in a.Neighbors)
            {
                Piece b = session.Pieces[bId];
                if (session.GroupOfPiece(b.Id).State != GroupState.Loose)
                    continue;
                for (int dy = -12; dy <= 12; dy += 2)
                for (int dx = -12; dx <= 12; dx += 2)
                {
                    if (dx * dx + dy * dy < 8 * 8) // beyond snapping to their own spots
                        continue;
                    var shift = new Int2(dx, dy);
                    bool aFits = a.Cells.All(c => spec.IsMural(c + shift) && session.PieceAt(wall, session.CenterMm(c + shift)) < 0);
                    bool bOverCorrect = b.Cells.All(c => spec.IsMural(c + shift)) && b.Cells.Any(c =>
                    {
                        int under = session.PieceAt(wall, session.CenterMm(c + shift));
                        return under >= 0 && session.GroupOfPiece(under).State == GroupState.Correct;
                    });
                    if (!aFits || !bOverCorrect)
                        continue;

                    TestLevels.Hold(session, a, rotation: 0);
                    Int2 aimA = session.CenterMm(a.Centroid + shift);
                    if (session.PreviewPlacement(wall, aimA, 1000).Kind != PlacementKind.Misplaced)
                    {
                        session.Release();
                        continue;
                    }
                    Assert.IsTrue(session.Place(wall, aimA, 1000));
                    TestLevels.Hold(session, b, rotation: 0);
                    PlacementPreview preview = session.PreviewPlacement(wall, session.CenterMm(b.Centroid + shift), 1000);
                    if (preview.Kind == PlacementKind.Blocked && preview.BlockedSnap == PlacementKind.Join)
                    {
                        Assert.That(preview.Blockers, Has.Some.Matches<int>(id => session.GetGroup(id).State == GroupState.Correct));
                        Assert.IsFalse(preview.Clearable, "a correctly placed piece never moves");
                        Assert.IsFalse(preview.CanPlace);
                        session.DrainEvents();
                        Assert.IsFalse(session.Place(wall, session.CenterMm(b.Centroid + shift), 1000));
                        Assert.IsEmpty(session.DrainEvents(), "nothing happened");
                        Assert.IsTrue(preview.Blockers.All(id => session.GetGroup(id).IsOnWall), "nothing was knocked off");
                        return;
                    }
                    session.Release();
                    Assert.IsTrue(session.Peel(session.GroupOfPiece(a.Id).Id));
                    session.Release();
                }
            }
            Assert.Fail("No join spot over a correctly placed piece.");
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
            (Piece a, Piece b, Int2 shift) = TestLevels.NeighborPairWithFreeShift(session, 0,
                (x, y) => TestLevels.Connected(session, x) || TestLevels.Connected(session, y));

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
        public void AJoinSpotThatIsInTheWayStillShowsAndSaysWhatBlocksIt()
        {
            Session session = TestLevels.Room();
            (Piece a, Piece b, Int2 shift) = TestLevels.NeighborPairWithFreeShift(session, 0);
            TestLevels.Hold(session, a, rotation: 0);
            Assert.IsTrue(session.Place(0, session.CenterMm(a.Centroid + shift), 1000));
            Group pair = session.GroupOfPiece(a.Id);

            // Another sticker, turned so it can't join them, stuck over part of b's spot next to a.
            bool Covered() => b.Cells.Any(c => session.PieceAt(0, session.CenterMm(c + shift)) >= 0);
            Group blocker = null;
            foreach (Piece c in TestLevels.LoosePieces(session, 1).Take(40))
            {
                TestLevels.Hold(session, c, rotation: 1);
                foreach (Int2 cell in b.Cells)
                    if (session.Place(0, session.CenterMm(cell + shift), 1000))
                    {
                        if (Covered())
                        {
                            blocker = session.GroupOfPiece(c.Id);
                            break;
                        }
                        Assert.IsTrue(session.Peel(session.GroupOfPiece(c.Id).Id));
                    }
                if (blocker != null)
                    break;
                session.Release();
            }
            Assert.IsNotNull(blocker, "no sticker fits over b's spot");

            TestLevels.Hold(session, b, rotation: 0);
            Int2 aim = session.CenterMm(b.Centroid + shift) + new Int2(15, -10);
            PlacementPreview preview = session.PreviewPlacement(0, aim, 1000);
            Assert.AreEqual(PlacementKind.Blocked, preview.Kind, "the spot shows even though it's taken");
            Assert.AreEqual(pair.Offset, preview.Offset, "the ghost snaps to the spot next to a");
            CollectionAssert.AreEqual(new[] { blocker.Id }, preview.Blockers);
            Assert.AreEqual(PlacementKind.Join, preview.BlockedSnap);
            CollectionAssert.AreEqual(new[] { pair.Id }, preview.JoinGroups, "it says which group it would join");
            Assert.IsTrue(preview.Clearable);

            // Placing knocks the blocker off and joins.
            Assert.IsTrue(session.Place(0, aim, 1000));
            Assert.AreEqual(GroupState.Loose, blocker.State);
            Assert.AreSame(session.GroupOfPiece(a.Id), session.GroupOfPiece(b.Id), "a and b joined");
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
            for (int s = 0; s < session.Sections.Count; s++)
            {
                Assert.IsFalse(session.IsSectionComplete(s));
                TestLevels.PlaceCorrectly(session, p => p.Section == s);
                Assert.IsTrue(session.IsSectionComplete(s));
                List<GameEvent> events = session.DrainEvents();
                CollectionAssert.AreEqual(new[] { s }, events.Where(e => e.Kind == GameEventKind.SectionCompleted).Select(e => e.Section));
                Assert.AreEqual(s == session.Sections.Count - 1, events.Any(e => e.Kind == GameEventKind.AllCompleted));
            }
            Assert.IsTrue(session.IsComplete);
        }

        [Test]
        public void PiecesBelongToTheSectionTheirCentroidIsIn()
        {
            Session session = TestLevels.Room();
            int[] stripStart = { 0, session.Walls[0].Width };
            foreach (Piece piece in session.Pieces)
            {
                int column = stripStart[piece.HomeWall] + piece.Centroid.X;
                int expected = session.Sections.Count - 1;
                while (session.Sections[expected].Start > column)
                    expected--;
                Assert.AreEqual(expected, piece.Section, $"piece {piece.Id}");
            }
            // "Centre right" runs around the corner.
            Assert.That(session.Pieces.Where(p => p.Section == 2).Select(p => p.HomeWall).Distinct().Count(), Is.EqualTo(2));
        }

        [Test]
        public void AGroupSpanningTwoSectionsCompletesBoth()
        {
            Session session = TestLevels.Room();
            WallSpec parking = session.Walls[1];
            int firstOnB = session.Pieces.First(p => p.HomeWall == 1).Id;
            // Loose neighbors on wall A, one in "Left" and one in "Centre left", and a shift that parks them on wall B
            // over "Right" (whose spots stay free).
            Piece a = null, b = null;
            Int2 shift = default;
            // (Off the band's edges: a frame would reach past wall B's band.)
            foreach (Piece first in TestLevels.LoosePieces(session, 0).Where(p => p.Section == 0 && p.FrameCells.Length == 0))
            foreach (int id in first.Neighbors)
            {
                Piece second = session.Pieces[id];
                if (a != null || second.Section != 1 || second.FrameCells.Length > 0 || session.GroupOfPiece(id).State != GroupState.Loose)
                    continue;
                for (int dy = -10; dy <= 10 && a == null; dy++)
                for (int dx = 0; dx <= 49 && a == null; dx++)
                {
                    var s = new Int2(dx, dy);
                    if (first.Cells.Concat(second.Cells).All(c =>
                            parking.IsMural(c + s) &&
                            session.Pieces[firstOnB + parking.OwnerAt(c.X + s.X, c.Y + s.Y)].Section == 3 &&
                            session.PieceAt(1, session.CenterMm(c + s)) < 0))
                        (a, b, shift) = (first, second, s);
                }
            }
            Assert.IsNotNull(a, "no neighbor pair across the section border with a free shift");

            TestLevels.Hold(session, a, rotation: 0);
            Assert.IsTrue(session.Place(1, session.CenterMm(a.Centroid + shift), 1000));
            TestLevels.Hold(session, b, rotation: 0);
            Assert.AreEqual(PlacementKind.Join, session.PreviewPlacement(1, session.CenterMm(b.Centroid + shift), 1000).Kind);
            Assert.IsTrue(session.Place(1, session.CenterMm(b.Centroid + shift), 1000));
            Group pair = session.GroupOfPiece(a.Id);

            // Everything else in both sections goes in first.
            TestLevels.PlaceCorrectly(session, p => p.Section <= 1 && p.Id != a.Id && p.Id != b.Id);
            Assert.IsFalse(session.IsSectionComplete(0));
            Assert.IsFalse(session.IsSectionComplete(1));
            session.DrainEvents();

            Assert.IsTrue(session.Peel(pair.Id));
            Assert.IsTrue(session.Place(0, session.CenterMm(pair.Centroid), 1000));
            CollectionAssert.AreEqual(new[] { 0, 1 }, session.DrainEvents()
                .Where(e => e.Kind == GameEventKind.SectionCompleted).Select(e => e.Section));
        }
    }

    static class TestLevels
    {
        /// <summary>
        /// A small two-wall room cut into Voronoi pieces about 200 mm across; wall A has a window hole and free wall
        /// above and below its band. Four sections:
        /// "Left" and "Centre left" on wall A, "Centre right" around the corner, "Right" on wall B.
        /// </summary>
        public static Session Room(GameConfig config = null, ulong levelSeed = 1234)
        {
            var level = new Level(
                new[]
                {
                    VoronoiWall("A", 60, 40, 10, 1, hole: (45, 14, 10, 12)),
                    VoronoiWall("B", 50, 40, 10, 2)
                },
                new[]
                {
                    new Section("Left", 0),
                    new Section("Centre left", 25),
                    new Section("Centre right", 45),
                    new Section("Right", 80)
                });
            var areas = new[]
            {
                // Free wall 20 rows below and above wall A's band, but for furniture under its left end.
                new WallArea(level.Walls[0], 20, 20, (x, y) => !(x < 20 && y < -5)),
                WallArea.BandOnly(level.Walls[1])
            };
            return Session.Create(config ?? new GameConfig(), level, areas, levelSeed, 99, new[] { 3, 1 });
        }

        /// <summary>
        /// Cells go to the nearest of jittered grid seeds (ties: the lower seed); each connected part becomes a piece.
        /// Cells in the hole aren't mural.
        /// </summary>
        public static WallSpec VoronoiWall(string name, int width, int height, int side,
            ulong seed, (int X, int Y, int Width, int Height)? hole = null)
        {
            var rng = new Pcg32(seed, 3);
            var seeds = new List<Int2>();
            for (int gy = 0; gy * side < height; gy++)
            for (int gx = 0; gx * side < width; gx++)
                seeds.Add(new Int2(Math.Min(width - 1, gx * side + rng.Range(0, side)),
                    Math.Min(height - 1, gy * side + rng.Range(0, side))));

            bool InHole(int x, int y) => hole.HasValue && x >= hole.Value.X && x < hole.Value.X + hole.Value.Width &&
                                         y >= hole.Value.Y && y < hole.Value.Y + hole.Value.Height;
            var nearest = new int[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                nearest[y * width + x] = InHole(x, y)
                    ? -1
                    : Enumerable.Range(0, seeds.Count).OrderBy(i => seeds[i].DistanceSquared(new Int2(x, y))).First();

            var owner = Enumerable.Repeat(-1, width * height).ToArray();
            int pieces = 0;
            for (int start = 0; start < owner.Length; start++)
            {
                if (nearest[start] < 0 || owner[start] >= 0)
                    continue;
                var queue = new Queue<int>(new[] { start });
                owner[start] = pieces;
                while (queue.Count > 0)
                {
                    int i = queue.Dequeue();
                    foreach (Int2 n in Int2.Neighbors4(new Int2(i % width, i / width)))
                    {
                        int j = n.Y * width + n.X;
                        if (n.X < 0 || n.Y < 0 || n.X >= width || n.Y >= height || owner[j] >= 0 ||
                            nearest[j] != nearest[start])
                            continue;
                        owner[j] = pieces;
                        queue.Enqueue(j);
                    }
                }
                pieces++;
            }
            return new WallSpec(name, "none", width, height, owner, pieces);
        }

        public static IEnumerable<Piece> LoosePieces(Session session, int wall) =>
            session.Pieces.Where(p => p.HomeWall == wall && session.GroupOfPiece(p.Id).State == GroupState.Loose);

        /// <summary>A loose piece next to a correctly placed one, so its own spot counts.</summary>
        public static Piece LoosePiece(Session session, int wall, bool inner = false) =>
            LoosePieces(session, wall).First(p => (!inner || !p.IsEdge) && Connected(session, p));

        public static bool Connected(Session session, Piece piece) => session.TouchesCorrect(session.GroupOfPiece(piece.Id));

        /// <summary>Puts the chosen pieces in their own spots, always one that touches the finished part next.</summary>
        public static void PlaceCorrectly(Session session, Func<Piece, bool> which)
        {
            while (true)
            {
                List<Piece> left = session.Pieces.Where(p => which(p) && session.GroupOfPiece(p.Id).State != GroupState.Correct).ToList();
                if (left.Count == 0)
                    return;
                Piece next = left.FirstOrDefault(p => Connected(session, p));
                Assert.IsNotNull(next, $"pieces {string.Join(",", left.Select(p => p.Id))} can't be reached from correct ones");
                Hold(session, next, rotation: 0);
                Assert.IsTrue(session.Place(next.HomeWall, session.CenterMm(next.Centroid), 1000), $"piece {next.Id}");
            }
        }

        public static Group Hold(Session session, Piece piece, int? rotation = null)
        {
            Group group = session.GroupOfPiece(piece.Id);
            Assert.IsTrue(session.PickUp(group.Id, rotation ?? group.Rotation), $"pick up piece {piece.Id}");
            return group;
        }

        /// <summary>An aim (wall mm, off the cell centres) where the held piece sticks misplaced, right at the aim.</summary>
        public static Int2 FreeAim(Session session, int wall, Piece held, int rotation)
        {
            WallSpec spec = session.Walls[wall];
            for (int y = 0; y < spec.Height; y++)
            for (int x = 0; x < spec.Width; x++)
            {
                Int2 aim = session.CenterMm(new Int2(x, y)) + new Int2(7, -3);
                PlacementPreview preview = session.PreviewPlacement(wall, aim, 1000);
                // Not pinned to the area's edge: the piece goes exactly where aimed.
                if (preview.Kind == PlacementKind.Misplaced &&
                    session.PosedCenter(held.Centroid, rotation, preview.Offset) == aim)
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
        public static (Piece, Piece, Int2) NeighborPairWithFreeShift(Session session, int wall,
            Func<Piece, Piece, bool> accept = null)
        {
            WallSpec spec = session.Walls[wall];
            foreach (Piece a in LoosePieces(session, wall))
            foreach (int bId in a.Neighbors)
            {
                Piece b = session.Pieces[bId];
                if (session.GroupOfPiece(b.Id).State != GroupState.Loose || (accept != null && !accept(a, b)))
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
