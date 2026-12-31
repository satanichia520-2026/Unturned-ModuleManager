using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ModuleManager
{
    internal enum AssetPickerKind
    {
        Items,
        Blueprints
    }

    /// <summary>
    /// Pure Asset Token codec for Unturned items ("363") and blueprints ("363:0").
    /// </summary>
    internal static class AssetTokenCodec
    {
        public static bool TryParseItemId(string rawToken, out ushort itemId)
        {
            itemId = 0;
            if (string.IsNullOrWhiteSpace(rawToken))
            {
                return false;
            }

            return ushort.TryParse(rawToken.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out itemId)
                && itemId > 0;
        }

        public static bool TryParseBlueprintToken(string rawToken, out ushort ownerId, out byte blueprintIndex)
        {
            ownerId = 0;
            blueprintIndex = 0;
            if (string.IsNullOrWhiteSpace(rawToken))
            {
                return false;
            }

            string trimmed = rawToken.Trim();
            int colon = trimmed.IndexOf(':');
            if (colon <= 0 || colon >= trimmed.Length - 1)
            {
                return false;
            }

            return ushort.TryParse(trimmed.Substring(0, colon), NumberStyles.Integer, CultureInfo.InvariantCulture, out ownerId)
                && ownerId > 0
                && byte.TryParse(trimmed.Substring(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out blueprintIndex);
        }

        public static string FormatItemToken(ushort itemId)
        {
            return itemId.ToString(CultureInfo.InvariantCulture);
        }

        public static string FormatBlueprintToken(ushort ownerId, byte blueprintIndex)
        {
            return $"{ownerId.ToString(CultureInfo.InvariantCulture)}:{blueprintIndex.ToString(CultureInfo.InvariantCulture)}";
        }
    }

    internal readonly struct AssetItemDescriptor
    {
        public readonly ushort Id;
        public readonly string FriendlyName;
        public readonly string InternalName;
        public readonly string Description;

        public AssetItemDescriptor(ushort id, string friendlyName, string internalName, string description)
        {
            Id = id;
            FriendlyName = friendlyName ?? string.Empty;
            InternalName = internalName ?? string.Empty;
            Description = description ?? string.Empty;
        }
    }

    internal readonly struct AssetIngredientDescriptor
    {
        public readonly ushort ItemId;
        public readonly string FriendlyName;
        public readonly int Amount;

        public AssetIngredientDescriptor(ushort itemId, string friendlyName, int amount)
        {
            ItemId = itemId;
            FriendlyName = friendlyName ?? string.Empty;
            Amount = amount;
        }
    }

    internal sealed class AssetBlueprintDescriptor
    {
        public ushort OwnerId { get; }
        public string OwnerFriendlyName { get; }
        public byte BlueprintIndex { get; }
        public IReadOnlyList<AssetIngredientDescriptor> Supplies { get; }
        public IReadOnlyList<AssetIngredientDescriptor> Outputs { get; }

        public AssetBlueprintDescriptor(
            ushort ownerId,
            string ownerFriendlyName,
            byte blueprintIndex,
            IReadOnlyList<AssetIngredientDescriptor> supplies,
            IReadOnlyList<AssetIngredientDescriptor> outputs)
        {
            OwnerId = ownerId;
            OwnerFriendlyName = ownerFriendlyName ?? string.Empty;
            BlueprintIndex = blueprintIndex;
            Supplies = supplies ?? Array.Empty<AssetIngredientDescriptor>();
            Outputs = outputs ?? Array.Empty<AssetIngredientDescriptor>();
        }
    }

    internal sealed class AssetCatalogEntry
    {
        public string DisplayText { get; }
        public string SearchText { get; }
        public string Token { get; }
        public ushort PrimaryIconItemId { get; }
        public ushort BlueprintOwnerId { get; }
        public byte BlueprintIndex { get; }
        public bool IsBlueprint { get; }

        public AssetCatalogEntry(
            string displayText,
            string searchText,
            string token,
            ushort primaryIconItemId,
            bool isBlueprint = false,
            ushort blueprintOwnerId = 0,
            byte blueprintIndex = 0)
        {
            DisplayText = displayText ?? string.Empty;
            SearchText = searchText ?? string.Empty;
            Token = token ?? string.Empty;
            PrimaryIconItemId = primaryIconItemId;
            IsBlueprint = isBlueprint;
            BlueprintOwnerId = blueprintOwnerId;
            BlueprintIndex = blueprintIndex;
        }
    }

    internal sealed class AssetQueryResult
    {
        public List<AssetCatalogEntry> VisibleEntries { get; }
        public int TotalMatched { get; }
        public bool IsTruncated => TotalMatched > VisibleEntries.Count;

        public AssetQueryResult(List<AssetCatalogEntry> visibleEntries, int totalMatched)
        {
            VisibleEntries = visibleEntries;
            TotalMatched = totalMatched;
        }
    }

    /// <summary>
    /// Deep, zero-Unity Asset Catalog module: builds sorted item/blueprint lists, filters invalid recipes,
    /// performs capped case-insensitive search, and computes DPI-aware formula row widths.
    /// </summary>
    internal static class AssetCatalog
    {
        public const int DefaultDisplayLimit = 180;
        public const int FilteredDisplayLimit = 300;

        public static List<AssetCatalogEntry> BuildItems(IEnumerable<AssetItemDescriptor> items)
        {
            List<AssetCatalogEntry> entries = new List<AssetCatalogEntry>();
            if (items == null)
            {
                return entries;
            }

            foreach (AssetItemDescriptor item in items)
            {
                if (item.Id == 0 || string.IsNullOrWhiteSpace(item.FriendlyName))
                {
                    continue;
                }

                string idToken = AssetTokenCodec.FormatItemToken(item.Id);
                entries.Add(new AssetCatalogEntry(
                    displayText: $"{item.FriendlyName}  [{idToken}]",
                    searchText: $"{idToken} {item.FriendlyName} {item.InternalName} {item.Description}",
                    token: idToken,
                    primaryIconItemId: item.Id));
            }

            entries.Sort((a, b) =>
            {
                int cmp = string.Compare(a.DisplayText, b.DisplayText, StringComparison.OrdinalIgnoreCase);
                return cmp != 0 ? cmp : string.Compare(a.Token, b.Token, StringComparison.Ordinal);
            });

            return entries;
        }

        public static List<AssetCatalogEntry> BuildBlueprints(IEnumerable<AssetBlueprintDescriptor> blueprints)
        {
            List<AssetCatalogEntry> entries = new List<AssetCatalogEntry>();
            if (blueprints == null)
            {
                return entries;
            }

            StringBuilder searchBuilder = new StringBuilder(128);
            foreach (AssetBlueprintDescriptor bp in blueprints)
            {
                if (!IsBlueprintValid(bp))
                {
                    continue;
                }

                string token = AssetTokenCodec.FormatBlueprintToken(bp.OwnerId, bp.BlueprintIndex);
                searchBuilder.Clear();
                searchBuilder.Append(token).Append(' ').Append(bp.OwnerFriendlyName);

                for (int s = 0; s < bp.Supplies.Count; s++)
                {
                    AssetIngredientDescriptor sup = bp.Supplies[s];
                    searchBuilder.Append(' ').Append(sup.ItemId).Append(' ').Append(sup.FriendlyName);
                }

                ushort primaryIconId = bp.OwnerId;
                string primaryOutName = bp.OwnerFriendlyName;
                for (int o = 0; o < bp.Outputs.Count; o++)
                {
                    AssetIngredientDescriptor output = bp.Outputs[o];
                    if (o == 0)
                    {
                        primaryIconId = output.ItemId;
                        primaryOutName = output.FriendlyName;
                    }
                    searchBuilder.Append(' ').Append(output.ItemId).Append(' ').Append(output.FriendlyName);
                }

                string display = $"{primaryOutName} ({token})";
                entries.Add(new AssetCatalogEntry(
                    displayText: display,
                    searchText: searchBuilder.ToString(),
                    token: token,
                    primaryIconItemId: primaryIconId,
                    isBlueprint: true,
                    blueprintOwnerId: bp.OwnerId,
                    blueprintIndex: bp.BlueprintIndex));
            }

            entries.Sort((a, b) => string.Compare(a.DisplayText, b.DisplayText, StringComparison.OrdinalIgnoreCase));
            return entries;
        }

        public static bool IsBlueprintValid(AssetBlueprintDescriptor bp)
        {
            if (bp == null || bp.OwnerId == 0 || bp.Supplies == null || bp.Supplies.Count == 0
                || bp.Outputs == null || bp.Outputs.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < bp.Supplies.Count; i++)
            {
                if (bp.Supplies[i].ItemId == 0 || string.IsNullOrWhiteSpace(bp.Supplies[i].FriendlyName))
                {
                    return false;
                }
            }

            for (int i = 0; i < bp.Outputs.Count; i++)
            {
                if (bp.Outputs[i].ItemId == 0 || string.IsNullOrWhiteSpace(bp.Outputs[i].FriendlyName))
                {
                    return false;
                }
            }

            return true;
        }

        public static AssetQueryResult Query(
            IReadOnlyList<AssetCatalogEntry> catalog,
            string rawQuery,
            int defaultLimit = DefaultDisplayLimit,
            int filteredLimit = FilteredDisplayLimit)
        {
            List<AssetCatalogEntry> visible = new List<AssetCatalogEntry>();
            if (catalog == null || catalog.Count == 0)
            {
                return new AssetQueryResult(visible, 0);
            }

            string query = rawQuery != null ? rawQuery.Trim() : string.Empty;
            bool hasQuery = query.Length > 0;
            int limit = Math.Max(1, hasQuery ? filteredLimit : defaultLimit);
            int matched = 0;

            for (int i = 0; i < catalog.Count; i++)
            {
                AssetCatalogEntry entry = catalog[i];
                if (hasQuery && entry.SearchText.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                matched++;
                if (visible.Count < limit)
                {
                    visible.Add(entry);
                }
            }

            return new AssetQueryResult(visible, matched);
        }

        public static float EstimateLabelWidth(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 40f;
            }

            float width = 8f;
            for (int i = 0; i < text.Length; i++)
            {
                width += text[i] > 127 ? 13f : 7.5f;
            }

            return width;
        }

        /// <summary>
        /// Computes available horizontal space for blueprint formula rows inside the right column,
        /// adapting cleanly to both screen resolution and Unturned GraphicsSettings.userInterfaceScale.
        /// </summary>
        public static float ComputeFormulaMaxWidth(float screenWidth, float uiScale, float rightReservePx)
        {
            float safeScale = uiScale > 0.25f ? uiScale : 1f;
            float safeScreenWidth = screenWidth > 320f ? screenWidth : 1920f;
            float virtualScreenWidth = safeScreenWidth / safeScale;
            float rightColumnInnerWidth = Math.Max(420f, (virtualScreenWidth - 20f) * 0.60f - 44f);
            return Math.Max(220f, rightColumnInnerWidth - Math.Max(0f, rightReservePx));
        }
    }
}
