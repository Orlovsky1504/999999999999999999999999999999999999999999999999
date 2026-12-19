using AdminToys;
using UnityEngine;

namespace ExplosiveBelt
{
    /// <summary>
    /// Покадрово позиционирует корень схематика по кости (hip) персонажа.
    /// Подход SLWardrobe (BoneTracker): пишем localPosition/localRotation относительно
    /// родителя (корня персонажа) — именно эти значения читает AdminToyBase.LateUpdate
    /// на сервере и рассылает клиентам через SyncVar Position/Rotation.
    /// Локальная поза меняется только при движении кости → дельты уходят лишь тогда.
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
            if (Bone == null || transform.parent == null)
                return;

            // Мировая поза = поза кости + смещение; пересчёт в локальную родителя.
            Vector3 worldPos = Bone.TransformPoint(Offset);
            Quaternion worldRot = Bone.rotation;

            transform.localPosition = transform.parent.InverseTransformPoint(worldPos);
            transform.localRotation = Quaternion.Inverse(transform.parent.rotation) * worldRot;
            transform.localScale = Vector3.one;

            // Защита от сторонних плагинов (MEROptimizer и т.п.), включающих статику:
            // статика заморозила бы рассылку позы на клиентов.
            if (_toy != null && _toy.IsStatic)
                _toy.NetworkIsStatic = false;
        }
    }
}
