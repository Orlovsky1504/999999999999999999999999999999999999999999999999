using UnityEngine;
using PlayerRoles.FirstPersonControl;

namespace ExplosiveBelt
{
    /// <summary>
    /// Поиск кости hip (таз) у персонажа. Путь проверен на SLWardrobe
    /// (ChochoZagorski/SLWardrobe, BoneMappings.cs): свойство Animator у ReferenceHub
    /// в рантайме недоступно, надёжно — GetComponentInChildren&lt;Animator&gt;(true).
    /// </summary>
    internal static class BoneResolver
    {
        /// <summary>
        /// Возвращает Transform кости HumanBodyBones.Hips или null
        /// (не-гуманоидная роль / персонаж без модели).
        /// </summary>
        public static Transform GetHipBone(ReferenceHub hub)
        {
            if (hub == null)
                return null;

            try
            {
                IFpcRole fpc = hub.roleManager.CurrentRole as IFpcRole;
                if (fpc == null || fpc.FpcModule == null)
                    return null;

                Animator animator = hub.gameObject.GetComponentInChildren<Animator>(true);
                if (animator == null || !animator.isHuman)
                    return null;

                return animator.GetBoneTransform(HumanBodyBones.Hips);
            }
            catch
            {
                return null;
            }
        }
    }
}
