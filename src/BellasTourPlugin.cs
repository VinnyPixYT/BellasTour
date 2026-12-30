using BellasTour.Configuration;
using BellasTour.Patches;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace BellasTour
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class BellasTourPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "VinnyPixYT.BellasTour";
        public const string PluginName = "Bella's Tour";
        public const string PluginVersion = "1.0.0";

        internal static ManualLogSource Log { get; private set; }
        internal static TourConfig Settings { get; private set; }

        private Harmony _harmony;

        private void Awake()
        {
            Log = Logger;
            Settings = new TourConfig(Config);

            _harmony = new Harmony(PluginGuid);
            _harmony.PatchAll(typeof(EnemyTricyclePatches));

            Log.LogInfo($"{PluginName} {PluginVersion} loaded.");
        }

        private void OnDestroy()
        {
            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }
        }
    }
}
