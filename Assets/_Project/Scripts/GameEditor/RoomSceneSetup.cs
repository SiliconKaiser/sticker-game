using System.Linq;
using StickerGame.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace StickerGame.GameEditor
{
    /// <summary>
    /// Creates Assets/Scenes/Room.unity (one "Game" object; everything else is built at runtime) and makes it the first
    /// scene in the build. Run from Tools → Sticker Game, or in batch mode with
    /// -executeMethod StickerGame.GameEditor.RoomSceneSetup.CreateRoomScene.
    /// </summary>
    public static class RoomSceneSetup
    {
        const string ScenePath = "Assets/Scenes/Room.unity";

        [MenuItem("Tools/Sticker Game/Create Room Scene")]
        public static void CreateRoomScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Game").AddComponent<GameController>();
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new System.InvalidOperationException($"Could not save {ScenePath}.");

            var scenes = EditorBuildSettings.scenes
                .Where(s => s.path != ScenePath)
                .Select(s => new EditorBuildSettingsScene(s.path, false))
                .ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log($"Created {ScenePath} and made it the build's first scene.");
        }
    }
}
