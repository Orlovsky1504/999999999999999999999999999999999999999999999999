using System;
using System.Collections.Generic;
using AdminToys;
using BasePrimitiveToy = AdminToys.PrimitiveObjectToy;
using InventorySystem.Items;
using LabApi.Features.Console;
using LabApi.Features.Wrappers;
using UnityEngine;
using GrenadeProjectile = LabApi.Features.Wrappers.TimedGrenadeProjectile;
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
                // Схематик уничтожен извне (round restart, другой плагин) —
                // состояние уже неактуально; логируем, чтобы это не было тихим.
                Logger.Warn("[ExplosiveBelt] Схематик пояса " + key + " уничтожен извне — запись очищена.");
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

            // 1) Опора движения — КОРЕНЬ персонажа (двигается сервером всегда);
            // кость hip — только источник высоты талии (присед), с защитой от
            // «замороженной» кости в BeltTracker.
            Transform playerRoot = player.GameObject.transform;
            Transform hip = BoneResolver.GetHipBone(player.ReferenceHub);
            float hipY0 = hip != null ? hip.position.y - playerRoot.position.y : 0.95f;

            // 2) Спавн схематика точь-в-точь в позе первого кадра трекера
            //    (граната ещё НЕ потрачена).
            Vector3 spawnPosition = playerRoot.position;
            spawnPosition.y += hipY0;
            Quaternion spawnRotation = playerRoot.rotation;
            // Исключить пояс из MEROptimizer ДО спавна: иначе примитивы будут
            // уничтожены на сервере, а клиент получит замороженные клон-снимки.
            MeroGuard.EnsureExcluded(SchematicName);

            object handle = MerBridge.Spawn(SchematicName, spawnPosition, spawnRotation, out string spawnError);
            if (handle == null)
            {
                error = spawnError ?? "не удалось создать схематик пояса.";
                return false;
            }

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

                // Корень НЕ роднится с персонажем: клиентское родительство идёт через
                // RpcChangeParent и на клиентах не приживается (проверено в игре), а локальная
                // поза родителя константна — дельты бы не уходили. Вместо этого пояс живёт в
                // мировых координатах: трекер пишет позу каждый кадр от корня персонажа,
                // клиент применяет её мгновенно (см. BeltTracker). Блоки остаются детьми
                // корня — их локальные позы константны и едут иерархией корня.
                root.transform.localScale = Vector3.one;

                // Страховка корня: объект должен быть активен, а собственный toy корня —
                // включён (именно его LateUpdate шлёт позу корня клиентам). Детей НЕ
                // трогаем: MER намеренно выключает их компоненты (PrimitiveTransformSync
                // гоняет их синхронизацию по transform.hasChanged).
                if (!root.activeSelf)
                    root.SetActive(true);
                AdminToyBase holderToy = root.GetComponent<AdminToyBase>();
                if (holderToy != null && !holderToy.enabled)
                    holderToy.enabled = true;

                // Сетевая синхронизация всех игрушек схематика (корень + блоки):
                //  - syncInterval=0: дельты каждый тик (движение пояса);
                //  - NetworkMovementSmoothing=0: клиент применяет позу мгновенно
                //    (телепорт в UpdatePositionClient) — без лага догоняния;
                //  - IsStatic=false: при IsStatic=true клиент в LateUpdate ВООБЩЕ игнорирует
                //    входящие позиции (decompiled: if (!IsStatic) UpdatePositionClient) —
                //    именно это блокировало движение в v1.0.1;
                //  - явная запись текущей позы в SyncVar — инициализация значений.
                foreach (AdminToyBase atb in root.GetComponentsInChildren<AdminToyBase>(true))
                {
                    atb.syncInterval = 0f;
                    atb.NetworkMovementSmoothing = 0;
                    if (atb.IsStatic)
                        atb.NetworkIsStatic = false;
                    atb.NetworkPosition = atb.transform.localPosition;
                    atb.NetworkRotation = atb.transform.localRotation;
                    atb.NetworkScale = atb.transform.localScale;
                }

                // Держатель: resend-канал шлёт позу ~10 раз/с — клиент должен
                // плавно догонять между отправками, а не телепортироваться.
                if (holderToy != null)
                    holderToy.NetworkMovementSmoothing = 30;

                // Покадровый трекер: движение от корня персонажа, высота — от hip.
                BeltTracker tracker = root.AddComponent<BeltTracker>();
                tracker.Bone = playerRoot;
                tracker.Hip = hip;
                tracker.FixedHipY = hipY0;

                // Форс-ресинк корня через канал начального спавна (см. HolderResync) —
                // единственный доказанно работающий канал доставки позы на клиент.
                root.AddComponent<HolderResync>();

                _belts[player.UserId] = new BeltRecord
                {
                    UserId = player.UserId,
                    MerHandle = handle,
                    RootGo = root,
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
