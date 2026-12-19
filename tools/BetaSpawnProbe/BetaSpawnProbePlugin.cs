using System;
using System.Collections;
using LabApi.Loader.Features.Plugins;
using UnityEngine;

namespace BetaSpawnProbe
{
    /// <summary>
    /// Тестовый плагин для beta-сервера (LabAPI 2.0): спавнит схематик explosive_belt
    /// через штатный ObjectSpawner MER, логирует результат и уничтожает.
    /// Не использует события LabAPI — только корутина, чтобы не зависеть от версии событий.
    /// </summary>
    public class BetaSpawnProbePlugin : Plugin
    {
        public override string Name => "Beta Spawn Probe";
        public override string Description => "Тест спавна схематика через MER";
        public override string Author => "ExplosiveBelt project";
        public override Version RequiredApiVersion => new Version(2, 0, 0);

        private GameObject _holder;

        public override void Enable()
        {
            _holder = new GameObject("BetaSpawnProbeRunner");
            UnityEngine.Object.DontDestroyOnLoad(_holder);
            ProbeBehaviour behaviour = _holder.AddComponent<ProbeBehaviour>();
            behaviour.StartCoroutine(Run());
        }

        public override void Disable()
        {
            if (_holder != null)
                UnityEngine.Object.Destroy(_holder);
        }

        private static IEnumerator Run()
        {
            // Ждём: сетевая сессия активна И MER зарегистрировал префабы
            // (PrefabManager.RegisterPrefabs вызывается на OnServerWaitingForPlayers).
            float t = 0f;
            while (t < 90f
                   && (!Mirror.NetworkServer.active || MER.Features.PrefabManager.PrimitiveObject == null))
            {
                t += Time.deltaTime;
                yield return null;
            }

            yield return new WaitForSeconds(3f);

            if (MER.Features.PrefabManager.PrimitiveObject == null)
            {
                Debug.LogError("[BSPAWN] RESULT=FAIL: PrefabManager.PrimitiveObject == null за 90 с (RegisterPrefabs не отработал)");
                yield break;
            }

            Debug.Log("[BSPAWN] PrimitiveObject зарегистрирован, NetworkServer.active=" + Mirror.NetworkServer.active);

            Debug.Log("[BSPAWN] NetworkServer.active, спавним схематик...");
            MER.Features.Objects.SchematicObject s = null;
            string err = null;
            try
            {
                s = MER.Features.ObjectSpawner.SpawnSchematic(
                    "explosive_belt", new Vector3(0f, 80f, 0f), Quaternion.identity);
            }
            catch (Exception e)
            {
                err = e.ToString();
            }

            if (s == null)
            {
                Debug.LogError("[BSPAWN] RESULT=FAIL: SpawnSchematic вернул null. " + (err ?? "Файл не найден/формат/событие отменено."));
                yield break;
            }

            Transform tr = s.transform;
            Debug.Log("[BSPAWN] RESULT=OK: type=" + s.GetType().FullName
                + " name=" + tr.name
                + " children=" + tr.childCount
                + " pos=" + tr.position);

            // Перечисляем детей (блоки схематика)
            for (int i = 0; i < tr.childCount; i++)
            {
                Transform c = tr.GetChild(i);
                Debug.Log("[BSPAWN]   child[" + i + "]=" + c.name + " localPos=" + c.localPosition);
            }

            yield return new WaitForSeconds(3f);
            s.Destroy();
            Debug.Log("[BSPAWN] DESTROY=OK: destroyed handle=" + (s == null ? "null" : "не-null"));
        }
    }

    public class ProbeBehaviour : MonoBehaviour
    {
    }
}
