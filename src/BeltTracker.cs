using AdminToys;
using UnityEngine;

namespace ExplosiveBelt
{
    /// <summary>
    /// Покадрово выставляет корень схематика в мировую позу кости (hip) персонажа.
    /// Корень НЕ привязан к персонажу (клиентское родительство через RpcChangeParent
    /// ненадёжно), поэтому пишем мировые координаты напрямую в transform; серверный
    /// AdminToyBase.LateUpdate (IsStatic=false) читает их в SyncVar и шлёт клиентам,
    /// клиент применяет мгновенно (NetworkMovementSmoothing=0).
    /// Дети схематика остаются детьми корня и едут иерархией.
    /// </summary>
    internal sealed class BeltTracker : MonoBehaviour
    {
        /// <summary>Кость-якорь (hip) или корень персонажа как фолбэк.</summary>
        public Transform Bone;

        /// <summary>Смещение в системе кости (для фолбэка на корень — уровень талии).</summary>
        public Vector3 Offset;

        private AdminToyBase _toy;

        private void Awake()
        {
            _toy = GetComponent<AdminToyBase>();
        }

        private void Update()
        {
            if (Bone == null)
                return;

            // Мировая поза = поза кости + смещение; корень не имеет родителя,
            // поэтому local == world и LateUpdate отправляет ровно это значение.
            transform.position = Bone.TransformPoint(Offset);
            transform.rotation = Bone.rotation;
            transform.localScale = Vector3.one;

            // Защита от сторонних плагинов (MEROptimizer и т.п.), включающих статику:
            // при IsStatic клиент перестаёт применять позиции вовсе.
            if (_toy != null && _toy.IsStatic)
                _toy.NetworkIsStatic = false;
        }
    }
}
