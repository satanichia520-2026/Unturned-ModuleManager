# ModuleManager — Unturned 主界面原生 Module 管理器

![ModuleManager Cover](cover.jpg)

> **版本**：`v1.1.0` (`1.1.0.0`) · **作者**：`ChenXY` · **类型**：`Client` 原生 C# Module（零 Harmony · 零第三方依赖）

一个轻量级、完全遵循 Unturned 原版 Glazier 视觉风格的客户端原生 Module。它会在游戏主界面左侧 **「创意工坊」按钮正下方** 动态挂载一个 **「Module 管理 / Modules」** 入口（仅主界面可用，进入游戏后自动释放，防止局内篡改配置）。

---

## 核心功能

- **本地 Module 一览与作者署名**
  - 自动列出 `ModuleHook` 发现的所有本地 Module，展示名称、版本号、启用状态与作者署名（优先读取程序集 `[AssemblyMetadata("Author", ...)]` / `Company`，未加载停用模块自动回退读取 DLL PE 元数据）。
- **一键热启停（Hot Toggle）**
  - 调用 Unturned 原生 `ModuleHook.toggleModuleEnabled`，立即触发目标模块的 `initialize()` / `shutdown()` 并写回 `.module` 清单，无需退出游戏；自动保护管理器本体避免误停用。
- **自适应多语言界面（Locale Context）**
  - 自动检测 Unturned 当前游戏语言（`Provider.language`，缺失时回退系统语言），内置简体中文 / 英文界面切换，并支持伴生 Schema 中的任意多语言映射与回退链。
- **通用配置工作区（Config Workspace）+ 可选伴生 Schema 增强**
  - **开箱即用**：自动发现模块根目录的 `*.json` 配置文件，以及配置子目录（`config` / `configs` / `settings`）或带有配套 `*.schema.json` 的子目录 JSON，绝不误扫 `runtime_data/`、`data/` 等运行时数据目录。
  - **严格原子保存**：点击 **「保存并生效」** 前全量校验整数/小数解析、范围 `min`/`max` 与 `RawJson` 语法；任意字段不合法均会清晰提示错误且**绝不半写内存或磁盘**；超长 `RawJson`（`>16KB`）自动以只读方式原样保留防截断。
  - **保存自动热重载**：写盘成功后对已启用的目标模块自动执行热重载使新配置立即生效。
  - **富控件与原生资产选择器**：同目录放置 `<文件名>.schema.json` 即可自动升级为**分区标题、多语言名称与说明、数值范围提示、左右键循环档位（`cycle`）**以及 **Unturned 原生带图标物品/合成配方选择器（`item_list` / `blueprint_list`）**。
- **主界面无重启重载创意工坊（Workshop Reload）**
  - 顶部 **「重载创意工坊」** 按钮基于受控状态机同步 Steam 订阅、清理失效的创意工坊地图与订阅菜单缓存、全量重载已启用资产并广播刷新单人地图列表；具备前置等待超时中止与 `OnDestroy` 标志位自动恢复保护。

---

## v1.1.0 更新亮点

- **核心架构深化**：将语言解析（`LocaleContext`）、伴生 Schema 解析（`ConfigSchema`）、配置发现/校验/原子提交（`ConfigWorkspace`）、工坊重载状态机（`WorkshopReloadCoordinator`）与资产目录（`AssetCatalog`）全部抽离为零 Unity/Unturned 依赖的纯 `netstandard2.1` 模块，并拆分主界面外壳（`ModuleManagerScreen`）与配置编辑面板（`ConfigEditorPanel`）。
- **性能与稳定性加固**：
  - 将全部 11 处引擎反射集中收拢至 `UnturnedRuntimeBridge`，Glazier 存活检测改为按 `Type` 缓存（消除主界面每帧 12 次无缓存反射遍历）；
  - 修复工坊重载前置等待超时与 `OnDestroy` 销毁时可能泄漏 `Assets.hasLoadedUgc/hasLoadedMaps` 标志位的问题，并支持重载期间 UI 重建自动同步状态；
  - 修复启用 Schema 标题时丢失模块作者署名、非法数字输入静默回退旧值、`RawJson` 超 1024 字符被截断、小数值范围提示四舍五入失真及配方行宽固定 `760f` 忽略 UI 缩放等细节问题；
  - 图标缓存收敛至作用域实例并显式设置 `ShouldDestroyTexture = false`。
- **离线单元测试基线**：新增零外部 NuGet 依赖的 `Tests/ModuleManager.Tests.csproj`（24/24 用例全通过）。

---

## 可选 `*.schema.json` 伴生元数据规范

在任意模块的 `config.json`（或 `server_config.json` 等）同目录下放置同名 `<文件名>.schema.json`（如 `config.schema.json`，不会被误识别为普通配置文件），即可零依赖接入 `ModuleManager` 的富控件与多语言界面：

```json
{
  "title": { "zh-CN": "模块配置", "en": "Module Config" },
  "description": { "zh-CN": "可选顶部说明", "en": "Optional banner description" },
  "sections": [
    { "id": "general", "title": { "zh-CN": "常规", "en": "General" } }
  ],
  "fields": {
    "Mode": {
      "section": "general",
      "label": { "zh-CN": "运行模式", "en": "Mode" },
      "description": { "zh-CN": "左键下一档，右键上一档", "en": "LMB next, RMB prev" },
      "widget": "cycle",
      "options": [
        { "value": "Fast", "label": { "zh-CN": "快速", "en": "Fast" } },
        { "value": "Accurate", "label": { "zh-CN": "精确", "en": "Accurate" } }
      ]
    },
    "Radius": {
      "section": "general",
      "label": { "zh-CN": "扫描半径", "en": "Scan Radius" },
      "min": 10,
      "max": 500
    },
    "AllowedItems": {
      "section": "general",
      "label": { "zh-CN": "物品白名单", "en": "Allowed Items" },
      "widget": "item_list"
    },
    "BlockedRecipes": {
      "section": "general",
      "label": { "zh-CN": "禁用配方", "en": "Blocked Recipes" },
      "widget": "blueprint_list"
    }
  }
}
```

- `item_list` 与 `blueprint_list` 自动兼容 JSON 数组（如 `[15, 363]` / `["363:0"]`）与逗号分隔字符串（如 `"15, 363"`），保存时保持原文件存储格式不变。
- 若希望在子目录中放置配置文件，可使用 `config/`、`configs/`、`settings/` 目录名，或为子目录中的 JSON 文件提供同目录配套的 `*.schema.json`。

---

## 安装方法

1. 前往 [Releases](https://github.com/satanichia520-2026/Unturned-ModuleManager/releases) 下载最新 **`ModuleManager-v1.1.0.zip`**（或从 Steam 创意工坊订阅下载），获取包含 `ModuleManager.dll` 与 `ModuleManager.module` 的 `ModuleManager` 文件夹。
2. 将 `ModuleManager` 文件夹复制（更新时直接覆盖）到：
   ```
   <Unturned安装目录>\Modules\ModuleManager\
   ```
3. 在 Steam 中选择 **「Play without BattlEye」** 启动 Unturned，即可在主界面 **「创意工坊」** 按钮正下方看到 **「Module 管理」**（支持 `Esc` 逐层返回）。
   > 开启 BattlEye 游玩官方/反作弊联机服时，Unturned 会自动安全跳过客户端 Module，无需手动删除文件夹。

---

## 编译与离线测试

需要 `.NET SDK 8.0+` 与本地 Unturned 游戏目录（或模块内 `libs/` 缓存的游戏托管 DLL）：

```powershell
# 编译 Release DLL（如游戏不在默认路径，可传入 -p:UnturnedDir="你的路径"）
dotnet build ModuleManager.csproj -c Release

# 运行零依赖离线单元测试（24 项核心用例）
dotnet run --project Tests/ModuleManager.Tests.csproj -c Release
```

---

## 开源协议 / License

本项目采用 [Apache License 2.0](LICENSE) 开源协议发布（详见 [LICENSE](LICENSE) 与 [NOTICE](NOTICE)）。

Copyright © 2026 ChenXY
