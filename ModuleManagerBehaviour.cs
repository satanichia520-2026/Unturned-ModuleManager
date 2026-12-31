using System;
using SDG.Unturned;
using UnityEngine;

namespace ModuleManager
{
    /// <summary>
    /// Thin Unity MonoBehaviour lifecycle host: drives <see cref="WorkshopReloadCoordinator"/> ticks,
    /// attaches/detaches <see cref="ModuleManagerScreen"/> across Main Menu rebuilds, routes Escape,
    /// and guarantees flag restoration on teardown.
    /// </summary>
    internal sealed class ModuleManagerBehaviour : MonoBehaviour
    {
        private UnturnedRuntimeBridge bridge;
        private WorkshopReloadCoordinator reloadCoordinator;
        private SleekFullscreenBox attachedMenuContainer;
        private ModuleManagerScreen screen;

        private void Awake()
        {
            bridge = new UnturnedRuntimeBridge();
            reloadCoordinator = new WorkshopReloadCoordinator(bridge);
        }

        private void Update()
        {
            if (bridge == null || reloadCoordinator == null)
            {
                return;
            }

            reloadCoordinator.Tick(ModuleLocalization.Current());

            if (!bridge.IsMainMenuAlive())
            {
                if (attachedMenuContainer != null || screen != null)
                {
                    DetachScreen();
                }
                return;
            }

            if (attachedMenuContainer != MenuUI.container || screen == null || !screen.IsAlive)
            {
                TryAttachToMainMenu();
            }

            if (screen != null && screen.IsAlive)
            {
                screen.SyncMenuEntryButtonPosition();
            }

            if (screen != null && screen.Active)
            {
                if (InputEx.ConsumeKeyDown(KeyCode.Escape))
                {
                    if (screen.IsPickerOpen)
                    {
                        screen.ClosePicker();
                    }
                    else
                    {
                        screen.Close();
                    }
                }
                else if (MenuDashboardUI.active)
                {
                    screen.Close();
                }
            }
        }

        private void OnDestroy()
        {
            reloadCoordinator?.AbortAndRestore();
            DetachScreen();
        }

        private void DetachScreen()
        {
            if (screen != null)
            {
                screen.Dispose();
                screen = null;
            }

            attachedMenuContainer = null;
            bridge?.IconCache.ClearReferences();
        }

        private void TryAttachToMainMenu()
        {
            try
            {
                SleekFullscreenBox dashboardContainer = bridge.TryGetDashboardContainer();
                if (dashboardContainer == null || !bridge.IsElementAlive(MenuUI.container))
                {
                    return;
                }

                if (screen != null)
                {
                    screen.Dispose();
                    screen = null;
                }

                screen = new ModuleManagerScreen(bridge, reloadCoordinator, dashboardContainer, MenuUI.container);
                attachedMenuContainer = MenuUI.container;
                UnturnedLog.info($"[ModuleManager] Attached Main Menu UI button (locale={ModuleLocalization.GetCanonicalLocale()}).");
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[ModuleManager] Failed to attach to Main Menu.");
                attachedMenuContainer = MenuUI.container;
            }
        }
    }
}
