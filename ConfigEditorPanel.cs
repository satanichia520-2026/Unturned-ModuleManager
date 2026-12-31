using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SDG.Framework.Modules;
using SDG.Unturned;
using UnityEngine;

namespace ModuleManager
{
    /// <summary>
    /// Right-column Glazier panel for inspecting and editing a selected Managed Module's Config Workspace.
    /// Owns all widget input readers strictly one-way (UI -> ConfigDocument) with zero callbacks leaked into the model.
    /// </summary>
    internal sealed class ConfigEditorPanel
    {
        private readonly UnturnedRuntimeBridge bridge;
        private readonly Func<int, LocaleContext, string> onHotReloadRequested;

        private readonly ISleekLabel selectedModuleTitleLabel;
        private readonly ISleekLabel selectedModulePathLabel;
        private readonly ISleekElement configFileBar;
        private readonly ISleekScrollView configFieldsScrollView;
        private readonly UnturnedAssetPicker assetPicker;
        private readonly ISleekBox statusBox;
        private readonly ISleekButton reloadConfigButton;
        private readonly ISleekButton saveConfigButton;

        private readonly Dictionary<string, Func<string>> rawInputReaders =
            new Dictionary<string, Func<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> bufferedRawInputs =
            new Dictionary<string, string>(StringComparer.Ordinal);

        private int selectedModuleIndex = -1;
        private Module selectedModule;
        private List<string> currentModuleConfigFiles = new List<string>();
        private int selectedConfigFileIndex;
        private ConfigDocument currentDocument;

        public bool IsPickerOpen => assetPicker != null && assetPicker.IsOpen;

        public ConfigEditorPanel(
            UnturnedRuntimeBridge bridge,
            ISleekElement parentContainer,
            Func<int, LocaleContext, string> onHotReloadRequested)
        {
            this.bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
            this.onHotReloadRequested = onHotReloadRequested;

            LocaleContext locale = ModuleLocalization.Current();

            ISleekElement rightColumn = Glazier.Get().CreateFrame();
            rightColumn.PositionScale_X = 0.40f;
            rightColumn.PositionOffset_X = 7;
            rightColumn.PositionOffset_Y = 76;
            rightColumn.SizeScale_X = 0.60f;
            rightColumn.SizeScale_Y = 1f;
            rightColumn.SizeOffset_X = -7;
            rightColumn.SizeOffset_Y = -138;
            parentContainer.AddChild(rightColumn);

            ISleekBox rightHeaderBox = Glazier.Get().CreateBox();
            rightHeaderBox.SizeScale_X = 1f;
            rightHeaderBox.SizeOffset_Y = 56;
            rightColumn.AddChild(rightHeaderBox);

            selectedModuleTitleLabel = Glazier.Get().CreateLabel();
            selectedModuleTitleLabel.PositionOffset_X = 12;
            selectedModuleTitleLabel.PositionOffset_Y = 4;
            selectedModuleTitleLabel.SizeScale_X = 1f;
            selectedModuleTitleLabel.SizeOffset_X = -24;
            selectedModuleTitleLabel.SizeOffset_Y = 28;
            selectedModuleTitleLabel.TextAlignment = TextAnchor.MiddleLeft;
            selectedModuleTitleLabel.FontSize = ESleekFontSize.Medium;
            selectedModuleTitleLabel.Text = locale.T("请选择左侧的 Module", "Select a Module on the left");
            rightHeaderBox.AddChild(selectedModuleTitleLabel);

            selectedModulePathLabel = Glazier.Get().CreateLabel();
            selectedModulePathLabel.PositionOffset_X = 12;
            selectedModulePathLabel.PositionOffset_Y = 32;
            selectedModulePathLabel.SizeScale_X = 1f;
            selectedModulePathLabel.SizeOffset_X = -24;
            selectedModulePathLabel.SizeOffset_Y = 20;
            selectedModulePathLabel.TextAlignment = TextAnchor.MiddleLeft;
            selectedModulePathLabel.FontSize = ESleekFontSize.Tiny;
            selectedModulePathLabel.TextColor = new SleekColor(ESleekTint.FONT, 0.6f);
            rightHeaderBox.AddChild(selectedModulePathLabel);

            configFileBar = Glazier.Get().CreateFrame();
            configFileBar.PositionOffset_Y = 66;
            configFileBar.SizeScale_X = 1f;
            configFileBar.SizeOffset_Y = 30;
            rightColumn.AddChild(configFileBar);

            configFieldsScrollView = Glazier.Get().CreateScrollView();
            configFieldsScrollView.PositionOffset_Y = 106;
            configFieldsScrollView.SizeScale_X = 1f;
            configFieldsScrollView.SizeScale_Y = 1f;
            configFieldsScrollView.SizeOffset_Y = -152;
            configFieldsScrollView.ScaleContentToWidth = true;
            rightColumn.AddChild(configFieldsScrollView);

            assetPicker = new UnturnedAssetPicker(this.bridge, rightColumn);

            statusBox = Glazier.Get().CreateBox();
            statusBox.PositionScale_Y = 1f;
            statusBox.PositionOffset_Y = -36;
            statusBox.SizeScale_X = 1f;
            statusBox.SizeOffset_X = -236;
            statusBox.SizeOffset_Y = 36;
            statusBox.FontSize = ESleekFontSize.Small;
            statusBox.Text = locale.T(
                "修改配置后点击「保存并生效」。",
                "Edit settings and click \"Save & Apply\".");
            rightColumn.AddChild(statusBox);

            reloadConfigButton = Glazier.Get().CreateButton();
            reloadConfigButton.PositionScale_X = 1f;
            reloadConfigButton.PositionScale_Y = 1f;
            reloadConfigButton.PositionOffset_X = -226;
            reloadConfigButton.PositionOffset_Y = -36;
            reloadConfigButton.SizeOffset_X = 104;
            reloadConfigButton.SizeOffset_Y = 36;
            reloadConfigButton.Text = locale.T("重新读取", "Reload");
            reloadConfigButton.OnClicked += OnClickedReloadConfig;
            rightColumn.AddChild(reloadConfigButton);

            saveConfigButton = Glazier.Get().CreateButton();
            saveConfigButton.PositionScale_X = 1f;
            saveConfigButton.PositionScale_Y = 1f;
            saveConfigButton.PositionOffset_X = -112;
            saveConfigButton.PositionOffset_Y = -36;
            saveConfigButton.SizeOffset_X = 112;
            saveConfigButton.SizeOffset_Y = 36;
            saveConfigButton.Text = locale.T("保存并生效", "Save & Apply");
            saveConfigButton.TooltipText = locale.T(
                "将当前配置写入磁盘，并对已启用的模块立即执行热重载",
                "Write config to disk and hot-reload the target module if enabled");
            saveConfigButton.OnClicked += OnClickedSaveConfig;
            rightColumn.AddChild(saveConfigButton);
        }

        public void ClosePicker()
        {
            if (assetPicker != null && assetPicker.IsOpen)
            {
                assetPicker.Close();
            }
        }

        public void SetStatus(string message, bool isError)
        {
            statusBox.Text = message ?? string.Empty;
            statusBox.TextColor = isError ? ESleekTint.BAD : ESleekTint.FONT;
        }

        public void ShowModule(int moduleIndex, Module module, bool resetSelectedFileTab)
        {
            selectedModuleIndex = moduleIndex;
            selectedModule = module;
            if (resetSelectedFileTab)
            {
                selectedConfigFileIndex = 0;
            }

            ReloadSelectedModuleConfig();
        }

        public void ClearSelection()
        {
            selectedModuleIndex = -1;
            selectedModule = null;
            selectedConfigFileIndex = 0;
            ReloadSelectedModuleConfig();
        }

        private void ReloadSelectedModuleConfig()
        {
            ClosePicker();
            configFileBar.RemoveAllChildren();
            configFieldsScrollView.RemoveAllChildren();
            rawInputReaders.Clear();
            bufferedRawInputs.Clear();
            currentDocument = null;
            currentModuleConfigFiles = new List<string>();

            LocaleContext locale = ModuleLocalization.Current();

            if (selectedModule == null || selectedModule.config == null)
            {
                selectedModuleTitleLabel.Text = selectedModuleIndex < 0
                    ? locale.T("请选择左侧的 Module", "Select a Module on the left")
                    : locale.T("无效的 Module", "Invalid Module");
                selectedModulePathLabel.Text = string.Empty;
                SetEditorButtonsEnabled(false);
                return;
            }

            string stateStr = selectedModule.isEnabled
                ? locale.T("已启用", "Enabled")
                : locale.T("已停用", "Disabled");
            string selectedAuthor = bridge.ResolveModuleAuthor(selectedModule);
            string authorSegment = string.IsNullOrEmpty(selectedAuthor) ? string.Empty : $"  by {selectedAuthor}";
            string baseHeader = $"{selectedModule.config.Name}  v{selectedModule.config.Version}{authorSegment}  [{stateStr}]";

            selectedModuleTitleLabel.Text = baseHeader;
            selectedModulePathLabel.Text = selectedModule.config.DirectoryPath ?? string.Empty;

            currentModuleConfigFiles = ConfigWorkspace.DiscoverConfigFiles(selectedModule.config.DirectoryPath);
            if (currentModuleConfigFiles.Count == 0)
            {
                ISleekBox emptyBox = Glazier.Get().CreateBox();
                emptyBox.SizeScale_X = 1f;
                emptyBox.SizeOffset_Y = 56;
                emptyBox.Text = locale.T(
                    "该 Module 目录下未找到 .json 配置文件。",
                    "No .json configuration files found in this Module directory.");
                configFieldsScrollView.AddChild(emptyBox);
                configFieldsScrollView.ContentSizeOffset = new Vector2(0f, 56f);
                SetEditorButtonsEnabled(false);
                return;
            }

            if (selectedConfigFileIndex < 0 || selectedConfigFileIndex >= currentModuleConfigFiles.Count)
            {
                selectedConfigFileIndex = 0;
            }

            float tabX = 0f;
            for (int i = 0; i < currentModuleConfigFiles.Count; i++)
            {
                int capturedFileIndex = i;
                bool isActiveTab = i == selectedConfigFileIndex;
                string fileName = Path.GetFileName(currentModuleConfigFiles[i]);
                ISleekButton tabButton = Glazier.Get().CreateButton();
                tabButton.PositionOffset_X = tabX;
                tabButton.SizeOffset_X = 148;
                tabButton.SizeOffset_Y = 30;
                tabButton.Text = isActiveTab ? $"[ {fileName} ]" : fileName;
                tabButton.IsClickable = !isActiveTab;
                tabButton.OnClicked += _ =>
                {
                    selectedConfigFileIndex = capturedFileIndex;
                    ReloadSelectedModuleConfig();
                };
                configFileBar.AddChild(tabButton);
                tabX += 156f;
            }

            string selectedFilePath = currentModuleConfigFiles[selectedConfigFileIndex];
            currentDocument = ConfigWorkspace.LoadDocument(
                selectedModule.config.DirectoryPath,
                selectedFilePath,
                locale,
                out string loadError,
                out string schemaWarning);

            if (!string.IsNullOrEmpty(schemaWarning))
            {
                UnturnedLog.warn($"[ModuleManager] {schemaWarning}");
            }

            if (currentDocument == null)
            {
                ISleekBox errorBox = Glazier.Get().CreateBox();
                errorBox.SizeScale_X = 1f;
                errorBox.SizeOffset_Y = 64;
                errorBox.TextColor = ESleekTint.BAD;
                errorBox.Text = locale.T(
                    $"无法解析配置文件: {loadError}",
                    $"Failed to parse config file: {loadError}");
                configFieldsScrollView.AddChild(errorBox);
                configFieldsScrollView.ContentSizeOffset = new Vector2(0f, 64f);
                SetEditorButtonsEnabled(false);
                return;
            }

            // Preserve authorSegment even when the Sidecar Schema declares a localized title.
            if (currentDocument.Schema != null && !string.IsNullOrEmpty(currentDocument.Schema.Title))
            {
                selectedModuleTitleLabel.Text = $"{baseHeader} · {currentDocument.Schema.Title}";
            }

            RenderCurrentDocumentFields();
        }

        private void RenderCurrentDocumentFields()
        {
            configFieldsScrollView.RemoveAllChildren();
            rawInputReaders.Clear();

            LocaleContext locale = ModuleLocalization.Current();
            if (currentDocument == null)
            {
                SetEditorButtonsEnabled(false);
                return;
            }

            if (currentDocument.Entries.Count == 0)
            {
                ISleekBox emptyBox = Glazier.Get().CreateBox();
                emptyBox.SizeScale_X = 1f;
                emptyBox.SizeOffset_Y = 50;
                emptyBox.Text = locale.T(
                    "配置文件中没有可编辑的字段。",
                    "No editable fields found in this config file.");
                configFieldsScrollView.AddChild(emptyBox);
                configFieldsScrollView.ContentSizeOffset = new Vector2(0f, 50f);
                SetEditorButtonsEnabled(true);
                return;
            }

            float y = 0f;

            if (currentDocument.Schema != null && !string.IsNullOrEmpty(currentDocument.Schema.Description))
            {
                ISleekBox descBox = Glazier.Get().CreateBox();
                descBox.PositionOffset_Y = y;
                descBox.SizeScale_X = 1f;
                descBox.SizeOffset_Y = 34;
                descBox.FontSize = ESleekFontSize.Small;
                descBox.TextColor = new SleekColor(ESleekTint.FONT, 0.8f);
                descBox.Text = currentDocument.Schema.Description;
                configFieldsScrollView.AddChild(descBox);
                y += 44f;
            }

            List<ConfigSectionPlan> sectionPlan = currentDocument.BuildSectionPlan(locale);
            for (int s = 0; s < sectionPlan.Count; s++)
            {
                ConfigSectionPlan section = sectionPlan[s];
                if (section.HasHeader)
                {
                    if (y > 0f)
                    {
                        y += 6f;
                    }

                    y = AddSectionHeader(section.Title, section.Description, y);
                }

                for (int i = 0; i < section.Entries.Count; i++)
                {
                    y = AddConfigFieldRow(section.Entries[i], locale, y);
                }
            }

            configFieldsScrollView.ContentSizeOffset = new Vector2(0f, Mathf.Max(0f, y));
            SetEditorButtonsEnabled(true);
        }

        private float AddSectionHeader(string title, string description, float y)
        {
            bool hasDesc = !string.IsNullOrEmpty(description);
            float height = hasDesc ? 46f : 32f;

            ISleekBox box = Glazier.Get().CreateBox();
            box.PositionOffset_Y = y;
            box.SizeScale_X = 1f;
            box.SizeOffset_Y = height;
            configFieldsScrollView.AddChild(box);

            ISleekLabel titleLabel = Glazier.Get().CreateLabel();
            titleLabel.PositionOffset_X = 12;
            titleLabel.PositionOffset_Y = hasDesc ? 2 : 0;
            titleLabel.SizeScale_X = 1f;
            titleLabel.SizeOffset_X = -24;
            titleLabel.SizeOffset_Y = hasDesc ? 22 : height;
            titleLabel.TextAlignment = TextAnchor.MiddleLeft;
            titleLabel.FontSize = ESleekFontSize.Default;
            titleLabel.FontStyle = FontStyle.Bold;
            titleLabel.Text = title;
            box.AddChild(titleLabel);

            if (hasDesc)
            {
                ISleekLabel descLabel = Glazier.Get().CreateLabel();
                descLabel.PositionOffset_X = 12;
                descLabel.PositionOffset_Y = 24;
                descLabel.SizeScale_X = 1f;
                descLabel.SizeOffset_X = -24;
                descLabel.SizeOffset_Y = 18;
                descLabel.TextAlignment = TextAnchor.MiddleLeft;
                descLabel.FontSize = ESleekFontSize.Tiny;
                descLabel.TextColor = new SleekColor(ESleekTint.FONT, 0.65f);
                descLabel.Text = description;
                box.AddChild(descLabel);
            }

            return y + height + 10f;
        }

        private float AddConfigFieldRow(ConfigEntry entry, LocaleContext locale, float y)
        {
            ConfigEntry capturedEntry = entry;
            string displayLabel = entry.GetDisplayLabel();
            string description = entry.GetDisplayDescription();
            string rangeHint = entry.GetRangeHint();
            bool hasDesc = !string.IsNullOrEmpty(description);

            float rowHeight = hasDesc ? 60f : 42f;
            float controlHeight = 40f;
            float controlTop = (rowHeight - controlHeight) * 0.5f;
            const float rowGap = 10f;

            ISleekElement row = Glazier.Get().CreateFrame();
            row.PositionOffset_Y = y;
            row.SizeScale_X = 1f;
            row.SizeOffset_Y = rowHeight;
            configFieldsScrollView.AddChild(row);

            ISleekBox keyBox = Glazier.Get().CreateBox();
            keyBox.SizeScale_X = 0.52f;
            keyBox.SizeOffset_Y = rowHeight;
            row.AddChild(keyBox);

            string tagText = !string.IsNullOrEmpty(rangeHint)
                ? rangeHint
                : entry.GetShortKindLabel(locale);
            float tagWidth = Mathf.Clamp(tagText.Length * 8f + 16f, 54f, 118f);

            ISleekLabel keyLabel = Glazier.Get().CreateLabel();
            keyLabel.PositionOffset_X = 12;
            keyLabel.PositionOffset_Y = hasDesc ? 4 : 0;
            keyLabel.SizeScale_X = 1f;
            keyLabel.SizeOffset_X = -(tagWidth + 22f);
            keyLabel.SizeOffset_Y = hasDesc ? 26 : rowHeight;
            keyLabel.TextAlignment = TextAnchor.MiddleLeft;
            keyLabel.FontSize = ESleekFontSize.Default;
            keyLabel.Text = displayLabel;
            keyBox.AddChild(keyLabel);

            if (hasDesc)
            {
                ISleekLabel descLabel = Glazier.Get().CreateLabel();
                descLabel.PositionOffset_X = 12;
                descLabel.PositionOffset_Y = 30;
                descLabel.SizeScale_X = 1f;
                descLabel.SizeOffset_X = -18;
                descLabel.SizeOffset_Y = 24;
                descLabel.TextAlignment = TextAnchor.MiddleLeft;
                descLabel.FontSize = ESleekFontSize.Tiny;
                descLabel.TextColor = new SleekColor(ESleekTint.FONT, 0.68f);
                descLabel.Text = description;
                keyBox.AddChild(descLabel);
            }

            ISleekLabel typeTag = Glazier.Get().CreateLabel();
            typeTag.PositionScale_X = 1f;
            typeTag.PositionOffset_X = -(tagWidth + 8f);
            typeTag.PositionOffset_Y = hasDesc ? 4 : 0;
            typeTag.SizeOffset_X = tagWidth;
            typeTag.SizeOffset_Y = hasDesc ? 26 : rowHeight;
            typeTag.TextAlignment = TextAnchor.MiddleRight;
            typeTag.FontSize = ESleekFontSize.Tiny;
            typeTag.TextColor = new SleekColor(ESleekTint.FONT, 0.55f);
            typeTag.Text = tagText;
            keyBox.AddChild(typeTag);

            ConfigWidgetKind widgetKind = entry.EffectiveWidget;
            if (widgetKind == ConfigWidgetKind.Cycle)
            {
                BuildCycleControl(row, capturedEntry, locale, controlTop, controlHeight);
                return y + rowHeight + rowGap;
            }

            if (widgetKind == ConfigWidgetKind.ItemList || widgetKind == ConfigWidgetKind.BlueprintList)
            {
                AssetPickerKind pickerKind = widgetKind == ConfigWidgetKind.BlueprintList
                    ? AssetPickerKind.Blueprints
                    : AssetPickerKind.Items;
                BuildAssetListControl(row, capturedEntry, pickerKind, locale, controlTop, controlHeight);
                y += rowHeight + 6f;
                y = RenderAssetListItems(capturedEntry, pickerKind, locale, y);
                return y + rowGap;
            }

            if (entry.IsReadOnlyRawJson)
            {
                BuildReadOnlyRawJsonBox(row, capturedEntry, locale, controlTop, controlHeight);
                return y + rowHeight + rowGap;
            }

            string bufferedValue = bufferedRawInputs.TryGetValue(entry.DisplayPath, out string savedRaw) ? savedRaw : null;

            switch (entry.Kind)
            {
                case ConfigValueKind.Boolean:
                {
                    bool initialBool = bufferedValue != null && bool.TryParse(bufferedValue, out bool parsedBool)
                        ? parsedBool
                        : entry.BoolValue;

                    ISleekToggle toggle = Glazier.Get().CreateToggle();
                    toggle.PositionScale_X = 0.52f;
                    toggle.PositionOffset_X = 10;
                    toggle.PositionOffset_Y = controlTop;
                    toggle.SizeOffset_X = 40;
                    toggle.SizeOffset_Y = 40;
                    toggle.Value = initialBool;
                    toggle.TooltipText = entry.DisplayPath;
                    row.AddChild(toggle);

                    ISleekBox stateBox = Glazier.Get().CreateBox();
                    stateBox.PositionScale_X = 0.52f;
                    stateBox.PositionOffset_X = 58;
                    stateBox.PositionOffset_Y = controlTop;
                    stateBox.SizeScale_X = 0.48f;
                    stateBox.SizeOffset_X = -58;
                    stateBox.SizeOffset_Y = controlHeight;
                    stateBox.FontSize = ESleekFontSize.Default;
                    UpdateBoolBox(stateBox, initialBool, locale);
                    row.AddChild(stateBox);

                    toggle.OnValueChanged += (_, state) =>
                    {
                        bufferedRawInputs[capturedEntry.DisplayPath] = state ? "true" : "false";
                        UpdateBoolBox(stateBox, state, ModuleLocalization.Current());
                        MarkUnsavedStatus();
                    };

                    rawInputReaders[entry.DisplayPath] = () => toggle.Value ? "true" : "false";
                    break;
                }
                case ConfigValueKind.Integer:
                {
                    ISleekInt32Field intField = Glazier.Get().CreateInt32Field();
                    intField.PositionScale_X = 0.52f;
                    intField.PositionOffset_X = 10;
                    intField.PositionOffset_Y = controlTop;
                    intField.SizeScale_X = 0.48f;
                    intField.SizeOffset_X = -10;
                    intField.SizeOffset_Y = controlHeight;
                    intField.Value = entry.IntValue;
                    if (bufferedValue != null && intField is ISleekField initialRawInt)
                    {
                        initialRawInt.Text = bufferedValue;
                    }

                    intField.TooltipText = string.IsNullOrEmpty(rangeHint)
                        ? entry.DisplayPath
                        : $"{entry.DisplayPath} ({rangeHint})";
                    intField.OnValueChanged += (_, value) =>
                    {
                        bufferedRawInputs[capturedEntry.DisplayPath] = intField is ISleekField raw
                            ? (raw.Text ?? string.Empty)
                            : value.ToString(CultureInfo.InvariantCulture);
                        MarkUnsavedStatus();
                    };
                    row.AddChild(intField);

                    rawInputReaders[entry.DisplayPath] = () => intField is ISleekField raw
                        ? (raw.Text ?? string.Empty)
                        : intField.Value.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                case ConfigValueKind.Float:
                {
                    ISleekFloat32Field floatField = Glazier.Get().CreateFloat32Field();
                    floatField.PositionScale_X = 0.52f;
                    floatField.PositionOffset_X = 10;
                    floatField.PositionOffset_Y = controlTop;
                    floatField.SizeScale_X = 0.48f;
                    floatField.SizeOffset_X = -10;
                    floatField.SizeOffset_Y = controlHeight;
                    floatField.Value = entry.FloatValue;
                    if (bufferedValue != null && floatField is ISleekField initialRawFloat)
                    {
                        initialRawFloat.Text = bufferedValue;
                    }

                    floatField.TooltipText = string.IsNullOrEmpty(rangeHint)
                        ? entry.DisplayPath
                        : $"{entry.DisplayPath} ({rangeHint})";
                    floatField.OnValueChanged += (_, value) =>
                    {
                        bufferedRawInputs[capturedEntry.DisplayPath] = floatField is ISleekField raw
                            ? (raw.Text ?? string.Empty)
                            : value.ToString(CultureInfo.InvariantCulture);
                        MarkUnsavedStatus();
                    };
                    row.AddChild(floatField);

                    rawInputReaders[entry.DisplayPath] = () => floatField is ISleekField raw
                        ? (raw.Text ?? string.Empty)
                        : floatField.Value.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                default:
                {
                    ISleekField stringField = Glazier.Get().CreateStringField();
                    stringField.PositionScale_X = 0.52f;
                    stringField.PositionOffset_X = 10;
                    stringField.PositionOffset_Y = controlTop;
                    stringField.SizeScale_X = 0.48f;
                    stringField.SizeOffset_X = -10;
                    stringField.SizeOffset_Y = controlHeight;
                    stringField.MaxLength = entry.Kind == ConfigValueKind.RawJson
                        ? ConfigEntry.MaxEditableRawJsonLength
                        : 2048;
                    stringField.Text = bufferedValue ?? (entry.StringValue ?? string.Empty);
                    stringField.TooltipText = entry.DisplayPath;
                    stringField.OnTextChanged += (_, text) =>
                    {
                        bufferedRawInputs[capturedEntry.DisplayPath] = text ?? string.Empty;
                        MarkUnsavedStatus();
                    };
                    row.AddChild(stringField);

                    rawInputReaders[entry.DisplayPath] = () => stringField.Text ?? string.Empty;
                    break;
                }
            }

            return y + rowHeight + rowGap;
        }

        private static void BuildReadOnlyRawJsonBox(
            ISleekElement row,
            ConfigEntry entry,
            LocaleContext locale,
            float controlTop,
            float controlHeight)
        {
            int length = entry.StringValue?.Length ?? 0;
            ISleekBox readOnlyBox = Glazier.Get().CreateBox();
            readOnlyBox.PositionScale_X = 0.52f;
            readOnlyBox.PositionOffset_X = 10;
            readOnlyBox.PositionOffset_Y = controlTop;
            readOnlyBox.SizeScale_X = 0.48f;
            readOnlyBox.SizeOffset_X = -10;
            readOnlyBox.SizeOffset_Y = controlHeight;
            readOnlyBox.FontSize = ESleekFontSize.Small;
            readOnlyBox.TextColor = new SleekColor(ESleekTint.FONT, 0.65f);
            readOnlyBox.Text = locale.T(
                $"只读 JSON（{length} 字符，超出编辑上限，保存时原样保留）",
                $"Read-only JSON ({length} chars, preserved untouched on save)");
            row.AddChild(readOnlyBox);
        }

        private void BuildCycleControl(
            ISleekElement row,
            ConfigEntry entry,
            LocaleContext locale,
            float controlTop,
            float controlHeight)
        {
            ISleekButton cycleButton = Glazier.Get().CreateButton();
            cycleButton.PositionScale_X = 0.52f;
            cycleButton.PositionOffset_X = 10;
            cycleButton.PositionOffset_Y = controlTop;
            cycleButton.SizeScale_X = 0.48f;
            cycleButton.SizeOffset_X = -10;
            cycleButton.SizeOffset_Y = controlHeight;
            cycleButton.TooltipText = locale.T(
                $"{entry.DisplayPath} · 左键下一档 / 右键上一档",
                $"{entry.DisplayPath} · LMB: Next / RMB: Previous");
            cycleButton.Text = $"◀  {entry.GetCurrentCycleLabel()}  ▶";
            row.AddChild(cycleButton);

            void Step(int delta)
            {
                if (entry.StepCycleOption(delta))
                {
                    cycleButton.Text = $"◀  {entry.GetCurrentCycleLabel()}  ▶";
                    MarkUnsavedStatus();
                }
            }

            cycleButton.OnClicked += _ => Step(+1);
            cycleButton.OnRightClicked += _ => Step(-1);
        }

        private void BuildAssetListControl(
            ISleekElement row,
            ConfigEntry entry,
            AssetPickerKind kind,
            LocaleContext locale,
            float controlTop,
            float controlHeight)
        {
            ISleekBox countBox = Glazier.Get().CreateBox();
            countBox.PositionScale_X = 0.52f;
            countBox.PositionOffset_X = 10;
            countBox.PositionOffset_Y = controlTop;
            countBox.SizeScale_X = 0.22f;
            countBox.SizeOffset_X = -14;
            countBox.SizeOffset_Y = controlHeight;
            countBox.FontSize = ESleekFontSize.Small;
            countBox.Text = locale.T(
                $"共 {entry.ListValues.Count} 项",
                $"{entry.ListValues.Count} item(s)");
            row.AddChild(countBox);

            ISleekButton addButton = Glazier.Get().CreateButton();
            addButton.PositionScale_X = 0.74f;
            addButton.PositionOffset_X = 4;
            addButton.PositionOffset_Y = controlTop;
            addButton.SizeScale_X = 0.26f;
            addButton.SizeOffset_X = -4;
            addButton.SizeOffset_Y = controlHeight;
            addButton.Text = kind == AssetPickerKind.Blueprints
                ? locale.T("+ 添加配方", "+ Add Blueprint")
                : locale.T("+ 添加物品", "+ Add Item");
            addButton.TooltipText = kind == AssetPickerKind.Blueprints
                ? locale.T("打开配方选择器，搜索并添加合成配方", "Open Blueprint Picker to search and add recipes")
                : locale.T("打开物品选择器，搜索并添加物品 ID", "Open Item Picker to search and add item IDs");
            addButton.OnClicked += _ => OpenAssetPickerForEntry(entry, kind);
            row.AddChild(addButton);
        }

        private float RenderAssetListItems(ConfigEntry entry, AssetPickerKind kind, LocaleContext locale, float y)
        {
            if (entry.ListValues.Count == 0)
            {
                ISleekLabel emptyHint = Glazier.Get().CreateLabel();
                emptyHint.PositionOffset_X = 16;
                emptyHint.PositionOffset_Y = y;
                emptyHint.SizeScale_X = 1f;
                emptyHint.SizeOffset_X = -24;
                emptyHint.SizeOffset_Y = 24;
                emptyHint.FontSize = ESleekFontSize.Small;
                emptyHint.TextAlignment = TextAnchor.MiddleLeft;
                emptyHint.TextColor = new SleekColor(ESleekTint.FONT, 0.55f);
                emptyHint.Text = locale.T("（当前列表为空）", "(List is empty)");
                configFieldsScrollView.AddChild(emptyHint);
                return y + 26f;
            }

            const float itemRowHeight = 42f;
            const float itemRowGap = 6f;

            for (int i = 0; i < entry.ListValues.Count; i++)
            {
                string rawValue = entry.ListValues[i];
                string capturedVal = rawValue;

                ISleekBox itemCard = Glazier.Get().CreateBox();
                itemCard.PositionOffset_X = 14;
                itemCard.PositionOffset_Y = y;
                itemCard.SizeScale_X = 1f;
                itemCard.SizeOffset_X = -14;
                itemCard.SizeOffset_Y = itemRowHeight;
                configFieldsScrollView.AddChild(itemCard);

                Blueprint bp = kind == AssetPickerKind.Blueprints
                    ? bridge.FindBlueprint(rawValue)
                    : null;

                if (bp != null)
                {
                    assetPicker.PopulateBlueprintFormula(itemCard, bp, itemRowHeight, 24f, 128f, locale);

                    ISleekLabel codeLabel = Glazier.Get().CreateLabel();
                    codeLabel.PositionScale_X = 1f;
                    codeLabel.PositionOffset_X = -124;
                    codeLabel.SizeOffset_X = 76;
                    codeLabel.SizeOffset_Y = itemRowHeight;
                    codeLabel.FontSize = ESleekFontSize.Tiny;
                    codeLabel.TextAlignment = TextAnchor.MiddleRight;
                    codeLabel.TextColor = new SleekColor(ESleekTint.FONT, 0.55f);
                    codeLabel.Text = rawValue;
                    itemCard.AddChild(codeLabel);
                }
                else
                {
                    ItemAsset asset = kind == AssetPickerKind.Items
                        ? bridge.FindItemAsset(rawValue)
                        : null;

                    ISleekImage icon = Glazier.Get().CreateImage();
                    icon.PositionOffset_X = 7;
                    icon.PositionOffset_Y = 7;
                    icon.SizeOffset_X = 28;
                    icon.SizeOffset_Y = 28;
                    icon.TintColor = Color.white;
                    icon.ShouldDestroyTexture = false;
                    itemCard.AddChild(icon);
                    bridge.IconCache.RequestIcon(asset, icon);

                    ISleekLabel nameLabel = Glazier.Get().CreateLabel();
                    nameLabel.PositionOffset_X = 42;
                    nameLabel.SizeScale_X = 1f;
                    nameLabel.SizeOffset_X = -168;
                    nameLabel.SizeOffset_Y = itemRowHeight;
                    nameLabel.TextAlignment = TextAnchor.MiddleLeft;
                    nameLabel.FontSize = ESleekFontSize.Small;
                    nameLabel.Text = asset != null && !string.IsNullOrEmpty(asset.FriendlyName)
                        ? asset.FriendlyName
                        : rawValue;
                    itemCard.AddChild(nameLabel);

                    ISleekLabel valueLabel = Glazier.Get().CreateLabel();
                    valueLabel.PositionScale_X = 1f;
                    valueLabel.PositionOffset_X = -124;
                    valueLabel.SizeOffset_X = 76;
                    valueLabel.SizeOffset_Y = itemRowHeight;
                    valueLabel.TextAlignment = TextAnchor.MiddleRight;
                    valueLabel.FontSize = ESleekFontSize.Tiny;
                    valueLabel.TextColor = new SleekColor(ESleekTint.FONT, 0.55f);
                    valueLabel.Text = rawValue;
                    itemCard.AddChild(valueLabel);
                }

                ISleekButton removeButton = Glazier.Get().CreateButton();
                removeButton.PositionScale_X = 1f;
                removeButton.PositionOffset_X = -40;
                removeButton.PositionOffset_Y = 6;
                removeButton.SizeOffset_X = 32;
                removeButton.SizeOffset_Y = 30;
                removeButton.Text = "X";
                removeButton.TextColor = ESleekTint.BAD;
                removeButton.TooltipText = locale.T($"移除 {rawValue}", $"Remove {rawValue}");
                removeButton.OnClicked += _ =>
                {
                    if (entry.RemoveListValue(capturedVal))
                    {
                        SnapshotCurrentWidgetsToBuffer();
                        RenderCurrentDocumentFields();
                        MarkUnsavedStatus();
                    }
                };
                itemCard.AddChild(removeButton);

                y += itemRowHeight + itemRowGap;
            }

            return y;
        }

        private void OpenAssetPickerForEntry(ConfigEntry entry, AssetPickerKind kind)
        {
            SnapshotCurrentWidgetsToBuffer();
            configFileBar.IsVisible = false;
            configFieldsScrollView.IsVisible = false;

            assetPicker.Open(
                kind,
                entry.GetDisplayLabel(),
                (token, displayText) =>
                {
                    LocaleContext locale = ModuleLocalization.Current();
                    if (entry.AddListValue(token))
                    {
                        SetStatus(locale.T(
                            $"已添加到 {entry.GetDisplayLabel()}: {displayText}（记得点击「保存并生效」）",
                            $"Added to {entry.GetDisplayLabel()}: {displayText} (click \"Save & Apply\")"), isError: false);
                    }
                    else
                    {
                        SetStatus(locale.T(
                            $"列表中已存在: {displayText}",
                            $"Already in list: {displayText}"), isError: false);
                    }
                },
                () =>
                {
                    configFileBar.IsVisible = true;
                    configFieldsScrollView.IsVisible = true;
                    RenderCurrentDocumentFields();
                });
        }

        private void SnapshotCurrentWidgetsToBuffer()
        {
            foreach (KeyValuePair<string, Func<string>> kvp in rawInputReaders)
            {
                bufferedRawInputs[kvp.Key] = kvp.Value();
            }
        }

        private Dictionary<string, string> CollectPendingRawInputs()
        {
            Dictionary<string, string> pending = new Dictionary<string, string>(bufferedRawInputs, StringComparer.Ordinal);
            foreach (KeyValuePair<string, Func<string>> kvp in rawInputReaders)
            {
                pending[kvp.Key] = kvp.Value();
            }

            return pending;
        }

        private void OnClickedReloadConfig(ISleekElement button)
        {
            LocaleContext locale = ModuleLocalization.Current();
            ReloadSelectedModuleConfig();
            SetStatus(locale.T(
                "已从磁盘重新读取配置。",
                "Reloaded configuration from disk."), isError: false);
        }

        private void OnClickedSaveConfig(ISleekElement button)
        {
            if (currentDocument == null)
            {
                return;
            }

            LocaleContext locale = ModuleLocalization.Current();
            Dictionary<string, string> pendingRawInputs = CollectPendingRawInputs();

            if (!currentDocument.TryCommitAndSave(pendingRawInputs, locale, out string errorMessage))
            {
                SetStatus(locale.T(
                    $"保存失败: {errorMessage}",
                    $"Save failed: {errorMessage}"), isError: true);
                return;
            }

            UnturnedLog.info($"[ModuleManager] Saved config: {currentDocument.FilePath}");

            string savedName = currentDocument.RelativeName;
            string hotReloadNote = onHotReloadRequested != null
                ? onHotReloadRequested(selectedModuleIndex, locale)
                : string.Empty;

            ReloadSelectedModuleConfig();
            SetStatus(locale.T(
                $"已保存 {savedName}{hotReloadNote}",
                $"Saved {savedName}{hotReloadNote}"), isError: false);
        }

        private static void UpdateBoolBox(ISleekBox box, bool value, LocaleContext locale)
        {
            box.Text = value
                ? locale.T("已开启 (true)", "Enabled (true)")
                : locale.T("已关闭 (false)", "Disabled (false)");
            box.TextColor = value
                ? new SleekColor(ESleekTint.FONT)
                : new SleekColor(ESleekTint.FONT, 0.55f);
        }

        private void MarkUnsavedStatus()
        {
            LocaleContext locale = ModuleLocalization.Current();
            SetStatus(locale.T(
                "有未保存的配置修改，请点击「保存并生效」。",
                "Unsaved changes. Click \"Save & Apply\" to persist."), isError: false);
        }

        private void SetEditorButtonsEnabled(bool enabled)
        {
            saveConfigButton.IsClickable = enabled;
            reloadConfigButton.IsClickable = enabled;
        }
    }
}
