using System;
using System.Collections.Generic;
using AdminToys;
using BasePrimitiveToy = AdminToys.PrimitiveObjectToy;
using InventorySystem.Items;
using LabApi.Features.Console;
using LabApi.Features.Wrappers;
using UnityEngine;
using GrenadeProjectile = LabApi.Features.Wrappers.TimedGrenadeProjectile;
using LabPrimitiveToy = LabApi.Features.Wrappers.PrimitiveObjectToy;
using Logger = LabApi.Features.Console.Logger;

namespace ExplosiveBelt
{
    /// <summary>Один активный пояс одного игрока.</summary>
    internal sealed class BeltRecord
    {
        /// <summary>UserId носителя (ключ словаря).</summary>
        public string UserId;

        /// <summary>Рукоятка MER: SchematicObject (или null, если тип иной).</summary>
        public object MerHandle;

        /// <summary>Корневой GameObject схематика (для проверки «живости»).</summary>
        public GameObject RootGo;

        /// <summary>Transform персонажа-носителя (для покадрового следования).</summary>
        public Transform PlayerRoot;
    }

    /// <summary>
    /// Ядро механики: состояние поясов, надевание/снятие, подрыв, срабатывание при смерти.
    /// Все переходы выполняются синхронно в основном потоке Unity; словарь изменяется
    /// до запуска взрыва, что гарантирует не более одного срабатывания на пояс.
    /// </summary>
    internal static class BeltManager
    {
        /// <summary>Имя схематика ProjectMER (папка Schematics/explosive_belt/explosive_belt.json).</summary>
        public const string SchematicName = "explosive_belt";

        private static readonly Dictionary<string, BeltRecord> _belts = new Dictionary<string, BeltRecord>();

        public static int ActiveCount => _belts.Count;

        /// <summary>Однократная инициализация: проба моста к ProjectMER.</summary>
        public static void Initialize()
        {
            _belts.Clear();
            if (MerBridge.TryResolve())
                Logger.Info("[ExplosiveBelt] Схематик '" + SchematicName + "' будет создаваться через ProjectMER.");
            else
                Logger.Warn("[ExplosiveBelt] " + (MerBridge.UnavailableReason
                    + " Команды .belt сообщат игроку об ошибке и не будут расходовать гранаты."));
        }

        /// <summary>Полная очистка состояния (завершение раунда, выключение плагина и т.п.).</summary>
        public static void ClearAll(string reason)
        {
            if (_belts.Count == 0)
                return;

            Logger.Info($"[ExplosiveBelt] Очистка {_belts.Count} пояс(ов): {reason}.");
            List<BeltRecord> records = new List<BeltRecord>(_belts.Values);
            _belts.Clear();
            foreach (BeltRecord record in records)
                MerBridge.Destroy(record.MerHandle);
        }

        /// <summary>
        /// Есть ли у игрока активный пояс. Уничтожает «осиротевшую» запись,
        /// если объект схематика был удалён кем-то извне (round restart, другой плагин).
        /// </summary>
        public static bool HasBelt(Player player)
        {
            if (player == null)
                return false;

            string key = player.UserId;
            if (key == null || !_belts.TryGetValue(key, out BeltRecord record))
                return false;

            if (record.RootGo == null)
            {
                // Схематик уничтожен извне — состояние уже неактуально.
                _belts.Remove(key);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Надевание: ровно одна удерживаемая осколочная граната расходуется,
        /// ТОЛЬКО если схематик удалось создать и закрепить.
        /// </summary>
        public static bool TryEquip(Player player, out string error)
        {
            error = null;

            if (player == null || player.GameObject == null)
            {
                error = "игрок недоступен.";
                return false;
            }

            if (HasBelt(player))
            {
                error = "пояс уже надет (снимите его повторной командой .belt).";
                return false;
            }

            // Проверка ровно удерживаемой осколочной гранаты.
            Item held = player.CurrentItem;
            if (held == null || held.Type != ItemType.GrenadeHE)
            {
                error = "в активной руке нет обычной осколочной гранаты.";
                return false;
            }

            ushort grenadeSerial = held.Serial;

            // 1) Сначала создаём пояс (граната ещё НЕ потрачена).
            Vector3 spawnPosition = player.GameObject.transform.position;
            Quaternion spawnRotation = player.GameObject.transform.rotation;
            object handle = MerBridge.Spawn(SchematicName, spawnPosition, spawnRotation, out string spawnError);
            if (handle == null)
            {
                error = spawnError ?? "не удалось создать схематик пояса.";
                return false;
            }

            // 2) Закрепляем на персонаже и делаем статичным (см. комментарии ниже).
            GameObject root = (handle as Component) != null ? ((Component)handle).gameObject : null;
            if (root == null)
            {
                MerBridge.Destroy(handle);
                error = "ProjectMER вернул объект без GameObject.";
                return false;
            }

            try
            {
                BasePrimitiveToy toy = root.GetComponent<BasePrimitiveToy>();
                if (toy == null)
                {
                    MerBridge.Destroy(handle);
                    error = "корневой объект схематика не содержит PrimitiveObjectToy (несовместимая версия MER).";
                    return false;
                }

                LabPrimitiveToy wrapped = LabPrimitiveToy.Get(toy);

                // Порядок и синхронизация (механика AdminToyBase из Assembly-CSharp):
                //  1) Схематик спавнится ДО родительства — в начальном payload клиент получает
                //     локальную позу, снятую ещё в мировых координатах (position = точка спавна).
                //  2) Parent: Transform.SetParent(player, false) → OnTransformParentChanged →
                //     RpcChangeParent(netId персонажа) → клиент делает SetParent(…, false).
                //  3) IsStatic=false ОБЯЗАТЕЛЕН: только в этом режиме сервер каждый LateUpdate
                //     пишет локальную позу в SyncVar — клиент перезаписывает «мировой» payload
                //     нулём и пояс встаёт в талию. После стабилизации локальная поза константна,
                //     SyncVar не «греется» → нулевой трафик; движение/повороты идут через
                //     иерархию клиента (payload блоков уже содержит parent=root).
                wrapped.Parent = player.GameObject.transform;
                root.transform.localPosition = Vector3.zero;
                root.transform.localRotation = Quaternion.identity;
                root.transform.localScale = Vector3.one;
                wrapped.IsStatic = false;

                // Частота отправки дельт админ-игрушек: 10 Гц — достаточно плавно
                // при покадровой синхронизации и дёшево по трафику.
                wrapped.SyncInterval = 0.1f;

                _belts[player.UserId] = new BeltRecord
                {
                    UserId = player.UserId,
                    MerHandle = handle,
                    RootGo = root,
                    PlayerRoot = player.GameObject.transform,
                };
            }
            catch (Exception e)
            {
                Logger.Error("[ExplosiveBelt] Ошибка закрепления пояса: " + e);
                MerBridge.Destroy(handle);
                error = "ошибка закрепления пояса на персонаже: " + e.Message;
                return false;
            }

            // 3) Пояс создан — только теперь расходуем ровно одну удерживаемую гранату.
            try
            {
                ItemBase itemBase = Item.Get(grenadeSerial) != null ? Item.Get(grenadeSerial).Base : null;
                if (itemBase == null)
                {
                    // Граната исчезла между проверкой и выдачей (практически невозможно) — откат.
                    RemoveRecord(player.UserId);
                    error = "удерживаемая граната не найдена в инвентаре (состояние откатено).";
                    return false;
                }

                player.RemoveItem(itemBase);
            }
            catch (Exception e)
            {
                Logger.Error("[ExplosiveBelt] Не удалось расходовать гранату, откат пояса: " + e);
                RemoveRecord(player.UserId);
                error = "не удалось расходовать гранату, пояс снят обратно: " + e.Message;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Снятие: сначала проверка места и выдача гранаты, пояс удаляется только при успехе.
        /// </summary>
        public static bool TryUnequip(Player player, out string error)
        {
            error = null;

            if (player == null || !HasBelt(player))
            {
                error = "пояс не надет.";
                return false;
            }

            if (player.IsInventoryFull)
            {
                error = "нет свободного слота в инвентаре — освободите место, чтобы получить гранату. Пояс не снят.";
                return false;
            }

            Item granted = null;
            try
            {
                granted = player.AddItem(ItemType.GrenadeHE);
            }
            catch (Exception e)
            {
                Logger.Error("[ExplosiveBelt] Исключение при выдаче гранаты: " + e);
            }

            if (granted == null)
            {
                error = "не удалось выдать гранату (ошибка инвентаря) — пояс не снят.";
                return false;
            }

            // Выдача успешна — снимаем пояс.
            RemoveRecord(player.UserId);
            return true;
        }

        /// <summary>
        /// Подрыв по команде .det: настоящий взрыв осколочной гранаты штатным механизмом игры,
        /// без задержки. Пояс расходуется, граната не возвращается.
        /// </summary>
        public static bool TryDetonate(Player player, out string error)
        {
            error = null;

            if (player == null || !HasBelt(player))
            {
                error = "пояс не надет.";
                return false;
            }

            Vector3 position = GetPlayerPosition(player);

            // 1) Спавним настоящий снаряд HE-гранаты с уже истёкшим запалом.
            GrenadeProjectile projectile;
            try
            {
                projectile = GrenadeProjectile.SpawnActive(position, ItemType.GrenadeHE, player, 0d);
            }
            catch (Exception e)
            {
                Logger.Error("[ExplosiveBelt] SpawnActive failed: " + e);
                projectile = null;
            }

            if (projectile == null)
            {
                error = "штатный механизм взрыва гранаты недоступен — подрыв не выполнен, пояс остался.";
                return false;
            }

            // 2) Сначала снимаем пояс из состояния: если взрыв убьёт носителя прямо сейчас,
            //    обработчик смерти не найдёт пояс и ВТОРОГО взрыва не будет.
            RemoveRecord(player.UserId);

            player.SendHint("ПОЯС ПОДОРВАН!", 2f);

            // 3) Немедленная детонация через штатный запал игры.
            //    Даже если FuseEnd не сработает — запал уже0 секунд, взрыв произойдёт
            //    в ближайшем кадре обычным игровым кодом.
            try
            {
                projectile.FuseEnd();
            }
            catch (Exception e)
            {
                Logger.Warn("[ExplosiveBelt] FuseEnd не сработал (запал 0с — взрыв в следующем кадре): " + e.Message);
            }

            return true;
        }

        /// <summary>
        /// Срабатывание при смерти: один взрыв в месте смерти, пояс исчезает, граната не возвращается.
        /// Вызывается из обработчика Player.Death; потребление состояния идёт ДО взрыва,
        /// поэтому повторный вызов (в т.ч. от нашего же взрыва) ничего не делает.
        /// </summary>
        public static void DetonateOnDeath(Player player, Vector3 position)
        {
            if (player == null || !HasBelt(player))
                return;

            RemoveRecord(player.UserId);

            try
            {
                GrenadeProjectile projectile = GrenadeProjectile.SpawnActive(position, ItemType.GrenadeHE, player, 0d);
                if (projectile == null)
                {
                    Logger.Warn("[ExplosiveBelt] Не удалось создать взрыв на смерти игрока " + player.UserId + ".");
                    return;
                }

                try
                {
                    projectile.FuseEnd();
                }
                catch (Exception e)
                {
                    Logger.Warn("[ExplosiveBelt] FuseEnd (death) не сработал: " + e.Message);
                }
            }
            catch (Exception e)
            {
                Logger.Error("[ExplosiveBelt] Ошибка взрыва на смерти: " + e);
            }
        }

        /// <summary>
        /// Мягкое удаление без взрыва и без возврата гранаты.
        /// Используется при смене роли, выходе игрока, конце раунда.
        /// </summary>
        public static void RemoveSilently(Player player, string reason)
        {
            if (player == null || !HasBelt(player))
                return;

            Logger.Info("[ExplosiveBelt] Пояс игрока " + player.UserId + " удалён без взрыва: " + reason + ".");
            RemoveRecord(player.UserId);
        }

        /// <summary>
        /// Покадровое следование (вызывается BeltFollower из LateUpdate, до LateUpdate
        /// самих админ-игрушек): мировая позиция/поворот корня всегда равны персонажу.
        ///  • Если родительство на клиенте сработало — локальная позия константна,
        ///    SyncVar не «греется» (ноль трафика), движёт иерархия клиента.
        ///  • Если родительство не дошло — SyncVar несёт правильную мировую позу,
        ///    и пояс всё равно следует за игроком. Работает при любом раскладе.
        /// </summary>
        public static void SyncAllTransforms()
        {
            if (_belts.Count == 0)
                return;

            List<string> dead = null;
            foreach (KeyValuePair<string, BeltRecord> kv in _belts)
            {
                BeltRecord record = kv.Value;
                if (record.RootGo == null || record.PlayerRoot == null)
                {
                    if (dead == null)
                        dead = new List<string>();
                    dead.Add(kv.Key);
                    continue;
                }

                record.RootGo.transform.SetPositionAndRotation(
                    record.PlayerRoot.position, record.PlayerRoot.rotation);
            }

            if (dead == null)
                return;

            foreach (string key in dead)
            {
                if (_belts.TryGetValue(key, out BeltRecord record))
                {
                    MerBridge.Destroy(record.MerHandle);
                    _belts.Remove(key);
                }
            }
        }

        private static void RemoveRecord(string userId)
        {
            if (userId == null || !_belts.TryGetValue(userId, out BeltRecord record))
                return;

            _belts.Remove(userId);
            MerBridge.Destroy(record.MerHandle);
        }

        private static Vector3 GetPlayerPosition(Player player)
        {
            // FPC-роли: позиция контроллера; иначе — позиция корневого Transform.
            try
            {
                Vector3 fpc = player.Position;
                if (fpc != Vector3.zero)
                    return fpc;
            }
            catch
            {
                // Роль не FPC — падаем на Transform.
            }

            return player.GameObject != null ? player.GameObject.transform.position : Vector3.zero;
        }
    }
}
