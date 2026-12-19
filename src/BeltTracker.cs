using AdminToys;
using UnityEngine;

namespace ExplosiveBelt
{
    /// <summary>
    /// Покадрово выставляет корень схематика в позу, ведомую КОРНЕМ персонажа
    /// (надёжно движется сервером) плюс высота талии от кости hip (следует за
    /// приседом; «замороженная» кость отсекается порогом 0.7 м).
    /// Движение до клиента несёт HolderResync (канал начального спавна),
    /// блоки-дети едут иерархией корня.
    /// </summary>
    internal sealed class BeltTracker : MonoBehaviour
    {
        /// <summary>Корень персонажа — источник движения.</summary>
        public Transform Bone;

        /// <summary>Кость hip (может быть null — фолбэк на фиксированную высоту).</summary>
        public Transform Hip;

        /// <summary>Высота талии над корнем на момент надевания.</summary>
        public float FixedHipY;

        private AdminToyBase _toy;

        private void Awake()
        {
            _toy = GetComponent<AdminToyBase>();
        }

        private void Update()
        {
            if (Bone == null)
                return;

            float hipY = FixedHipY;
            if (Hip != null)
            {
                float delta = (Hip.position.y - Bone.position.y) - FixedHipY;
                if (Mathf.Abs(delta) < 0.7f)
                    hipY = FixedHipY + delta;
            }

            Vector3 pos = Bone.position;
            pos.y += hipY;
            transform.SetPositionAndRotation(pos, Bone.rotation);
            transform.localScale = Vector3.one;

            if (_toy != null && _toy.IsStatic)
                _toy.NetworkIsStatic = false;
        }
    }
}
