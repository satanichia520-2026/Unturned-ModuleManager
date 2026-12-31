using SDG.Framework.Modules;
using SDG.Unturned;
using UnityEngine;

namespace ModuleManager
{
    public sealed class ModuleManagerModule : IModuleNexus
    {
        public const string ModuleName = "ModuleManager";
        public const string ModuleVersion = "1.1.0";
        public const string ModuleAuthor = "ChenXY";

        private GameObject runnerObject;

        public void initialize()
        {
            if (Dedicator.isStandaloneDedicatedServer || Application.isBatchMode)
            {
                return;
            }

            if (runnerObject != null)
            {
                return;
            }

            runnerObject = new GameObject("ModuleManagerRunner");
            Object.DontDestroyOnLoad(runnerObject);
            runnerObject.AddComponent<ModuleManagerBehaviour>();

            UnturnedLog.info($"[ModuleManager] v{ModuleVersion} by {ModuleAuthor} initialized.");
        }

        public void shutdown()
        {
            if (runnerObject != null)
            {
                Object.Destroy(runnerObject);
                runnerObject = null;
            }

            UnturnedLog.info("[ModuleManager] Shut down.");
        }
    }
}
