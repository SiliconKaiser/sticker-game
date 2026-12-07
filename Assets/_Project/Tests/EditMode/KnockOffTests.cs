using NUnit.Framework;
using StickerGame.Game;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StickerGame.Tests
{
    /// <summary>
    /// Physics of a sticker knocked off its wall (StickerViews.KnockOffLaunch), in an isolated scene: a wall, the band's
    /// bottom rail, a floor and one slab like a piece's group (GroupView's body). It runs in a preview scene with its
    /// own physics, so the project's physics settings stay untouched.
    /// </summary>
    public sealed class KnockOffTests
    {
        Scene _scene;
        PhysicsScene _physics;

        [SetUp]
        public void SetUp()
        {
            _scene = EditorSceneManager.NewPreviewScene();
            _physics = _scene.GetPhysicsScene();
        }

        [TearDown]
        public void TearDown() => EditorSceneManager.ClosePreviewScene(_scene);

        [Test]
        public void KnockedOffStickersMostlyLandFaceUp()
        {
            // The wall's face is the plane z = 0 (the wall behind it, at z > 0); the room is toward −z.
            Box("Wall", new Vector3(-3f, -1f, 0f), new Vector3(3f, 4f, 1f));
            Box("Floor", new Vector3(-3f, -1f, -4f), new Vector3(3f, 0f, 1f));
            Box("Rail", new Vector3(-3f, Room.MuralBottom - Room.RailHeight, -Room.RailDepth),
                new Vector3(3f, Room.MuralBottom, 0f));

            int faceUp = 0, faceDown = 0, onEdge = 0, trials = 0;
            foreach (float size in new[] { 0.12f, 0.2f, 0.3f })
            for (float bottom = Room.MuralBottom; bottom < 2.2f; bottom += 0.15f)
            for (int seed = 0; seed < 4; seed++)
            {
                Random.InitState(1000 * trials + seed);
                trials++;
                GroupView view = Slab(size, new Vector3(0f, bottom + size / 2f, -PieceArt.Thickness));
                (Vector3 velocity, Vector3 spin) = StickerViews.KnockOffLaunch(Vector3.back);
                view.MakeDynamic(velocity, spin);
                for (int step = 0; step < 300; step++)
                    _physics.Simulate(0.02f);
                // The front faces local −z: face up when it points up.
                float up = -view.Transform.forward.y;
                if (up > 0.7f) faceUp++;
                else if (up < -0.7f) faceDown++;
                else onEdge++;
                Object.DestroyImmediate(view.Root);
            }
            Debug.Log($"[KnockOff] {trials} drops: {faceUp} face up, {faceDown} face down, {onEdge} on an edge");
            Assert.GreaterOrEqual(faceUp, trials * 3 / 4, $"{faceUp} of {trials} landed face up ({faceDown} face down)");
        }

        void Box(string name, Vector3 min, Vector3 max)
        {
            var go = new GameObject(name);
            SceneManager.MoveGameObjectToScene(go, _scene);
            var box = go.AddComponent<BoxCollider>();
            go.transform.position = (min + max) / 2f;
            box.size = max - min;
        }

        /// <summary>A square slab standing against the wall: its back on the wall, its front (local −z) toward the room.</summary>
        GroupView Slab(float size, Vector3 center)
        {
            var view = new GroupView(0);
            SceneManager.MoveGameObjectToScene(view.Root, _scene);
            var box = view.Content.gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0f, PieceArt.Thickness / 2f);
            box.size = new Vector3(size, size, PieceArt.Thickness);
            box.contactOffset = 0.003f;
            view.Transform.position = center;
            view.Body.position = center;
            Physics.SyncTransforms();
            return view;
        }
    }
}
