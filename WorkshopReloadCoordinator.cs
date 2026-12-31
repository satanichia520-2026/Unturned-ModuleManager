using System;

namespace ModuleManager
{
    /// <summary>
    /// Seam isolating the pure Workshop Reload state machine from Unturned's static engine APIs and clock.
    /// Satisfied by UnturnedRuntimeBridge in production and a deterministic fake adapter in offline tests.
    /// </summary>
    internal interface IWorkshopReloadPort
    {
        float MonotonicSeconds { get; }
        bool IsAssetsLoading { get; }
        void GetAssetsLoadedFlags(out bool hasLoadedUgc, out bool hasLoadedMaps);
        void SetAssetsLoadedFlags(bool hasLoadedUgc, bool hasLoadedMaps);
        bool StartWorkshopRefresh();
        bool IsSubscribedQueryPending { get; }
        int PurgeWorkshopCaches();
        void RequestReloadAllAssets();
        void BroadcastLevelsRefreshed();
        void GetWorkshopUgcCounts(out int enabledCount, out int totalCount);
        void LogInfo(string message);
    }

    internal enum WorkshopReloadPhase
    {
        Idle,
        WaitingSubscribedQuery,
        WaitingPreReloadAssets,
        ReloadingAssets
    }

    /// <summary>
    /// Deep, runtime-agnostic state machine orchestrating Main Menu Workshop Reload.
    /// Guarantees flag restoration on timeout or unexpected destruction and emits status changes only on transitions.
    /// </summary>
    internal sealed class WorkshopReloadCoordinator
    {
        public const float SubscribedQueryTimeoutSeconds = 8f;
        public const float PreReloadWaitTimeoutSeconds = 15f;

        private readonly IWorkshopReloadPort port;
        private WorkshopReloadPhase phase = WorkshopReloadPhase.Idle;
        private float startSeconds;
        private float queryDeadline;
        private float preWaitDeadline;
        private bool prevHasLoadedUgc;
        private bool prevHasLoadedMaps;
        private bool requestedAssetReload;
        private bool waitedOneQueryTick;
        private bool waitedOneReloadTick;

        public WorkshopReloadPhase Phase => phase;
        public bool IsReloading => phase != WorkshopReloadPhase.Idle;
        public string CurrentStatusText { get; private set; } = string.Empty;

        public event Action<string> StatusChanged;
        public event Action<bool, string> Completed;

        public WorkshopReloadCoordinator(IWorkshopReloadPort port)
        {
            this.port = port ?? throw new ArgumentNullException(nameof(port));
        }

        public bool TryBegin(LocaleContext locale, out string immediateMessage)
        {
            LocaleContext active = locale ?? LocaleContext.English;
            immediateMessage = null;

            if (IsReloading)
            {
                immediateMessage = active.T(
                    "创意工坊正在重载中，请稍候...",
                    "Workshop reload already in progress...");
                return false;
            }

            if (port.IsAssetsLoading)
            {
                immediateMessage = active.T(
                    "游戏当前正在加载资源，请稍后再试。",
                    "Assets are currently loading. Please try again shortly.");
                return false;
            }

            startSeconds = port.MonotonicSeconds;
            port.GetAssetsLoadedFlags(out prevHasLoadedUgc, out prevHasLoadedMaps);
            requestedAssetReload = false;
            waitedOneQueryTick = false;
            waitedOneReloadTick = false;
            CurrentStatusText = string.Empty;

            try
            {
                // 1. Suppress incremental auto-loading during refreshUGC() so enabled items aren't queued twice.
                port.SetAssetsLoadedFlags(false, false);

                if (port.StartWorkshopRefresh())
                {
                    phase = WorkshopReloadPhase.WaitingSubscribedQuery;
                    queryDeadline = startSeconds + SubscribedQueryTimeoutSeconds;
                    port.LogInfo("[ModuleManager] Refreshing Steam Workshop subscriptions...");
                    EmitStatus(active.T(
                        "正在向 Steam 同步创意工坊订阅列表...",
                        "Syncing Steam Workshop subscriptions..."));
                    return true;
                }

                PurgeAndEnterPreReloadWait(active);
                return true;
            }
            catch (Exception ex)
            {
                AbortAndRestore();
                immediateMessage = active.T(
                    $"启动创意工坊重载失败: {ex.Message}",
                    $"Failed to start Workshop reload: {ex.Message}");
                return false;
            }
        }

        public void Tick(LocaleContext locale)
        {
            if (phase == WorkshopReloadPhase.Idle)
            {
                return;
            }

            LocaleContext active = locale ?? LocaleContext.English;
            try
            {
                switch (phase)
                {
                    case WorkshopReloadPhase.WaitingSubscribedQuery:
                        TickWaitingSubscribedQuery(active);
                        break;
                    case WorkshopReloadPhase.WaitingPreReloadAssets:
                        TickWaitingPreReloadAssets(active);
                        break;
                    case WorkshopReloadPhase.ReloadingAssets:
                        TickReloadingAssets(active);
                        break;
                }
            }
            catch (Exception ex)
            {
                bool shouldRestore = !requestedAssetReload;
                phase = WorkshopReloadPhase.Idle;
                CurrentStatusText = string.Empty;
                if (shouldRestore)
                {
                    port.SetAssetsLoadedFlags(prevHasLoadedUgc, prevHasLoadedMaps);
                }

                string error = active.T(
                    $"创意工坊重载异常: {ex.Message}",
                    $"Workshop reload failed: {ex.Message}");
                Completed?.Invoke(false, error);
            }
        }

        /// <summary>
        /// Safely aborts an in-flight reload (e.g., from MonoBehaviour.OnDestroy) and restores
        /// suppressed Assets loaded flags if full asset reload was not yet triggered.
        /// </summary>
        public void AbortAndRestore()
        {
            if (phase == WorkshopReloadPhase.Idle)
            {
                return;
            }

            bool shouldRestore = !requestedAssetReload;
            phase = WorkshopReloadPhase.Idle;
            CurrentStatusText = string.Empty;

            if (shouldRestore)
            {
                port.SetAssetsLoadedFlags(prevHasLoadedUgc, prevHasLoadedMaps);
            }
        }

        private void TickWaitingSubscribedQuery(LocaleContext locale)
        {
            if (!waitedOneQueryTick)
            {
                waitedOneQueryTick = true;
                return;
            }

            if (port.IsSubscribedQueryPending && port.MonotonicSeconds < queryDeadline)
            {
                return;
            }

            PurgeAndEnterPreReloadWait(locale);
        }

        private void PurgeAndEnterPreReloadWait(LocaleContext locale)
        {
            int removedCachedMaps = port.PurgeWorkshopCaches();
            port.LogInfo($"[ModuleManager] Cleared {removedCachedMaps} cached Workshop map entries before reload.");

            preWaitDeadline = port.MonotonicSeconds + PreReloadWaitTimeoutSeconds;
            phase = WorkshopReloadPhase.WaitingPreReloadAssets;

            // If assets are already idle, immediately advance on this tick without stalling a frame.
            if (!port.IsAssetsLoading)
            {
                BeginFullAssetReload(locale);
            }
            else
            {
                EmitStatus(locale.T(
                    "正在等待后台资源加载完成后重载创意工坊...",
                    "Waiting for background asset loading before Workshop reload..."));
            }
        }

        private void TickWaitingPreReloadAssets(LocaleContext locale)
        {
            if (port.IsAssetsLoading)
            {
                if (port.MonotonicSeconds < preWaitDeadline)
                {
                    return;
                }

                // Timeout: abort cleanly and restore suppressed flags; never invoke a no-op RequestReloadAllAssets().
                port.SetAssetsLoadedFlags(prevHasLoadedUgc, prevHasLoadedMaps);
                phase = WorkshopReloadPhase.Idle;
                CurrentStatusText = string.Empty;

                string timeoutMsg = locale.T(
                    "等待后台资源加载超时，已中止创意工坊重载并恢复原状态。",
                    "Timed out waiting for background asset loading; Workshop reload aborted and flags restored.");
                port.LogInfo($"[ModuleManager] {timeoutMsg}");
                Completed?.Invoke(false, timeoutMsg);
                return;
            }

            BeginFullAssetReload(locale);
        }

        private void BeginFullAssetReload(LocaleContext locale)
        {
            EmitStatus(locale.T(
                "正在卸载旧资源并重新加载已启用的创意工坊物品...",
                "Unloading old bundles and reloading enabled Workshop assets..."));
            port.LogInfo("[ModuleManager] Requesting full asset & workshop reload...");

            requestedAssetReload = true;
            waitedOneReloadTick = false;
            phase = WorkshopReloadPhase.ReloadingAssets;
            port.RequestReloadAllAssets();
        }

        private void TickReloadingAssets(LocaleContext locale)
        {
            if (!waitedOneReloadTick)
            {
                waitedOneReloadTick = true;
                return;
            }

            if (port.IsAssetsLoading)
            {
                EmitStatus(locale.T(
                    "正在重载创意工坊物品与资源包，请稍候...",
                    "Reloading Workshop items and asset bundles..."));
                return;
            }

            port.BroadcastLevelsRefreshed();
            port.GetWorkshopUgcCounts(out int enabledUgc, out int totalUgc);

            float elapsed = Math.Max(0f, port.MonotonicSeconds - startSeconds);
            string summary = locale.T(
                $"创意工坊重载完成（已启用 {enabledUgc}/{totalUgc} 项，耗时 {elapsed:0.0}s）",
                $"Workshop reload complete ({enabledUgc}/{totalUgc} enabled, {elapsed:0.0}s)");

            phase = WorkshopReloadPhase.Idle;
            CurrentStatusText = string.Empty;
            port.LogInfo($"[ModuleManager] {summary}");
            Completed?.Invoke(true, summary);
        }

        private void EmitStatus(string message)
        {
            string next = message ?? string.Empty;
            if (string.Equals(CurrentStatusText, next, StringComparison.Ordinal))
            {
                return;
            }

            CurrentStatusText = next;
            StatusChanged?.Invoke(next);
        }
    }
}
