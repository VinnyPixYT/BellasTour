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

        [HarmonyPatch("GotoBellState")]
        [HarmonyPrefix]
        private static bool GotoBellStatePrefix(EnemyTricycle __instance)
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

            if (!CanStartFromState(__instance.currentState))
            {
                return true;
            }

            PlayerAvatar target = FindTouchingPlayer(__instance);
            if (target == null)
            {
                return true;
            }

            int targetViewId = target.photonView != null ? target.photonView.ViewID : 0;
            if (targetViewId > 0 && TourController.AnyActiveRider(targetViewId))
            {
                return false;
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

        private static bool CanStartFromState(EnemyTricycle.State state)
        {
            switch (state)
            {
                case EnemyTricycle.State.Spawn:
                case EnemyTricycle.State.BellRing:
                case EnemyTricycle.State.BellRing2:
                case EnemyTricycle.State.BellRing3:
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

        private static PlayerAvatar FindTouchingPlayer(EnemyTricycle tricycle)
        {
            PlayerAvatar blocked = ReflectionHelper.GetField<PlayerAvatar>(tricycle, "isBlockedByPlayerAvatar");
            if (IsUsable(blocked))
            {
                return blocked;
            }

            Enemy enemy = tricycle.GetComponent<Enemy>();
            EnemyRigidbody enemyRigidbody = ReflectionHelper.GetField<EnemyRigidbody>(enemy, "Rigidbody");
            PlayerAvatar grabbed = ReflectionHelper.GetField<PlayerAvatar>(enemyRigidbody, "onGrabbedPlayerAvatar");
            if (IsUsable(grabbed))
            {
                return grabbed;
            }

            Transform center = enemy != null && enemy.CenterTransform != null ? enemy.CenterTransform : tricycle.transform;
            PlayerAvatar nearby = SemiFunc.PlayerGetNearestPlayerAvatarWithinRange(4.5f, center.position, false);
            return IsUsable(nearby) ? nearby : null;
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
