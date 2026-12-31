using System;
using System.Collections.Generic;
using SDG.Unturned;
using UnityEngine;

namespace ModuleManager
{
    /// <summary>
    /// Native Glazier Item &amp; Blueprint Picker overlay and blueprint formula row renderer.
    /// Delegates token parsing, filtering, sorting, and DPI-aware width calculation to <see cref="AssetCatalog"/>
    /// and icon caching to <see cref="UnturnedRuntimeBridge.IconCache"/>.
    /// </summary>
    internal sealed class UnturnedAssetPicker
    {
        private readonly UnturnedRuntimeBridge bridge;
        private readonly ISleekElement overlayRoot;
        private readonly ISleekLabel titleLabel;
        private readonly ISleekField searchField;
        private readonly ISleekScrollView resultsScroll;
        private readonly ISleekButton closeButton;

        private List<AssetCatalogEntry> catalogEntries = new List<AssetCatalogEntry>();
        private Action<string, string> onSelected;
        private System.Action onClosed;

        public bool IsOpen => overlayRoot.IsVisible;

        public UnturnedAssetPicker(UnturnedRuntimeBridge bridge, ISleekElement parentColumn)
        {
            this.bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));

            LocaleContext locale = ModuleLocalization.Current();

            overlayRoot = Glazier.Get().CreateFrame();
            overlayRoot.PositionOffset_Y = 66;
            overlayRoot.SizeScale_X = 1f;
            overlayRoot.SizeScale_Y = 1f;
            overlayRoot.SizeOffset_Y = -112;
            overlayRoot.IsVisible = false;
            parentColumn.AddChild(overlayRoot);

            ISleekBox headerBox = Glazier.Get().CreateBox();
            headerBox.SizeScale_X = 1f;
            headerBox.SizeOffset_Y = 40;
            overlayRoot.AddChild(headerBox);

            titleLabel = Glazier.Get().CreateLabel();
            titleLabel.PositionOffset_X = 12;
            titleLabel.SizeScale_X = 1f;
            titleLabel.SizeOffset_X = -110;
            titleLabel.SizeOffset_Y = 40;
            titleLabel.TextAlignment = TextAnchor.MiddleLeft;
            titleLabel.FontSize = ESleekFontSize.Medium;
            headerBox.AddChild(titleLabel);

            closeButton = Glazier.Get().CreateButton();
            closeButton.PositionScale_X = 1f;
            closeButton.PositionOffset_X = -96;
            closeButton.PositionOffset_Y = 4;
            closeButton.SizeOffset_X = 90;
            closeButton.SizeOffset_Y = 32;
            closeButton.Text = locale.T("关闭", "Close");
            closeButton.OnClicked += _ => Close();
            headerBox.AddChild(closeButton);

            searchField = Glazier.Get().CreateStringField();
            searchField.PositionOffset_Y = 48;
            searchField.SizeScale_X = 1f;
            searchField.SizeOffset_Y = 34;
            searchField.PlaceholderText = locale.T(
                "输入名称、ID 或描述进行搜索...",
                "Search by name, ID, or description...");
            searchField.OnTextChanged += (_, text) => RebuildResults(text);
            overlayRoot.AddChild(searchField);

            resultsScroll = Glazier.Get().CreateScrollView();
            resultsScroll.PositionOffset_Y = 90;
            resultsScroll.SizeScale_X = 1f;
            resultsScroll.SizeScale_Y = 1f;
            resultsScroll.SizeOffset_Y = -90;
            resultsScroll.ScaleContentToWidth = true;
            overlayRoot.AddChild(resultsScroll);
        }

        public void Open(
            AssetPickerKind kind,
            string fieldDisplayName,
            Action<string, string> onItemSelected,
            System.Action onPickerClosed)
        {
            onSelected = onItemSelected;
            onClosed = onPickerClosed;

            LocaleContext locale = ModuleLocalization.Current();
            string kindTitle = kind == AssetPickerKind.Blueprints
                ? locale.T("选择合成配方", "Select Blueprint")
                : locale.T("选择物品", "Select Item");

            titleLabel.Text = string.IsNullOrEmpty(fieldDisplayName)
                ? kindTitle
                : $"{kindTitle} · {fieldDisplayName}";

            closeButton.Text = locale.T("关闭", "Close");
            searchField.PlaceholderText = locale.T(
                "输入名称、ID 或描述进行搜索...",
                "Search by name, ID, or description...");
            searchField.Text = string.Empty;

            catalogEntries = bridge.SnapshotAssetCatalog(kind);
            overlayRoot.IsVisible = true;
            RebuildResults(string.Empty);
        }

        public void Close()
        {
            if (!overlayRoot.IsVisible)
            {
                return;
            }

            overlayRoot.IsVisible = false;
            resultsScroll.RemoveAllChildren();
            catalogEntries.Clear();

            System.Action callback = onClosed;
            onSelected = null;
            onClosed = null;
            callback?.Invoke();
        }

        /// <summary>
        /// Renders a single blueprint formula row ([icon] Material x N + ... = [icon] Output x M)
        /// inside the provided native Glazier parent box or button using DPI-aware width limits.
        /// </summary>
        public void PopulateBlueprintFormula(
            ISleekElement parent,
            Blueprint bp,
            float rowHeight,
            float iconSize,
            float rightReservePx,
            LocaleContext locale)
        {
            if (parent == null || bp == null)
            {
                return;
            }

            LocaleContext active = locale ?? LocaleContext.English;
            float cx = 8f;
            float maxX = bridge.GetFormulaMaxWidth(rightReservePx);
            bool truncated = false;

            if (bp.supplies != null)
            {
                for (int i = 0; i < bp.supplies.Length; i++)
                {
                    BlueprintSupply supply = bp.supplies[i];
                    if (supply == null)
                    {
                        continue;
                    }

                    if (cx > maxX)
                    {
                        truncated = true;
                        break;
                    }

                    cx = AddFormulaIngredient(parent, cx, rowHeight, iconSize, supply.FindItemAsset(), supply.amount, active);
                    if (i < bp.supplies.Length - 1)
                    {
                        cx = AddFormulaSymbol(parent, cx, rowHeight, "+");
                    }
                }
            }

            if (!truncated && bp.outputs != null && bp.outputs.Length > 0)
            {
                cx = AddFormulaSymbol(parent, cx, rowHeight, "=");
                for (int i = 0; i < bp.outputs.Length; i++)
                {
                    BlueprintOutput output = bp.outputs[i];
                    if (output == null)
                    {
                        continue;
                    }

                    if (cx > maxX)
                    {
                        truncated = true;
                        break;
                    }

                    cx = AddFormulaIngredient(parent, cx, rowHeight, iconSize, output.FindItemAsset(), output.amount, active);
                    if (i < bp.outputs.Length - 1)
                    {
                        cx = AddFormulaSymbol(parent, cx, rowHeight, "+");
                    }
                }
            }

            if (truncated)
            {
                AddFormulaSymbol(parent, cx, rowHeight, "…");
            }
        }

        private float AddFormulaIngredient(
            ISleekElement parent,
            float x,
            float rowHeight,
            float iconSize,
            ItemAsset asset,
            int amount,
            LocaleContext locale)
        {
            ISleekImage icon = Glazier.Get().CreateImage();
            icon.PositionOffset_X = x;
            icon.PositionOffset_Y = (rowHeight - iconSize) * 0.5f;
            icon.SizeOffset_X = iconSize;
            icon.SizeOffset_Y = iconSize;
            icon.TintColor = Color.white;
            icon.ShouldDestroyTexture = false;
            parent.AddChild(icon);
            bridge.IconCache.RequestIcon(asset, icon);

            string name = (asset != null && !string.IsNullOrEmpty(asset.FriendlyName))
                ? asset.FriendlyName
                : locale.T("未知", "Unknown");
            string text = $"{name} x{amount}";
            float textWidth = Mathf.Clamp(AssetCatalog.EstimateLabelWidth(text), 46f, 180f);

            ISleekLabel label = Glazier.Get().CreateLabel();
            label.PositionOffset_X = x + iconSize + 4f;
            label.SizeOffset_X = textWidth;
            label.SizeOffset_Y = rowHeight;
            label.FontSize = ESleekFontSize.Small;
            label.TextAlignment = TextAnchor.MiddleLeft;
            label.Text = text;
            parent.AddChild(label);

            return x + iconSize + 4f + textWidth + 4f;
        }

        private static float AddFormulaSymbol(ISleekElement parent, float x, float rowHeight, string symbol)
        {
            ISleekLabel label = Glazier.Get().CreateLabel();
            label.PositionOffset_X = x;
            label.SizeOffset_X = 18f;
            label.SizeOffset_Y = rowHeight;
            label.FontSize = ESleekFontSize.Small;
            label.TextAlignment = TextAnchor.MiddleCenter;
            label.TextColor = new SleekColor(ESleekTint.FONT, 0.7f);
            label.Text = symbol;
            parent.AddChild(label);
            return x + 20f;
        }

        private void RebuildResults(string rawQuery)
        {
            resultsScroll.RemoveAllChildren();
            LocaleContext locale = ModuleLocalization.Current();
            AssetQueryResult queryResult = AssetCatalog.Query(catalogEntries, rawQuery);

            float y = 0f;
            const float rowHeight = 42f;
            const float rowGap = 6f;

            for (int i = 0; i < queryResult.VisibleEntries.Count; i++)
            {
                AssetCatalogEntry entry = queryResult.VisibleEntries[i];
                AssetCatalogEntry captured = entry;

                ISleekButton rowButton = Glazier.Get().CreateButton();
                rowButton.PositionOffset_Y = y;
                rowButton.SizeScale_X = 1f;
                rowButton.SizeOffset_Y = rowHeight;
                rowButton.TooltipText = entry.DisplayText;
                rowButton.OnClicked += _ => onSelected?.Invoke(captured.Token, captured.DisplayText);
                resultsScroll.AddChild(rowButton);

                if (entry.IsBlueprint)
                {
                    Blueprint bp = bridge.FindBlueprint(entry.BlueprintOwnerId, entry.BlueprintIndex);
                    if (bp != null)
                    {
                        PopulateBlueprintFormula(rowButton, bp, rowHeight, 24f, 96f, locale);
                    }

                    ISleekLabel codeLabel = Glazier.Get().CreateLabel();
                    codeLabel.PositionScale_X = 1f;
                    codeLabel.PositionOffset_X = -92;
                    codeLabel.SizeOffset_X = 84;
                    codeLabel.SizeOffset_Y = rowHeight;
                    codeLabel.FontSize = ESleekFontSize.Tiny;
                    codeLabel.TextAlignment = TextAnchor.MiddleRight;
                    codeLabel.TextColor = new SleekColor(ESleekTint.FONT, 0.55f);
                    codeLabel.Text = entry.Token;
                    rowButton.AddChild(codeLabel);
                }
                else
                {
                    ISleekImage icon = Glazier.Get().CreateImage();
                    icon.PositionOffset_X = 8;
                    icon.PositionOffset_Y = 7;
                    icon.SizeOffset_X = 28;
                    icon.SizeOffset_Y = 28;
                    icon.TintColor = Color.white;
                    icon.ShouldDestroyTexture = false;
                    rowButton.AddChild(icon);
                    bridge.IconCache.RequestIcon(bridge.FindItemAsset(entry.PrimaryIconItemId), icon);

                    ISleekLabel nameLabel = Glazier.Get().CreateLabel();
                    nameLabel.PositionOffset_X = 44;
                    nameLabel.SizeScale_X = 1f;
                    nameLabel.SizeOffset_X = -56;
                    nameLabel.SizeOffset_Y = rowHeight;
                    nameLabel.FontSize = ESleekFontSize.Default;
                    nameLabel.TextAlignment = TextAnchor.MiddleLeft;
                    nameLabel.Text = entry.DisplayText;
                    rowButton.AddChild(nameLabel);
                }

                y += rowHeight + rowGap;
            }

            if (queryResult.TotalMatched == 0)
            {
                ISleekBox emptyBox = Glazier.Get().CreateBox();
                emptyBox.PositionOffset_Y = y;
                emptyBox.SizeScale_X = 1f;
                emptyBox.SizeOffset_Y = 44;
                emptyBox.Text = locale.T("未找到匹配的条目。", "No matching entries found.");
                resultsScroll.AddChild(emptyBox);
                y += 50f;
            }
            else if (queryResult.IsTruncated)
            {
                ISleekLabel hint = Glazier.Get().CreateLabel();
                hint.PositionOffset_Y = y;
                hint.SizeScale_X = 1f;
                hint.SizeOffset_Y = 28;
                hint.FontSize = ESleekFontSize.Small;
                hint.TextAlignment = TextAnchor.MiddleLeft;
                hint.TextColor = new SleekColor(ESleekTint.FONT, 0.65f);
                hint.Text = locale.T(
                    $"仅显示前 {queryResult.VisibleEntries.Count} / {queryResult.TotalMatched} 条，请输入关键词缩小范围。",
                    $"Showing first {queryResult.VisibleEntries.Count} of {queryResult.TotalMatched} entries. Type a keyword to narrow down.");
                resultsScroll.AddChild(hint);
                y += 32f;
            }

            resultsScroll.ContentSizeOffset = new Vector2(0f, Mathf.Max(0f, y));
            resultsScroll.ScrollToTop();
        }
    }
}
