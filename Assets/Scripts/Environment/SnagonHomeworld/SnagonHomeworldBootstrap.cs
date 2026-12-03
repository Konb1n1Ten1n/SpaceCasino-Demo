using UnityEngine;
using UnityEngine.SceneManagement;

namespace SpaceCasino.SnagonHomeworld
{
    /// <summary>HomeSceneの既存シリアライズを変更せず、専用原本から景観を生成する。</summary>
    public static class SnagonHomeworldBootstrap
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset() { SceneManager.sceneLoaded -= OnSceneLoaded; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            EnsureWorld(SceneManager.GetActiveScene());
        }
        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => EnsureWorld(scene);

        static void EnsureWorld(Scene scene)
        {
            if (scene.name != "HomeScene" || !scene.isLoaded || SnagonHomeworldController.Instance != null) return;
            var prefab = Resources.Load<GameObject>("SnagonHomeworld/SnagonHomeworld");
            if (prefab == null)
            {
                Debug.LogError("[SnagonHomeworld] 専用の惑星プレハブが見つかりません。");
                return;
            }
            var world = Object.Instantiate(prefab);
            world.name = "SnagonHomeworld";
            SceneManager.MoveGameObjectToScene(world, scene);
            world.transform.position = new Vector3(210, 90, -170);
            if (world.TryGetComponent<SnagonHomeworldController>(out var controller))
                controller.DetachActivities();
        }
    }
}
