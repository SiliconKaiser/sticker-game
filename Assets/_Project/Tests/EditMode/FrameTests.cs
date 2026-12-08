using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StickerGame.Core;
using StickerGame.Game;
using UnityEngine;

namespace StickerGame.Tests
{
    public class FrameTests
    {
        [Test]
        public void EdgePiecesRunsOfFrameCoverBothBandEdgesOfEveryWallExactlyOnce()
        {
            Level level = Levels.MuralRoom(art => File.ReadAllBytes($"Assets/_Project/Resources/{art}-cells.bytes"));
            const float cell = 1f; // in cells
            foreach (WallSpec wall in level.Walls)
            {
                Vector2[][] outlines = MuralArt.LoadOutlines(wall).Outlines;
                foreach (bool top in new[] { false, true })
                {
                    var runs = new List<FrameArt.Run>();
                    foreach (Vector2[] outline in outlines)
                        foreach (FrameArt.Run run in FrameArt.Runs(outline, wall.Width, wall.Height, cell, true, true))
                            if (run.Top == top)
                                runs.Add(run);
                    runs.Sort((a, b) => a.X0.CompareTo(b.X0));
                    string edge = $"{wall.Name}'s {(top ? "top" : "bottom")} edge";
                    Assert.That(runs.Count, Is.GreaterThan(5), edge);
                    Assert.That(runs[0].X0, Is.EqualTo(0f).Within(1e-4f), edge);
                    Assert.That(runs[runs.Count - 1].X1, Is.EqualTo(wall.Width).Within(1e-4f), edge);
                    for (int i = 1; i < runs.Count; i++)
                        Assert.That(runs[i].X0, Is.EqualTo(runs[i - 1].X1).Within(1e-4f), $"{edge}: a gap or overlap at {runs[i].X0}");
                    // The cutter (semantic.py --min-edge-cm 10) leaves no stub of frame: 4 cells (8 cm) at least.
                    foreach (FrameArt.Run run in runs)
                        Assert.That(run.X1 - run.X0, Is.GreaterThanOrEqualTo(4f), $"{edge}: a {run.X1 - run.X0:F1}-cell run of frame at {run.X0:F1}");
                    for (int i = 0; i < runs.Count; i++)
                    {
                        Assert.That(runs[i].MitreStart, Is.EqualTo(i == 0), edge);
                        Assert.That(runs[i].MitreEnd, Is.EqualTo(i == runs.Count - 1), edge);
                    }
                }
            }
        }
    }
}
