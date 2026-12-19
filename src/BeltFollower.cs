using UnityEngine;

namespace ExplosiveBelt
{
    /// <summary>
    /// Скрытый MonoBehaviour-раннер: раз в кадр (до LateUpdate самих админ-игрушек,
    /// благодаря DefaultExecutionOrder) синхронизирует позиции всех активных поясов
    /// с персонажами-носителями. Создаётся при Enable плагина, уничтожается при Disable.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    internal sealed class BeltFollower : MonoBehaviour
    {
        private void LateUpdate()
        {
            BeltManager.SyncAllTransforms();
        }
    }
}
