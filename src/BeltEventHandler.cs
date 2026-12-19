using System;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Arguments.ServerEvents;
using LabApi.Events.CustomHandlers;
using LabApi.Features.Console;
using PlayerRoles;

namespace ExplosiveBelt
{
    /// <summary>
    /// Обработчики жизненного цикла пояса.
    ///
    /// Гарантия «не более одного взрыва на пояс»:
    ///  - состояние пояса удаляется ДО вызова взрыва во всех путях (подрыв, смерть);
    ///  - обработчики смерти/подрыва/смены роли не пересекаются по состоянию,
    ///    потому что каждый из них сначала снимает запись из словаря.
    ///
    /// Порядок событий смерти в игре (Death и ChangedRole) может быть любым:
    ///  - ChangedRole в мёртвую роль (Team.Dead) пояс НЕ трогает — ждёт Death;
    ///  - Death всегда потребляет пояс и взрывает ровно один раз.
    /// </summary>
    public class BeltEventHandler : CustomEventsHandler
    {
        // ----- Смерть: ровно один взрыв в месте смерти -----

        public override void OnPlayerDeath(PlayerDeathEventArgs ev)
        {
            try
            {
                // OldPosition — позиция игрока на момент смерти (задаётся игрой).
                BeltManager.DetonateOnDeath(ev.Player, ev.OldPosition);
            }
            catch (Exception e)
            {
                Logger.Error("[ExplosiveBelt] Ошибка обработчика смерти: " + e);
            }
        }

        // ----- Смена роли -----

        public override void OnPlayerChangedRole(PlayerChangedRoleEventArgs ev)
        {
            try
            {
                if (!BeltManager.HasBelt(ev.Player))
                    return;

                // Смерть -> смена роли в Spectator/Dead: пояс не трогаем,
                // его обработает OnPlayerDeath (вне зависимости от порядка событий).
                if (ev.NewRole != null && ev.NewRole.Team == Team.Dead)
                    return;

                // Живая смена роли (forceclass, конец раунда и т.п.):
                // безопасное поведение — снять пояс без взрыва и без возврата гранаты.
                BeltManager.RemoveSilently(ev.Player, "смена роли " + ev.OldRole + " -> " + ev.NewRole.RoleTypeId);
            }
            catch (Exception e)
            {
                Logger.Error("[ExplosiveBelt] Ошибка обработчика смены роли: " + e);
            }
        }

        // ----- Выход игрока -----

        public override void OnPlayerLeft(PlayerLeftEventArgs ev)
        {
            try
            {
                // Безопасное поведение: пояс исчезает, взрыва нет, граната не возвращается.
                BeltManager.RemoveSilently(ev.Player, "игрок вышел");
            }
            catch (Exception e)
            {
                Logger.Error("[ExplosiveBelt] Ошибка обработчика выхода: " + e);
            }
        }

        // ----- Конец раунда / перезапуск / ожидание игроков / выключение сервера -----

        public override void OnServerRoundEnded(RoundEndedEventArgs ev)
        {
            BeltManager.ClearAll("конец раунда");
        }

        public override void OnServerRoundRestarted()
        {
            BeltManager.ClearAll("перезапуск раунда");
        }

        public override void OnServerWaitingForPlayers()
        {
            BeltManager.ClearAll("ожидание игроков");
        }

        public override void OnServerShutdown()
        {
            BeltManager.ClearAll("выключение сервера");
        }
    }
}
