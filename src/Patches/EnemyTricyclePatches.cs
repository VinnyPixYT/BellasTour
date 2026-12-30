using BellasTour.Tour;
using BellasTour.Util;
using HarmonyLib;
using UnityEngine;

namespace BellasTour.Patches
{
    [HarmonyPatch(typeof(EnemyTricycle))]
    internal static class EnemyTricyclePatches
    {
        [HarmonyPatch("Awake")]
        [HarmonyPostfix]
        private static void AwakePostfix(EnemyTricycle __instance)
        {
            if (__instance.GetComponent<TourController>() == null)
            {
                __instance.gameObject.AddComponent<TourController>();
            }
        }

        [HarmonyPatch("OnHurt")]
        [HarmonyPrefix]
        private static bool OnHurtPrefix(EnemyTricycle __instance)
        {
            TourController tour = __instance.GetComponent<TourController>();
            if (tour != null && tour.Phase != TourPhase.None)
            {
                return false;
            }

            if (!BellasTourPlugin.Settings.Enabled.Value || !SemiFunc.IsMasterClientOrSingleplayer())
            {
                return true;
            }

            if (!CanStartFromTap(__instance.currentState))
            {
                return true;
            }

            PlayerAvatar target = FindTappingPlayer(__instance);
            if (target == null)
            {
                return true;
            }

            int targetViewId = target.photonView != null ? target.photonView.ViewID : 0;
            if (targetViewId > 0 && TourController.AnyActiveRider(targetViewId))
            {
                return true;
            }

            if (tour == null)
            {
                tour = __instance.gameObject.AddComponent<TourController>();
            }

            tour.BeginTour(target);
            return false;
        }

        [HarmonyPatch("SetState")]
        [HarmonyPrefix]
        private static bool SetStatePrefix(EnemyTricycle __instance, EnemyTricycle.State newState)
        {
            TourController tour = __instance.GetComponent<TourController>();
            return tour == null || tour.AllowsNativeStateChange(newState);
        }

        [HarmonyPatch("SetStateRPC")]
        [HarmonyPostfix]
        private static void SetStateRPCPostfix(EnemyTricycle __instance, int newStateInt)
        {
            TourController tour = __instance.GetComponent<TourController>();
            tour?.HandleNativeStateApplied((EnemyTricycle.State)newStateInt);
        }

        private static bool CanStartFromTap(EnemyTricycle.State state)
        {
            switch (state)
            {
                case EnemyTricycle.State.Spawn:
                case EnemyTricycle.State.StateBeforeAttack:
                case EnemyTricycle.State.AttackTell:
                case EnemyTricycle.State.AttackTellShort:
                case EnemyTricycle.State.Attack:
                case EnemyTricycle.State.AttackShort:
                case EnemyTricycle.State.AttackDive:
                case EnemyTricycle.State.Stun:
                case EnemyTricycle.State.TeleportOut:
                case EnemyTricycle.State.TeleportIn:
                case EnemyTricycle.State.Despawn:
                    return false;
                default:
                    return true;
            }
        }

        private static PlayerAvatar FindTappingPlayer(EnemyTricycle tricycle)
        {
            Enemy enemy = tricycle.GetComponent<Enemy>();
            Transform center = enemy != null && enemy.CenterTransform != null ? enemy.CenterTransform : tricycle.transform;
            float range = Mathf.Clamp(BellasTourPlugin.Settings.TapRange.Value, 1f, 8f);
            PlayerAvatar nearby = SemiFunc.PlayerGetNearestPlayerAvatarWithinRange(range, center.position, false);
            if (!IsUsable(nearby))
            {
                return null;
            }

            if (Mathf.Abs(nearby.transform.position.y - center.position.y) > 2.8f)
            {
                return null;
            }

            return nearby;
        }

        private static bool IsUsable(PlayerAvatar player)
        {
            if (player == null || !player.gameObject.activeInHierarchy || player.photonView == null)
            {
                return false;
            }

            if (ReflectionHelper.GetField<bool>(player, "isDisabled"))
            {
                return false;
            }

            PlayerHealth health = player.playerHealth;
            return health == null || ReflectionHelper.GetField<int>(health, "health") > 0;
        }
    }
}
