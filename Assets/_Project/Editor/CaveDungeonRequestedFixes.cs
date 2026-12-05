using System;
using System.Linq;
using PersistentWorld.Networking;
using PersistentWorld.Player;
using PersistentWorld.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace PersistentWorld.Editor
{
    // Edit-only application: preserve the current monster prefabs and all nine network maps.
    public static class CaveDungeonRequestedFixes
    {
        [MenuItem("Tools/Persistent World/Dungeon/Apply Approved Dungeon Fixes (Edit Only)")]
        public static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play Mode before applying dungeon geometry.");
            for (int i = 0; !Application.isBatchMode && i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty || string.IsNullOrEmpty(SceneManager.GetSceneAt(i).path))
                    throw new InvalidOperationException("Save open scenes first; current scene setup is preserved.");
            var setup = EditorSceneManager.GetSceneManagerSetup();
            try
            {
                const string firstPath = "Assets/_Project/Scenes/CaveFloor1.unity";
                Scene oldFirst = EditorSceneManager.OpenPreviewScene(firstPath);
                int firstBefore;
                int[] firstMarkers;
                try
                {
                    firstBefore = GroundCells(oldFirst);
                    var first = oldFirst.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<CaveDungeonFloor>()).Single();
                    firstMarkers = first.encounterZones.Select(z => z.childCount).ToArray();
                }
                finally { EditorSceneManager.ClosePreviewScene(oldFirst); }

                Scene secondScene = EditorSceneManager.OpenScene(CaveSecondFloorBuilder.ScenePath);
                var previous = secondScene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<CaveDungeonSecondFloor>()).Single();
                GameObject armor = previous.armorPrefab, caster = previous.casterPrefab, hunter = previous.hunterPrefab;
                Vector2[] sizes = (Vector2[])previous.zoneSizes.Clone();
                string[] names = previous.encounterZones.Select(z => z.name).ToArray();
                int[] secondMarkers = previous.encounterZones.Select(z => z.childCount).ToArray();
                int secondBefore = GroundCells(secondScene);

                CaveFloorBuilder.RefreshVisuals(false);
                CaveSecondFloorBuilder.BuildGeometry(false);
                secondScene = EditorSceneManager.OpenScene(CaveSecondFloorBuilder.ScenePath);
                var root = secondScene.GetRootGameObjects().Single(r => r.name.StartsWith("Cave Two", StringComparison.Ordinal));
                var second = root.GetComponent<CaveDungeonSecondFloor>() ?? root.AddComponent<CaveDungeonSecondFloor>();
                second.armorPrefab = armor; second.casterPrefab = caster; second.hunterPrefab = hunter;
                second.encounterZones = names.Select(n => root.transform.Find(n)).ToArray();
                second.zoneSizes = sizes;
                if (!second.Ready || !second.encounterZones.Select(z => z.childCount).SequenceEqual(secondMarkers))
                    throw new InvalidOperationException("2F encounter or marker counts changed unexpectedly.");
                int secondAfter = GroundCells(secondScene);
                EditorSceneManager.MarkSceneDirty(secondScene);
                if (!EditorSceneManager.SaveScene(secondScene)) throw new InvalidOperationException("Could not save 2F geometry.");

                Scene firstScene = EditorSceneManager.OpenPreviewScene(firstPath);
                int firstAfter;
                try
                {
                    firstAfter = GroundCells(firstScene);
                    var first = firstScene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<CaveDungeonFloor>()).Single();
                    if (!first.Ready || !first.encounterZones.Select(z => z.childCount).SequenceEqual(firstMarkers))
                        throw new InvalidOperationException("1F encounter or marker counts changed unexpectedly.");
                }
                finally { EditorSceneManager.ClosePreviewScene(firstScene); }
                if (firstAfter >= firstBefore || secondAfter >= secondBefore)
                    throw new InvalidOperationException("Both floors must lose unused ground, without removing encounters.");

                Scene network = EditorSceneManager.OpenScene(NetworkGameBuild.ScenePath);
                var world = Object.FindFirstObjectByType<NetworkGameWorld>();
                if (world == null || world.maps.Length != 9 || world.maps[8] == null)
                    throw new InvalidOperationException("All nine existing network maps must be preserved.");
                Transform thirdMap = world.maps[8], map = world.maps[(int)GameArea.CaveFloor2];
                foreach (Transform child in map.Cast<Transform>().ToArray()) Object.DestroyImmediate(child.gameObject);
                secondScene = EditorSceneManager.OpenScene(CaveSecondFloorBuilder.ScenePath, OpenSceneMode.Additive);
                foreach (GameObject item in secondScene.GetRootGameObjects())
                {
                    if (item.GetComponent<Camera>() != null || item.GetComponent<ArcherController>() != null) continue;
                    SceneManager.MoveGameObjectToScene(item, network);
                    item.transform.SetParent(map, false);
                    item.transform.position += (Vector3)NetworkGameWorld.Origin(GameArea.CaveFloor2);
                }
                EditorSceneManager.CloseScene(secondScene, true);
                if (world.maps.Length != 9 || world.maps[8] != thirdMap || thirdMap.GetComponentInChildren<CaveDungeonBossRoom>(true) == null)
                    throw new InvalidOperationException("3F map registration must remain intact.");
                EditorSceneManager.MarkSceneDirty(network);
                if (!EditorSceneManager.SaveScene(network)) throw new InvalidOperationException("Could not save network geometry.");
                AssetDatabase.SaveAssets();
                Debug.Log($"DUNGEON_REQUESTED_FIXES_APPLIED groundCells1={firstBefore}->{firstAfter} groundCells2={secondBefore}->{secondAfter}; encounters=5/7; maps=9; edit-only, no Play/build tests");
            }
            finally
            {
                if (!Application.isBatchMode) EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
        }

        public static void RunBatch()
        {
            try { Apply(); if (Application.isBatchMode) EditorApplication.Exit(0); }
            catch (Exception error) { Debug.LogException(error); if (Application.isBatchMode) EditorApplication.Exit(1); else throw; }
        }

        private static int GroundCells(Scene scene)
        {
            Tilemap floor = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Tilemap>()).Single(t => t.name == "Cave Ground");
            int count = 0;
            foreach (Vector3Int cell in floor.cellBounds.allPositionsWithin) if (floor.HasTile(cell)) count++;
            return count;
        }
    }
}
