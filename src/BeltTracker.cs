using AdminToys;
using UnityEngine;
using Logger = LabApi.Features.Console.Logger;

namespace ExplosiveBelt
{
    /// <summary>
    /// Покадрово выставляет корень схематика в позу, ведомую КОРНЕМ персонажа
    /// (надёжно движется сервером в любой роли) плюс высота талии от кости hip
    /// (следует за приседом; если кость «заморожена» — берётся высота с момента
    /// надевания, защита по порогу 0.7 м).
    /// Корень НЕ привязан к персонажу: SyncVar Position — это локальная поза,
    /// поэтому пишем мировые координаты напрямую (local == world без родителя);
    /// серверный AdminToyBase.LateUpdate (IsStatic=false) отправляет их клиентам,
    /// клиент применяет мгновенно (MovementSmoothing=0). Дети едут иерархией корня.
    /// Раз в 5 секунд — DIAG-строка в лог (серверная правда о движении/синхронизации)
    /// и пульс IsStatic (true→false), чтобы клиент, застрявший в IsStatic=true,
    /// гарантированно получил false-дельтой.
    /// </summary>
    internal sealed class BeltTracker : MonoBehaviour
    {
        /// <summary>Корень персонажа — источник движения (всегда жив, пока жив игрок).</summary>
        public Transform Bone;

        /// <summary>Кость hip (может быть null — фолбэк на фиксированную высоту).</summary>
        public Transform Hip;

        /// <summary>Высота талии над корнем на момент надевания (hipY или 0.95).</summary>
        public float FixedHipY;

        /// <summary>UserId носителя — для DIAG-лога.</summary>
        public string UserId;

        private AdminToyBase _toy;
        private float _nextDiag;
        private float _nextStaticPulse;

        private void Awake()
        {
            _toy = GetComponent<AdminToyBase>();
        }

        private void Update()
        {
            // Игрок исчез/модель убита — событийная очистка (Left/Death/Role) удалит пояс.
            if (Bone == null)
                return;

            // Высота талии: от hip, пока он «живой» (держится в пределах 0.7 м от
            // зафиксированной высоты — присед проходит, замороженная кость отсекается).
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

            if (_toy != null)
            {
                // Сторонние плагины (MEROptimizer) включают статику — гасим сразу.
                if (_toy.IsStatic)
                {
                    _toy.NetworkIsStatic = false;
                }
                else if (Time.time >= _nextStaticPulse)
                {
                    // Клиент мог застрять в IsStatic=true (payload=true, дельта потерялась):
                    // серверное поле уже false, повторная запись false ничего не шлёт.
                    // Пульс true→false в одном тике: финальное значение false уходит
                    // принудительной дельтой и размораживает клиентский LateUpdate.
                    _nextStaticPulse = Time.time + 5f;
                    _toy.NetworkIsStatic = true;
                    _toy.NetworkIsStatic = false;
                }
            }

            // DIAG: раз в 5 секунд — что движется на сервере и что уходит в сеть.
            if (Time.time >= _nextDiag)
            {
                _nextDiag = Time.time + 5f;
                try
                {
                    Vector3 sync = _toy != null ? _toy.Position : Vector3.zero;
                    Vector3 root = Bone.position;
                    Logger.Info("[ExplosiveBelt][DIAG] " + UserId
                        + " root=(" + root.x.ToString("F2") + "," + root.y.ToString("F2") + "," + root.z.ToString("F2") + ")"
                        + " belt=(" + transform.position.x.ToString("F2") + "," + transform.position.y.ToString("F2") + "," + transform.position.z.ToString("F2") + ")"
                        + " sync=(" + sync.x.ToString("F2") + "," + sync.y.ToString("F2") + "," + sync.z.ToString("F2") + ")"
                        + " static=" + (_toy != null && _toy.IsStatic)
                        + " hip=" + (Hip != null ? "yes" : "no")
                        + " hipY=" + hipY.ToString("F2")
                        + " parent=" + (transform.parent != null ? transform.parent.name : "none")
                        + " active=" + gameObject.activeInHierarchy);
                }
                catch
                {
                    // Диагностика не должна ломать трекер.
                }
            }
        }
    }
}
