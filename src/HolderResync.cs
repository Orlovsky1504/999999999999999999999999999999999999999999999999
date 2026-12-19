using System;
using System.Reflection;
using AdminToys;
using Mirror;
using UnityEngine;
using Logger = LabApi.Features.Console.Logger;

namespace ExplosiveBelt
{
    /// <summary>
    /// Повторная отправка SpawnMessage корня пояса всем готовым соединениям.
    /// Используется канал НАЧАЛЬНОГО спавна — единственный, доказанно работающий
    /// на этом сервере (правильная поза на поясе доходила во всех версиях),
    /// в отличие от SyncVar-дельт и RpcChangeParent. Клиент при повторном
    /// SpawnMessage для существующего netId переставляет объект
    /// (ApplySpawnPayload: localPosition = message.position) и перечитывает
    /// payload; блоки-дети едут иерархией корня.
    /// Отправка — внутренним NetworkServer.SendSpawnMessage через рефлексию:
    /// формат сообщения гарантированно совпадает с игровым.
    /// Приостанавливается, когда поза не менялась (в покое трафик нулевой).
    /// </summary>
    internal sealed class HolderResync : MonoBehaviour
    {
        /// <summary>Минимальный интервал отправки (сек).</summary>
        public float Interval = 0.1f;

        private static MethodInfo _sendSpawnMessage;

        private AdminToyBase _toy;
        private NetworkIdentity _identity;
        private float _nextSend;
        private Vector3 _lastPos;
        private Quaternion _lastRot;
        private bool _hasLast;

        private void Awake()
        {
            _toy = GetComponent<AdminToyBase>();
            _identity = GetComponent<NetworkIdentity>();

            if (_sendSpawnMessage == null)
            {
                _sendSpawnMessage = typeof(NetworkServer).GetMethod(
                    "SendSpawnMessage",
                    BindingFlags.Static | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(NetworkIdentity), typeof(NetworkConnection) },
                    null);
                if (_sendSpawnMessage == null)
                    Logger.Warn("[ExplosiveBelt] NetworkServer.SendSpawnMessage не найден — ресинк отключён.");
            }
        }

        private void LateUpdate()
        {
            if (_toy == null || _identity == null || _sendSpawnMessage == null || !NetworkServer.active)
                return;
            if (Time.time < _nextSend)
                return;

            Vector3 pos = transform.localPosition;
            Quaternion rot = transform.localRotation;
            if (_hasLast
                && (pos - _lastPos).sqrMagnitude < 1e-6f
                && Quaternion.Angle(rot, _lastRot) < 0.05f)
            {
                return; // поза не менялась — не отправляем
            }

            _nextSend = Time.time + Interval;
            try
            {
                // Поля SyncVar = текущая локальная поза (корень без родителя → local == world).
                _toy.NetworkPosition = pos;
                _toy.NetworkRotation = rot;
                _toy.NetworkScale = transform.localScale;

                foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
                {
                    if (conn != null && conn.isReady)
                        _sendSpawnMessage.Invoke(null, new object[] { _identity, conn });
                }

                _lastPos = pos;
                _lastRot = rot;
                _hasLast = true;
            }
            catch (Exception e)
            {
                Exception inner = e.InnerException ?? e;
                Logger.Warn("[ExplosiveBelt] HolderResync: " + inner.Message);
            }
        }
    }
}
