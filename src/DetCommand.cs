using System;
using CommandSystem;
using LabApi.Features.Wrappers;

namespace ExplosiveBelt.Commands
{
    /// <summary>
    /// Клиентская консольная команда .det — немедленный подрыв пояса.
    /// Имя регистрируется БЕЗ точки (точка — префикс клиентской консоли игры).
    /// </summary>
    [CommandHandler(typeof(ClientCommandHandler))]
    public class DetCommand : ICommand
    {
        public string Command => "det";

        public string[] Aliases => Array.Empty<string>();

        public string Description => "Подорвать надетый пояс (.det)";

        public bool Execute(ArraySegment<string> arguments, ICommandSender sender, out string response)
        {
            Player player = Player.Get(sender);
            if (player == null)
            {
                response = "Эта команда доступна только игроку из игровой консоли.";
                return false;
            }

            if (!player.IsAlive)
            {
                response = "Только живой игрок может подрывать пояс.";
                return false;
            }

            if (!BeltManager.HasBelt(player))
            {
                response = "Пояс не надет — подрывать нечего. Наденьте его командой .belt.";
                return false;
            }

            if (!BeltManager.TryDetonate(player, out string error))
            {
                response = "Подрыв не удался: " + error;
                return false;
            }

            // Подрыв выполнен: пояс снят из состояния, взведён настоящий снаряд HE-гранаты.
            // Сообщение дублируется хинтом из TryDetonate (хинт показывается даже при смерти).
            response = "ПОЯС ПОДОРВАН!";
            return true;
        }
    }
}
