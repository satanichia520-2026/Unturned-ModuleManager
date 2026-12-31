using System;
using System.Collections.Generic;
using SDG.Framework.Modules;
using SDG.Unturned;
using UnityEngine;

namespace ModuleManager
{
    /// <summary>
    /// Native-styled Main Menu screen shell: owns the Main Menu entry button (including dynamic Workshop
    /// alignment &amp; Item Store nudge), header + Workshop Reload controls, left Managed Module list,
    /// and hosts <see cref="ConfigEditorPanel"/> on the right.
    /// </summary>
    internal sealed class ModuleManagerScreen
    {
        private readonly UnturnedRuntimeBridge bridge;
        private readonly WorkshopReloadCoordinator reloadCoordinator;
        private readonly SleekFullscreenBox dashboardContainer;
        private readonly SleekFullscreenBox menuRootContainer;

        private readonly SleekButtonIcon menuEntryButton;
        private readonly SleekFullscreenBox container;

        private readonly ISleekLabel headerSubtitleLabel;
        private readonly ISleekButton reloadWorkshopButton;
        private readonly ISleekScrollView moduleListScrollView;
        private readonly ConfigEditorPanel configEditorPanel;

        private int selectedModuleIndex = -1;

        public bool Active { get; private set; }
        public bool IsPickerOpen => configEditorPanel != null && configEditorPanel.IsPickerOpen;
        public bool IsAlive =>
            bridge.IsElementAlive(container)
            && bridge.IsElementAlive(menuEntryButton)
            && bridge.IsElementAlive(dashboardContainer)
            && bridge.IsElementAlive(menuRootContainer);

        public ModuleManagerScreen(
            UnturnedRuntimeBridge bridge,
            WorkshopReloadCoordinator reloadCoordinator,
            SleekFullscreenBox dashboardContainer,
            SleekFullscreenBox menuRootContainer)
        {
            this.bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            this.reloadCoordinator = reloadCoordinator ?? throw new ArgumentNullException(nameof(reloadCoordinator));
            this.dashboardContainer = dashboardContainer ?? throw new ArgumentNullException(nameof(dashboardContainer));
            this.menuRootContainer = menuRootContainer ?? throw new ArgumentNullException(nameof(menuRootContainer));

            LocaleContext locale = ModuleLocalization.Current();
            Texture2D iconTexture = this.bridge.TryLoadDashboardIcon("Workshop");

            menuEntryButton = new SleekButtonIcon(iconTexture);
            menuEntryButton.PositionOffset_Y = 410;
            menuEntryButton.PositionScale_Y = 0f;
            menuEntryButton.SizeOffset_X = 200;
            menuEntryButton.SizeOffset_Y = 50;
            menuEntryButton.text = locale.T("Module 管理", "Modules");
            menuEntryButton.tooltip = locale.T(
                "管理本地 Module（热启停、修改配置、重载创意工坊；仅主界面可用）",
                "Manage local Modules (hot-toggle, edit configs, reload Workshop; Main Menu only)");
            menuEntryButton.fontSize = ESleekFontSize.Medium;
            menuEntryButton.iconColor = ESleekTint.FOREGROUND;
            menuEntryButton.onClickedButton += OnClickedOpenManager;
            this.dashboardContainer.AddChild(menuEntryButton);

            container = new SleekFullscreenBox();
            container.PositionOffset_X = 10;
            container.PositionOffset_Y = 10;
            container.PositionScale_Y = 1f;
            container.SizeOffset_X = -20;
            container.SizeOffset_Y = -20;
            container.SizeScale_X = 1f;
            container.SizeScale_Y = 1f;
            this.menuRootContainer.AddChild(container);
            Active = false;

            ISleekBox headerBox = Glazier.Get().CreateBox();
            headerBox.SizeScale_X = 1f;
            headerBox.SizeOffset_Y = 64;
            container.AddChild(headerBox);

            ISleekLabel headerTitle = Glazier.Get().CreateLabel();
            headerTitle.PositionOffset_X = 12;
            headerTitle.PositionOffset_Y = 4;
            headerTitle.SizeScale_X = 1f;
            headerTitle.SizeOffset_X = -290;
            headerTitle.SizeOffset_Y = 30;
            headerTitle.TextAlignment = TextAnchor.MiddleLeft;
            headerTitle.FontSize = ESleekFontSize.Medium;
            headerTitle.Text = locale.T("Module 管理", "Module Manager");
            headerBox.AddChild(headerTitle);

            headerSubtitleLabel = Glazier.Get().CreateLabel();
            headerSubtitleLabel.PositionOffset_X = 12;
            headerSubtitleLabel.PositionOffset_Y = 34;
            headerSubtitleLabel.SizeScale_X = 1f;
            headerSubtitleLabel.SizeOffset_X = -290;
            headerSubtitleLabel.SizeOffset_Y = 24;
            headerSubtitleLabel.TextAlignment = TextAnchor.MiddleLeft;
            headerSubtitleLabel.FontSize = ESleekFontSize.Small;
            headerSubtitleLabel.FontStyle = FontStyle.Italic;
            headerSubtitleLabel.TextColor = new SleekColor(ESleekTint.FONT, 0.7f);
            headerBox.AddChild(headerSubtitleLabel);

            reloadWorkshopButton = Glazier.Get().CreateButton();
            reloadWorkshopButton.PositionScale_X = 1f;
            reloadWorkshopButton.PositionOffset_X = -270;
            reloadWorkshopButton.PositionOffset_Y = 15;
            reloadWorkshopButton.SizeOffset_X = 150;
            reloadWorkshopButton.SizeOffset_Y = 34;
            reloadWorkshopButton.TooltipText = locale.T(
                "同步 Steam 订阅并在主界面重新加载全部创意工坊物品与地图，无需重启游戏",
                "Sync Steam subscriptions and reload enabled Workshop items & maps without restarting");
            reloadWorkshopButton.OnClicked += OnClickedReloadWorkshop;
            headerBox.AddChild(reloadWorkshopButton);

            ISleekButton refreshButton = Glazier.Get().CreateButton();
            refreshButton.PositionScale_X = 1f;
            refreshButton.PositionOffset_X = -110;
            refreshButton.PositionOffset_Y = 15;
            refreshButton.SizeOffset_X = 100;
            refreshButton.SizeOffset_Y = 34;
            refreshButton.Text = locale.T("刷新列表", "Refresh");
            refreshButton.OnClicked += OnClickedRefresh;
            headerBox.AddChild(refreshButton);

            ISleekElement leftColumn = Glazier.Get().CreateFrame();
            leftColumn.PositionOffset_Y = 76;
            leftColumn.SizeScale_X = 0.40f;
            leftColumn.SizeScale_Y = 1f;
            leftColumn.SizeOffset_X = -7;
            leftColumn.SizeOffset_Y = -138;
            container.AddChild(leftColumn);

            ISleekBox leftHeaderBox = Glazier.Get().CreateBox();
            leftHeaderBox.SizeScale_X = 1f;
            leftHeaderBox.SizeOffset_Y = 36;
            leftHeaderBox.FontSize = ESleekFontSize.Medium;
            leftHeaderBox.Text = locale.T("已安装的 Module", "Installed Modules");
            leftColumn.AddChild(leftHeaderBox);

            moduleListScrollView = Glazier.Get().CreateScrollView();
            moduleListScrollView.PositionOffset_Y = 46;
            moduleListScrollView.SizeScale_X = 1f;
            moduleListScrollView.SizeScale_Y = 1f;
            moduleListScrollView.SizeOffset_Y = -46;
            moduleListScrollView.ScaleContentToWidth = true;
            leftColumn.AddChild(moduleListScrollView);

            configEditorPanel = new ConfigEditorPanel(
                this.bridge,
                container,
                (modIdx, activeLocale) => this.bridge.TryHotReloadModule(modIdx, activeLocale));

            Texture2D exitIcon = this.bridge.TryLoadDashboardIcon("Exit");
            SleekButtonIcon backButton = new SleekButtonIcon(exitIcon);
            backButton.PositionOffset_Y = -50;
            backButton.PositionScale_Y = 1f;
            backButton.SizeOffset_X = 200;
            backButton.SizeOffset_Y = 50;
            backButton.text = MenuDashboardUI.localization != null
                ? MenuDashboardUI.localization.format("BackButtonText")
                : locale.T("返回", "Back");
            backButton.tooltip = MenuDashboardUI.localization != null
                ? MenuDashboardUI.localization.format("BackButtonTooltip")
                : locale.T("返回主界面", "Return to Main Menu");
            backButton.onClickedButton += OnClickedBack;
            backButton.fontSize = ESleekFontSize.Medium;
            backButton.iconColor = ESleekTint.FOREGROUND;
            container.AddChild(backButton);

            this.reloadCoordinator.StatusChanged += OnWorkshopReloadStatusChanged;
            this.reloadCoordinator.Completed += OnWorkshopReloadCompleted;
            SyncReloadButtonState();
            SyncMenuEntryButtonPosition();
        }

        public void Open()
        {
            if (Active || !IsAlive)
            {
                return;
            }

            Active = true;
            ClosePicker();
            RefreshModuleList(resetConfigTab: false);
            SyncReloadButtonState();
            container.AnimateIntoView();
        }

        public void Close()
        {
            if (!Active)
            {
                return;
            }

            Active = false;
            ClosePicker();
            if (bridge.IsElementAlive(container))
            {
                container.AnimateOutOfView(0, 1);
            }

            if (MenuUI.window != null)
            {
                MenuDashboardUI.open();
                MenuTitleUI.open();
            }
        }

        public void ClosePicker()
        {
            configEditorPanel?.ClosePicker();
        }

        /// <summary>
        /// Dynamically keeps the Module Manager button directly under Workshop (workshopButton.Y + Height + 10)
        /// and nudges any other overlapping button (such as the dynamic Item Store promo button) down by 60px.
        /// </summary>
        public void SyncMenuEntryButtonPosition()
        {
            if (!bridge.IsElementAlive(dashboardContainer) || !bridge.IsElementAlive(menuEntryButton))
            {
                return;
            }

            float targetY = 410f;
            ISleekElement workshopBtn = bridge.TryGetWorkshopButton();
            if (workshopBtn != null)
            {
                targetY = workshopBtn.PositionOffset_Y + workshopBtn.SizeOffset_Y + 10f;
            }

            if (!Mathf.Approximately(menuEntryButton.PositionOffset_Y, targetY))
            {
                menuEntryButton.PositionOffset_Y = targetY;
            }

            int ourIndex = dashboardContainer.FindIndexOfChild(menuEntryButton);
            int childCount = dashboardContainer.GetChildCount();
            for (int i = 0; i < childCount; i++)
            {
                if (i == ourIndex)
                {
                    continue;
                }

                ISleekElement child = dashboardContainer.GetChildAtIndex(i);
                if (child == null)
                {
                    continue;
                }

                if (Mathf.Approximately(child.PositionScale_Y, 0f)
                    && Mathf.Approximately(child.PositionOffset_X, 0f)
                    && Mathf.Approximately(child.PositionOffset_Y, targetY)
                    && Mathf.Approximately(child.SizeOffset_X, 200f))
                {
                    child.PositionOffset_Y = targetY + 60f;
                }
            }
        }

        public void Dispose()
        {
            reloadCoordinator.StatusChanged -= OnWorkshopReloadStatusChanged;
            reloadCoordinator.Completed -= OnWorkshopReloadCompleted;

            if (Active)
            {
                Active = false;
                if (MenuUI.window != null)
                {
                    MenuDashboardUI.open();
                    MenuTitleUI.open();
                }
            }

            ClosePicker();

            if (bridge.IsElementAlive(dashboardContainer) && bridge.IsElementAlive(menuEntryButton))
            {
                try
                {
                    dashboardContainer.RemoveChild(menuEntryButton);
                }
                catch
                {
                    // Ignore if already destroyed during scene transition.
                }
            }

            if (bridge.IsElementAlive(menuRootContainer) && bridge.IsElementAlive(container))
            {
                try
                {
                    menuRootContainer.RemoveChild(container);
                }
                catch
                {
                    // Ignore if already destroyed during scene transition.
                }
            }
        }

        private void OnClickedOpenManager(ISleekElement button)
        {
            if (!IsAlive)
            {
                return;
            }

            MenuDashboardUI.close();
            MenuTitleUI.close();
            Open();
        }

        private void OnClickedBack(ISleekElement button)
        {
            if (IsPickerOpen)
            {
                ClosePicker();
                return;
            }

            Close();
        }

        private void OnClickedRefresh(ISleekElement button)
        {
            LocaleContext locale = ModuleLocalization.Current();
            ClosePicker();
            RefreshModuleList(resetConfigTab: false);
            configEditorPanel.SetStatus(locale.T(
                "已刷新模块与配置列表。",
                "Refreshed modules and configuration files."), isError: false);
        }

        private void OnClickedReloadWorkshop(ISleekElement button)
        {
            LocaleContext locale = ModuleLocalization.Current();
            ClosePicker();

            if (!reloadCoordinator.TryBegin(locale, out string immediateMessage))
            {
                if (!string.IsNullOrEmpty(immediateMessage))
                {
                    configEditorPanel.SetStatus(immediateMessage, isError: !reloadCoordinator.IsReloading);
                }

                SyncReloadButtonState();
                return;
            }

            SyncReloadButtonState();
        }

        private void OnWorkshopReloadStatusChanged(string message)
        {
            if (!IsAlive)
            {
                return;
            }

            SyncReloadButtonState();
            if (!string.IsNullOrEmpty(message))
            {
                configEditorPanel.SetStatus(message, isError: false);
            }
        }

        private void OnWorkshopReloadCompleted(bool success, string message)
        {
            if (!IsAlive)
            {
                return;
            }

            SyncReloadButtonState();
            configEditorPanel.SetStatus(message, isError: !success);
        }

        private void SyncReloadButtonState()
        {
            if (!bridge.IsElementAlive(reloadWorkshopButton))
            {
                return;
            }

            LocaleContext locale = ModuleLocalization.Current();
            if (reloadCoordinator.IsReloading)
            {
                reloadWorkshopButton.IsClickable = false;
                reloadWorkshopButton.Text = locale.T("重载中...", "Reloading...");
                if (!string.IsNullOrEmpty(reloadCoordinator.CurrentStatusText))
                {
                    configEditorPanel.SetStatus(reloadCoordinator.CurrentStatusText, isError: false);
                }
            }
            else
            {
                reloadWorkshopButton.IsClickable = true;
                reloadWorkshopButton.Text = locale.T("重载创意工坊", "Reload Workshop");
            }
        }

        private void RefreshModuleList(bool resetConfigTab)
        {
            moduleListScrollView.RemoveAllChildren();
            LocaleContext locale = ModuleLocalization.Current();

            List<Module> modules = bridge.GetInstalledModules();
            int totalCount = modules != null ? modules.Count : 0;
            int enabledCount = 0;

            if (modules != null)
            {
                for (int i = 0; i < modules.Count; i++)
                {
                    if (modules[i] != null && modules[i].isEnabled)
                    {
                        enabledCount++;
                    }
                }
            }

            headerSubtitleLabel.Text = locale.T(
                $"已发现 {totalCount} 个 Module（已启用 {enabledCount} 个）· 仅主界面可用",
                $"Found {totalCount} Module(s) ({enabledCount} enabled) · Main Menu only");

            if (modules == null || modules.Count == 0)
            {
                ISleekBox emptyBox = Glazier.Get().CreateBox();
                emptyBox.SizeScale_X = 1f;
                emptyBox.SizeOffset_Y = 50;
                emptyBox.Text = locale.T("未检测到任何 Module。", "No Modules detected.");
                moduleListScrollView.AddChild(emptyBox);
                moduleListScrollView.ContentSizeOffset = new Vector2(0f, 50f);
                selectedModuleIndex = -1;
                configEditorPanel.ClearSelection();
                return;
            }

            if (selectedModuleIndex < 0 || selectedModuleIndex >= modules.Count)
            {
                selectedModuleIndex = bridge.FindPreferredInitialModuleIndex(modules);
            }

            const float cardHeight = 68f;
            const float cardGap = 12f;

            for (int index = 0; index < modules.Count; index++)
            {
                Module module = modules[index];
                if (module == null || module.config == null)
                {
                    continue;
                }

                int capturedIndex = index;
                bool isSelf = string.Equals(module.config.Name, ModuleManagerModule.ModuleName, StringComparison.OrdinalIgnoreCase);
                bool isSelected = index == selectedModuleIndex;
                bool isEnabled = module.isEnabled;

                ISleekBox card = Glazier.Get().CreateBox();
                card.PositionOffset_Y = index * (cardHeight + cardGap);
                card.SizeScale_X = 1f;
                card.SizeOffset_Y = cardHeight;
                moduleListScrollView.AddChild(card);

                ISleekLabel nameLabel = Glazier.Get().CreateLabel();
                nameLabel.PositionOffset_X = 12;
                nameLabel.PositionOffset_Y = 6;
                nameLabel.SizeScale_X = 1f;
                nameLabel.SizeOffset_X = -182;
                nameLabel.SizeOffset_Y = 28;
                nameLabel.TextAlignment = TextAnchor.MiddleLeft;
                nameLabel.FontSize = ESleekFontSize.Medium;
                nameLabel.Text = isSelected
                    ? $"▶ {module.config.Name}  v{module.config.Version}"
                    : $"{module.config.Name}  v{module.config.Version}";
                card.AddChild(nameLabel);

                ISleekLabel stateLabel = Glazier.Get().CreateLabel();
                stateLabel.PositionOffset_X = 12;
                stateLabel.PositionOffset_Y = 36;
                stateLabel.SizeScale_X = 1f;
                stateLabel.SizeOffset_X = -182;
                stateLabel.SizeOffset_Y = 24;
                stateLabel.TextAlignment = TextAnchor.MiddleLeft;
                stateLabel.FontSize = ESleekFontSize.Small;

                string author = bridge.ResolveModuleAuthor(module);
                string statusText = isEnabled
                    ? locale.T("● 已启用", "● Enabled")
                    : locale.T("○ 已停用", "○ Disabled");
                if (isSelf)
                {
                    statusText += locale.T("（管理器本体）", " (Manager)");
                }
                if (!string.IsNullOrEmpty(author))
                {
                    statusText += locale.T($" · 作者: {author}", $" · by {author}");
                }

                stateLabel.Text = statusText;
                stateLabel.TextColor = isEnabled
                    ? new SleekColor(ESleekTint.FONT)
                    : new SleekColor(ESleekTint.FONT, 0.5f);
                card.AddChild(stateLabel);

                ISleekButton selectButton = Glazier.Get().CreateButton();
                selectButton.PositionScale_X = 1f;
                selectButton.PositionOffset_X = -164;
                selectButton.PositionOffset_Y = 17;
                selectButton.SizeOffset_X = 72;
                selectButton.SizeOffset_Y = 34;
                selectButton.Text = isSelected
                    ? locale.T("已选中", "Active")
                    : locale.T("配置", "Config");
                selectButton.IsClickable = !isSelected;
                selectButton.OnClicked += _ =>
                {
                    ClosePicker();
                    selectedModuleIndex = capturedIndex;
                    RefreshModuleList(resetConfigTab: true);
                };
                card.AddChild(selectButton);

                ISleekButton toggleButton = Glazier.Get().CreateButton();
                toggleButton.PositionScale_X = 1f;
                toggleButton.PositionOffset_X = -82;
                toggleButton.PositionOffset_Y = 17;
                toggleButton.SizeOffset_X = 72;
                toggleButton.SizeOffset_Y = 34;
                if (isSelf)
                {
                    toggleButton.Text = locale.T("本体", "Self");
                    toggleButton.TooltipText = locale.T(
                        "管理器本体不能在此关闭，防止当前页面消失",
                        "ModuleManager cannot be disabled from inside its own UI");
                    toggleButton.IsClickable = false;
                }
                else
                {
                    toggleButton.Text = isEnabled
                        ? locale.T("停用", "Disable")
                        : locale.T("启用", "Enable");
                    toggleButton.TooltipText = isEnabled
                        ? locale.T(
                            "热停用该 Module（立即调用 shutdown 并写入 .module）",
                            "Disable this Module immediately (runs shutdown and saves .module)")
                        : locale.T(
                            "热启用该 Module（立即加载并调用 initialize 并写入 .module）",
                            "Enable this Module immediately (loads, runs initialize, and saves .module)");
                    toggleButton.OnClicked += _ => OnToggleModule(capturedIndex);
                }
                card.AddChild(toggleButton);
            }

            float totalHeight = (modules.Count * (cardHeight + cardGap)) - cardGap;
            moduleListScrollView.ContentSizeOffset = new Vector2(0f, Mathf.Max(0f, totalHeight));

            Module selected = selectedModuleIndex >= 0 && selectedModuleIndex < modules.Count
                ? modules[selectedModuleIndex]
                : null;
            configEditorPanel.ShowModule(selectedModuleIndex, selected, resetConfigTab);
        }

        private void OnToggleModule(int index)
        {
            LocaleContext locale = ModuleLocalization.Current();
            bool ok = bridge.TryToggleModule(index, locale, out string message);
            if (ok)
            {
                RefreshModuleList(resetConfigTab: false);
            }

            configEditorPanel.SetStatus(message, isError: !ok);
        }
    }
}
