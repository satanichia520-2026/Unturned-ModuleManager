using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using SDG.Framework.Modules;
using SDG.Provider;
using SDG.Unturned;
using Steamworks;
using UnityEngine;

namespace ModuleManager
{
    /// <summary>
    /// Scoped runtime cache for Unturned item icon textures returned by ItemTool.getIcon.
    /// Explicitly disables texture destruction on target ISleekImage controls so Unturned keeps ownership.
    /// </summary>
    internal sealed class ItemIconCache
    {
        private readonly Dictionary<ushort, Texture2D> textures = new Dictionary<ushort, Texture2D>();
        private readonly Func<ISleekElement, bool> isElementAlive;

        public ItemIconCache(Func<ISleekElement, bool> isElementAlive)
        {
            this.isElementAlive = isElementAlive ?? throw new ArgumentNullException(nameof(isElementAlive));
        }

        public void ClearReferences()
        {
            // Textures returned by ItemTool.getIcon are owned by Unturned; never call UnityEngine.Object.Destroy.
            textures.Clear();
        }

        public void RequestIcon(ItemAsset asset, ISleekImage target)
        {
            if (asset == null || target == null)
            {
                return;
            }

            target.ShouldDestroyTexture = false;

            if (textures.TryGetValue(asset.id, out Texture2D cached) && cached != null)
            {
                target.Texture = cached;
                return;
            }

            try
            {
                ItemTool.getIcon(
                    asset.id,
                    0,
                    100,
                    asset.getState(),
                    asset,
                    null,
                    string.Empty,
                    string.Empty,
                    128,
                    128,
                    false,
                    true,
                    (_, texture) =>
                    {
                        if (texture != null)
                        {
                            textures[asset.id] = texture;
                        }

                        try
                        {
                            if (isElementAlive(target))
                            {
                                target.ShouldDestroyTexture = false;
                                target.Texture = texture;
                            }
                        }
                        catch
                        {
                            // Target widget may have been removed before async icon finished rendering.
                        }
                    });
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, $"[ModuleManager] Failed to request icon for item {asset.id}");
            }
        }
    }

    /// <summary>
    /// Single consolidated Unturned/Glazier runtime adapter owning all 11 engine reflection handles,
    /// per-Type cached Glazier liveness checks, ModuleHook operations, author metadata lookup,
    /// scoped ItemIconCache, and the production IWorkshopReloadPort implementation.
    /// </summary>
    internal sealed class UnturnedRuntimeBridge : IWorkshopReloadPort
    {
        private readonly struct ElementGameObjectProbe
        {
            public readonly bool HasMember;
            public readonly Func<object, UnityEngine.Object> Getter;

            public ElementGameObjectProbe(bool hasMember, Func<object, UnityEngine.Object> getter)
            {
                HasMember = hasMember;
                Getter = getter;
            }
        }

        // Consolidated Unturned private/internal reflection handles (single audit location on game updates)
        private static readonly FieldInfo DashboardContainerField =
            typeof(MenuDashboardUI).GetField("container", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly FieldInfo WorkshopButtonField =
            typeof(MenuDashboardUI).GetField("workshopButton", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly FieldInfo SubscribedQueryHandleField =
            typeof(TempSteamworksWorkshop).GetField("subscribedQueryHandle", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly PropertyInfo HasLoadedUgcProperty =
            typeof(Assets).GetProperty("hasLoadedUgc", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly PropertyInfo HasLoadedMapsProperty =
            typeof(Assets).GetProperty("hasLoadedMaps", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly FieldInfo KnownLevelsField =
            typeof(Level).GetField("knownLevels", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly PropertyInfo WasRemovedFromKnownLevelsProperty =
            typeof(LevelInfo).GetProperty("WasRemovedFromKnownLevels", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly FieldInfo SubscriptionsEntryWidgetsField =
            typeof(MenuWorkshopSubscriptionsUI).GetField("entryWidgets", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly FieldInfo SubscriptionsModuleBoxField =
            typeof(MenuWorkshopSubscriptionsUI).GetField("moduleBox", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly Dictionary<Type, ElementGameObjectProbe> LivenessProbeCache =
            new Dictionary<Type, ElementGameObjectProbe>();

        public ItemIconCache IconCache { get; }

        public UnturnedRuntimeBridge()
        {
            IconCache = new ItemIconCache(IsElementAlive);
        }

        #region Glazier Liveness & Main Menu Access

        public bool IsElementAlive(ISleekElement element)
        {
            if (element == null)
            {
                return false;
            }

            try
            {
                object target = UnwrapElement(element);
                if (target == null)
                {
                    return false;
                }

                ElementGameObjectProbe probe = GetOrCreateLivenessProbe(target.GetType());
                if (!probe.HasMember)
                {
                    // Non-uGUI Glazier backend (e.g. IMGUI/UIToolkit) has no UnityEngine.Object backing field.
                    return true;
                }

                // Unity overrides == / != on UnityEngine.Object to evaluate true == null for destroyed objects.
                UnityEngine.Object unityObj = probe.Getter(target);
                return unityObj != null;
            }
            catch
            {
                return false;
            }
        }

        public bool IsMainMenuAlive()
        {
            // MenuUI.OnDestroy() sets MenuUI.window = null without clearing MenuUI.container.
            return MenuUI.window != null
                && MenuUI.container != null
                && IsElementAlive(MenuUI.container);
        }

        public SleekFullscreenBox TryGetDashboardContainer()
        {
            if (DashboardContainerField == null)
            {
                return null;
            }

            SleekFullscreenBox container = DashboardContainerField.GetValue(null) as SleekFullscreenBox;
            return container != null && IsElementAlive(container) ? container : null;
        }

        public ISleekElement TryGetWorkshopButton()
        {
            if (WorkshopButtonField == null)
            {
                return null;
            }

            ISleekElement btn = WorkshopButtonField.GetValue(null) as ISleekElement;
            return btn != null && IsElementAlive(btn) ? btn : null;
        }

        public Texture2D TryLoadDashboardIcon(string iconName)
        {
            try
            {
                return MenuDashboardUI.icons.load<Texture2D>(iconName);
            }
            catch
            {
                return null;
            }
        }

        public float GetFormulaMaxWidth(float rightReservePx)
        {
            return AssetCatalog.ComputeFormulaMaxWidth(
                Screen.width,
                GraphicsSettings.userInterfaceScale,
                rightReservePx);
        }

        private static object UnwrapElement(ISleekElement element)
        {
            ISleekElement root = element.AttachmentRoot;
            if (root != null)
            {
                return root;
            }

            object current = element;
            int guard = 0;
            while (current is SleekWrapper wrapper && guard++ < 8)
            {
                ISleekProxyImplementation proxy = wrapper.GetProxyImplementation();
                if (proxy == null)
                {
                    return null;
                }

                current = proxy;
            }

            return current;
        }

        private static ElementGameObjectProbe GetOrCreateLivenessProbe(Type concreteType)
        {
            if (LivenessProbeCache.TryGetValue(concreteType, out ElementGameObjectProbe cached))
            {
                return cached;
            }

            ElementGameObjectProbe created = BuildLivenessProbe(concreteType);
            LivenessProbeCache[concreteType] = created;
            return created;
        }

        private static ElementGameObjectProbe BuildLivenessProbe(Type startType)
        {
            Type type = startType;
            while (type != null && type != typeof(object))
            {
                PropertyInfo prop = type.GetProperty(
                    "gameObject",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (prop != null && prop.GetIndexParameters().Length == 0)
                {
                    PropertyInfo capturedProp = prop;
                    return new ElementGameObjectProbe(true, obj => capturedProp.GetValue(obj, null) as UnityEngine.Object);
                }

                FieldInfo field = type.GetField(
                        "<gameObject>k__BackingField",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                    ?? type.GetField(
                        "gameObject",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    FieldInfo capturedField = field;
                    return new ElementGameObjectProbe(true, obj => capturedField.GetValue(obj) as UnityEngine.Object);
                }

                type = type.BaseType;
            }

            return new ElementGameObjectProbe(false, null);
        }

        #endregion

        #region ModuleHook & Author Metadata

        public List<SDG.Framework.Modules.Module> GetInstalledModules()
        {
            return ModuleHook.modules;
        }

        public int FindPreferredInitialModuleIndex(List<SDG.Framework.Modules.Module> modules)
        {
            if (modules == null || modules.Count == 0)
            {
                return -1;
            }

            for (int i = 0; i < modules.Count; i++)
            {
                if (modules[i]?.config != null
                    && !string.Equals(modules[i].config.Name, ModuleManagerModule.ModuleName, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return 0;
        }

        public string ResolveModuleAuthor(SDG.Framework.Modules.Module module)
        {
            if (module == null || module.config == null)
            {
                return string.Empty;
            }

            try
            {
                string fromLoaded = ReadAuthorFromAssemblies(module.assemblies);
                if (!string.IsNullOrEmpty(fromLoaded))
                {
                    return fromLoaded;
                }

                if (module.config.Assemblies != null && !string.IsNullOrEmpty(module.config.DirectoryPath))
                {
                    for (int i = 0; i < module.config.Assemblies.Count; i++)
                    {
                        string relPath = module.config.Assemblies[i]?.Path;
                        if (string.IsNullOrEmpty(relPath))
                        {
                            continue;
                        }

                        string fullPath = module.config.DirectoryPath + relPath;
                        string fromPe = TryReadAuthorFromPeFile(fullPath);
                        if (!string.IsNullOrEmpty(fromPe))
                        {
                            return fromPe;
                        }
                    }
                }
            }
            catch
            {
                // Non-critical metadata lookup; ignore if assembly or file cannot be inspected.
            }

            return string.Empty;
        }

        public static string ReadAuthorFromAssemblies(Assembly[] assemblies)
        {
            if (assemblies == null)
            {
                return string.Empty;
            }

            for (int i = 0; i < assemblies.Length; i++)
            {
                Assembly asm = assemblies[i];
                if (asm == null)
                {
                    continue;
                }

                object[] metaAttrs = asm.GetCustomAttributes(typeof(AssemblyMetadataAttribute), inherit: false);
                for (int m = 0; m < metaAttrs.Length; m++)
                {
                    if (metaAttrs[m] is AssemblyMetadataAttribute meta
                        && string.Equals(meta.Key, "Author", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(meta.Value))
                    {
                        return meta.Value.Trim();
                    }
                }

                object[] companyAttrs = asm.GetCustomAttributes(typeof(AssemblyCompanyAttribute), inherit: false);
                if (companyAttrs.Length > 0
                    && companyAttrs[0] is AssemblyCompanyAttribute company
                    && !string.IsNullOrWhiteSpace(company.Company))
                {
                    return company.Company.Trim();
                }
            }

            return string.Empty;
        }

        public static string TryReadAuthorFromPeFile(string assemblyPath)
        {
            if (string.IsNullOrEmpty(assemblyPath) || !File.Exists(assemblyPath))
            {
                return string.Empty;
            }

            try
            {
                FileVersionInfo info = FileVersionInfo.GetVersionInfo(assemblyPath);
                if (!string.IsNullOrWhiteSpace(info.CompanyName))
                {
                    return info.CompanyName.Trim();
                }
            }
            catch
            {
                // Ignore invalid or unreadable PE headers.
            }

            return string.Empty;
        }

        public bool TryToggleModule(int index, LocaleContext locale, out string statusMessage)
        {
            LocaleContext active = locale ?? LocaleContext.English;
            List<SDG.Framework.Modules.Module> modules = ModuleHook.modules;
            if (modules == null || index < 0 || index >= modules.Count)
            {
                statusMessage = active.T("无效的 Module 索引。", "Invalid Module index.");
                return false;
            }

            SDG.Framework.Modules.Module target = modules[index];
            string moduleName = target?.config?.Name ?? $"#{index}";

            try
            {
                ModuleHook.toggleModuleEnabled(index);
                bool nowEnabled = target != null && target.isEnabled;
                statusMessage = nowEnabled
                    ? active.T($"已热启用 {moduleName}", $"Enabled {moduleName}")
                    : active.T($"已热停用 {moduleName}", $"Disabled {moduleName}");
                return true;
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, $"[ModuleManager] Failed to toggle module {moduleName}");
                statusMessage = active.T(
                    $"切换 {moduleName} 失败: {ex.Message}",
                    $"Failed to toggle {moduleName}: {ex.Message}");
                return false;
            }
        }

        public string TryHotReloadModule(int index, LocaleContext locale)
        {
            LocaleContext active = locale ?? LocaleContext.English;
            List<SDG.Framework.Modules.Module> modules = ModuleHook.modules;
            if (modules == null || index < 0 || index >= modules.Count)
            {
                return string.Empty;
            }

            SDG.Framework.Modules.Module module = modules[index];
            if (module == null || module.config == null || !module.isEnabled)
            {
                return active.T("（该模块当前处于停用状态）", " (module currently disabled)");
            }

            if (string.Equals(module.config.Name, ModuleManagerModule.ModuleName, StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }

            try
            {
                module.isEnabled = false;
                module.isEnabled = true;
                UnturnedLog.info($"[ModuleManager] Hot-reloaded module: {module.config.Name}");
                return active.T(
                    $"，并已热重载 {module.config.Name}",
                    $" and hot-reloaded {module.config.Name}");
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, $"[ModuleManager] Failed to hot-reload {module.config.Name}");
                return active.T(
                    $"（热重载失败: {ex.Message}）",
                    $" (hot-reload failed: {ex.Message})");
            }
        }

        #endregion

        #region Asset Lookup for Picker

        public ItemAsset FindItemAsset(string rawToken)
        {
            if (AssetTokenCodec.TryParseItemId(rawToken, out ushort id))
            {
                return Assets.find(EAssetType.ITEM, id) as ItemAsset;
            }

            return null;
        }

        public ItemAsset FindItemAsset(ushort itemId)
        {
            return itemId > 0 ? Assets.find(EAssetType.ITEM, itemId) as ItemAsset : null;
        }

        public Blueprint FindBlueprint(string rawToken)
        {
            if (!AssetTokenCodec.TryParseBlueprintToken(rawToken, out ushort ownerId, out byte bpIndex))
            {
                return null;
            }

            return FindBlueprint(ownerId, bpIndex);
        }

        public Blueprint FindBlueprint(ushort ownerId, byte blueprintIndex)
        {
            ItemAsset owner = FindItemAsset(ownerId);
            if (owner == null || owner.blueprints == null)
            {
                return null;
            }

            for (int i = 0; i < owner.blueprints.Count; i++)
            {
                Blueprint bp = owner.blueprints[i];
                if (bp != null && bp.Index == blueprintIndex)
                {
                    return bp;
                }
            }

            return null;
        }

        public List<AssetCatalogEntry> SnapshotAssetCatalog(AssetPickerKind kind)
        {
            List<ItemAsset> allItems = new List<ItemAsset>(1024);
            Assets.find(allItems);

            if (kind == AssetPickerKind.Items)
            {
                List<AssetItemDescriptor> descriptors = new List<AssetItemDescriptor>(allItems.Count);
                for (int i = 0; i < allItems.Count; i++)
                {
                    ItemAsset item = allItems[i];
                    if (item == null)
                    {
                        continue;
                    }

                    descriptors.Add(new AssetItemDescriptor(
                        item.id,
                        item.FriendlyName,
                        item.itemName,
                        item.itemDescription));
                }

                return AssetCatalog.BuildItems(descriptors);
            }

            List<AssetBlueprintDescriptor> bpDescriptors = new List<AssetBlueprintDescriptor>(allItems.Count);
            for (int i = 0; i < allItems.Count; i++)
            {
                ItemAsset owner = allItems[i];
                if (owner == null || owner.id == 0 || owner.blueprints == null || owner.blueprints.Count == 0)
                {
                    continue;
                }

                for (int b = 0; b < owner.blueprints.Count; b++)
                {
                    Blueprint bp = owner.blueprints[b];
                    if (bp == null || bp.supplies == null || bp.outputs == null)
                    {
                        continue;
                    }

                    List<AssetIngredientDescriptor> supplies = new List<AssetIngredientDescriptor>(bp.supplies.Length);
                    for (int s = 0; s < bp.supplies.Length; s++)
                    {
                        ItemAsset sup = bp.supplies[s]?.FindItemAsset();
                        supplies.Add(new AssetIngredientDescriptor(
                            sup != null ? sup.id : (ushort)0,
                            sup != null ? sup.FriendlyName : string.Empty,
                            bp.supplies[s]?.amount ?? 0));
                    }

                    List<AssetIngredientDescriptor> outputs = new List<AssetIngredientDescriptor>(bp.outputs.Length);
                    for (int o = 0; o < bp.outputs.Length; o++)
                    {
                        ItemAsset outAsset = bp.outputs[o]?.FindItemAsset();
                        outputs.Add(new AssetIngredientDescriptor(
                            outAsset != null ? outAsset.id : (ushort)0,
                            outAsset != null ? outAsset.FriendlyName : string.Empty,
                            bp.outputs[o]?.amount ?? 0));
                    }

                    bpDescriptors.Add(new AssetBlueprintDescriptor(
                        owner.id,
                        owner.FriendlyName,
                        bp.Index,
                        supplies,
                        outputs));
                }
            }

            return AssetCatalog.BuildBlueprints(bpDescriptors);
        }

        #endregion

        #region IWorkshopReloadPort

        public float MonotonicSeconds => Time.realtimeSinceStartup;

        public bool IsAssetsLoading => Assets.isLoading;

        public void GetAssetsLoadedFlags(out bool hasLoadedUgc, out bool hasLoadedMaps)
        {
            hasLoadedUgc = Assets.hasLoadedUgc;
            hasLoadedMaps = Assets.hasLoadedMaps;
        }

        public void SetAssetsLoadedFlags(bool hasLoadedUgc, bool hasLoadedMaps)
        {
            try
            {
                HasLoadedUgcProperty?.SetValue(null, hasLoadedUgc);
                HasLoadedMapsProperty?.SetValue(null, hasLoadedMaps);
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[ModuleManager] Failed to update Assets loaded flags.");
            }
        }

        public bool StartWorkshopRefresh()
        {
            TempSteamworksWorkshop workshopService = Provider.provider?.workshopService;
            if (workshopService == null)
            {
                return false;
            }

            workshopService.refreshUGC();
            return true;
        }

        public bool IsSubscribedQueryPending
        {
            get
            {
                TempSteamworksWorkshop workshopService = Provider.provider?.workshopService;
                if (SubscribedQueryHandleField == null || workshopService == null)
                {
                    return false;
                }

                try
                {
                    object value = SubscribedQueryHandleField.GetValue(workshopService);
                    if (value is UGCQueryHandle_t handle)
                    {
                        return handle != UGCQueryHandle_t.Invalid;
                    }
                }
                catch
                {
                    // Ignore reflection errors and continue.
                }

                return false;
            }
        }

        public int PurgeWorkshopCaches()
        {
            int removed = ClearCachedWorkshopLevels();
            ResetWorkshopSubscriptionsMenuCache();
            IconCache.ClearReferences();
            return removed;
        }

        public void RequestReloadAllAssets()
        {
            Assets.RequestReloadAllAssets();
        }

        public void BroadcastLevelsRefreshed()
        {
            Level.broadcastLevelsRefreshed();
        }

        public void GetWorkshopUgcCounts(out int enabledCount, out int totalCount)
        {
            List<SteamContent> ugcList = Provider.provider?.workshopService?.ugc;
            totalCount = ugcList != null ? ugcList.Count : 0;
            enabledCount = 0;

            if (ugcList == null)
            {
                return;
            }

            for (int i = 0; i < ugcList.Count; i++)
            {
                if (LocalWorkshopSettings.get().getEnabled(ugcList[i].publishedFileID))
                {
                    enabledCount++;
                }
            }
        }

        public void LogInfo(string message)
        {
            UnturnedLog.info(message);
        }

        private int ClearCachedWorkshopLevels()
        {
            if (KnownLevelsField == null)
            {
                return 0;
            }

            try
            {
                List<LevelInfo> knownLevels = KnownLevelsField.GetValue(null) as List<LevelInfo>;
                if (knownLevels == null)
                {
                    return 0;
                }

                int removed = 0;
                for (int i = knownLevels.Count - 1; i >= 0; i--)
                {
                    LevelInfo level = knownLevels[i];
                    if (level != null && level.publishedFileId != 0)
                    {
                        WasRemovedFromKnownLevelsProperty?.SetValue(level, true);
                        knownLevels.RemoveAt(i);
                        removed++;
                    }
                }

                return removed;
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[ModuleManager] Failed to clear cached Workshop levels.");
                return 0;
            }
        }

        private void ResetWorkshopSubscriptionsMenuCache()
        {
            try
            {
                MenuWorkshopSubscriptionsUI subsUI = MenuWorkshopSubscriptionsUI.instance;
                if (subsUI == null)
                {
                    return;
                }

                if (SubscriptionsEntryWidgetsField?.GetValue(subsUI) is IList widgets)
                {
                    widgets.Clear();
                }

                if (SubscriptionsModuleBoxField?.GetValue(subsUI) is ISleekScrollView box && IsElementAlive(box))
                {
                    box.RemoveAllChildren();
                }
            }
            catch (Exception ex)
            {
                UnturnedLog.exception(ex, "[ModuleManager] Failed to reset MenuWorkshopSubscriptionsUI cache.");
            }
        }

        #endregion
    }
}
