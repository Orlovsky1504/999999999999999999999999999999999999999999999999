using System;
using CommandSystem;
using InventorySystem.Items;
using LabApi.Features.Wrappers;

namespace ExplosiveBelt.Commands
{
    /// <summary>
    /// Клиентская консольная команда .belt — надеть (при наличии осколочной гранаты в руке)
    /// или снять (повторный ввод) пояс.
    /// Имя регистрируется БЕЗ точки: префикс '.' обрабатывается самой игрой
    /// (см. официальный пример LabAPI «Do NOT add the dot (.) in the command's name»).
    /// </summary>
    [CommandHandler(typeof(ClientCommandHandler))]
    public class BeltCommand : ICommand
    {
        public string Command => "belt";

        public string[] Aliases => Array.Empty<string>();

        public string Description => "Надеть или снять пояс-самоделку (.belt)";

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
                response = "Только живой игрок может пользоваться поясом.";
                return false;
            }

            // Пояс уже надет -> снятие.
            if (BeltManager.HasBelt(player))
            {
                if (!BeltManager.TryUnequip(player, out string unequipError))
                {
                    response = unequipError;
                    return false;
                }

                response = "Пояс снят. Осколочная граната возвращена в инвентарь.";
                player.SendHint("Пояс снят", 3f);
                return true;
            }

            // Пояса нет -> надевание.
            Item held = player.CurrentItem;
            if (held == null || held.Type != ItemType.GrenadeHE)
            {
                response = "Сначала возьмите обычную осколочную гранату в активную руку. "
                    + "Светошумовая граната или другой предмет не подходят и не расходуются.";
                return false;
            }

            if (!BeltManager.TryEquip(player, out string equipError))
            {
                response = "Не удалось надеть пояс: " + equipError + " Граната не потрачена.";
                return false;
            }

            response = "Пояс надет! Повторный ввод .belt снимет пояс и вернёт гранату. "
                + ".det — немедленный подрыв.";
            player.SendHint("Пояс надет", 3f);
            return true;
        }
    }
}
