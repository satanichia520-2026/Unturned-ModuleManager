using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ModuleManager
{
    internal enum ConfigValueKind
    {
        Boolean,
        Integer,
        Float,
        String,
        RawJson
    }

    internal enum ConfigListStorageKind
    {
        CommaSeparatedString,
        IntArray,
        StringArray
    }

    internal sealed class ConfigSectionPlan
    {
        public string Title { get; }
        public string Description { get; }
        public bool HasHeader { get; }
        public List<ConfigEntry> Entries { get; }

        public ConfigSectionPlan(string title, string description, bool hasHeader, List<ConfigEntry> entries)
        {
            Title = title ?? string.Empty;
            Description = description ?? string.Empty;
            HasHeader = hasHeader;
            Entries = entries ?? new List<ConfigEntry>();
        }
    }

    /// <summary>
    /// Flattened editable Config Entry in a module JSON document. Holds zero UI widget references.
    /// </summary>
    internal sealed class ConfigEntry
    {
        public const int MaxEditableRawJsonLength = 16384;

        public string DisplayPath { get; }
        public string[] PathSegments { get; }
        public JProperty Property { get; }
        public ConfigValueKind Kind { get; }
        public ConfigFieldSchema Schema { get; set; }

        public bool BoolValue { get; set; }
        public int IntValue { get; set; }
        public float FloatValue { get; set; }
        public string StringValue { get; set; }
        public ConfigListStorageKind ListStorageKind { get; set; } = ConfigListStorageKind.CommaSeparatedString;
        public List<string> ListValues { get; } = new List<string>();

        public bool IsReadOnlyRawJson =>
            Kind == ConfigValueKind.RawJson
            && EffectiveWidget == ConfigWidgetKind.Auto
            && (StringValue?.Length ?? 0) > MaxEditableRawJsonLength;

        public ConfigEntry(string displayPath, string[] pathSegments, JProperty property, ConfigValueKind kind)
        {
            DisplayPath = displayPath;
            PathSegments = pathSegments ?? new[] { displayPath };
            Property = property;
            Kind = kind;
        }

        public ConfigWidgetKind EffectiveWidget
        {
            get
            {
                if (Schema == null)
                {
                    return ConfigWidgetKind.Auto;
                }

                if (Schema.Widget == ConfigWidgetKind.Cycle && Schema.Options.Count > 0)
                {
                    return ConfigWidgetKind.Cycle;
                }

                if (Schema.Widget == ConfigWidgetKind.ItemList || Schema.Widget == ConfigWidgetKind.BlueprintList)
                {
                    return Schema.Widget;
                }

                return ConfigWidgetKind.Auto;
            }
        }

        public string GetDisplayLabel()
        {
            if (Schema != null && !string.IsNullOrEmpty(Schema.Label))
            {
                return Schema.Label;
            }

            return DisplayPath;
        }

        public string GetDisplayDescription()
        {
            return Schema?.Description ?? string.Empty;
        }

        public string GetRangeHint()
        {
            if (Schema == null || (!Schema.Min.HasValue && !Schema.Max.HasValue))
            {
                return string.Empty;
            }

            string minStr = Schema.Min.HasValue ? FormatBound(Schema.Min.Value) : "-∞";
            string maxStr = Schema.Max.HasValue ? FormatBound(Schema.Max.Value) : "+∞";
            return $"{minStr} ~ {maxStr}";
        }

        public string GetShortKindLabel(LocaleContext locale)
        {
            LocaleContext active = locale ?? LocaleContext.English;
            switch (EffectiveWidget)
            {
                case ConfigWidgetKind.Cycle:
                    return active.T("档位", "Cycle");
                case ConfigWidgetKind.ItemList:
                    return active.T("物品", "Items");
                case ConfigWidgetKind.BlueprintList:
                    return active.T("配方", "Recipes");
            }

            switch (Kind)
            {
                case ConfigValueKind.Boolean:
                    return active.T("布尔", "Bool");
                case ConfigValueKind.Integer:
                    return active.T("整数", "Int");
                case ConfigValueKind.Float:
                    return active.T("小数", "Float");
                case ConfigValueKind.String:
                    return active.T("文本", "Text");
                default:
                    return "JSON";
            }
        }

        public string GetCurrentValueAsString()
        {
            switch (Kind)
            {
                case ConfigValueKind.Boolean:
                    return BoolValue ? "true" : "false";
                case ConfigValueKind.Integer:
                    return IntValue.ToString(CultureInfo.InvariantCulture);
                case ConfigValueKind.Float:
                    return FloatValue.ToString(CultureInfo.InvariantCulture);
                default:
                    return StringValue ?? string.Empty;
            }
        }

        public int GetCurrentOptionIndex()
        {
            if (Schema == null || Schema.Options.Count == 0)
            {
                return -1;
            }

            string current = GetCurrentValueAsString();
            for (int i = 0; i < Schema.Options.Count; i++)
            {
                if (string.Equals(Schema.Options[i].Value, current, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }

            return -1;
        }

        public string GetCurrentCycleLabel()
        {
            if (Schema == null || Schema.Options.Count == 0)
            {
                return GetCurrentValueAsString();
            }

            int idx = GetCurrentOptionIndex();
            return idx >= 0 ? Schema.Options[idx].Label : GetCurrentValueAsString();
        }

        public bool StepCycleOption(int delta)
        {
            if (Schema == null || Schema.Options.Count == 0)
            {
                return false;
            }

            int count = Schema.Options.Count;
            int currentIdx = GetCurrentOptionIndex();
            int nextIdx = currentIdx < 0
                ? 0
                : (((currentIdx + delta) % count) + count) % count;

            return TrySetValueFromString(Schema.Options[nextIdx].Value);
        }

        public bool TrySetValueFromString(string raw)
        {
            switch (Kind)
            {
                case ConfigValueKind.Boolean:
                    if (bool.TryParse(raw, out bool b))
                    {
                        BoolValue = b;
                        return true;
                    }
                    return false;
                case ConfigValueKind.Integer:
                    if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i))
                    {
                        IntValue = i;
                        return true;
                    }
                    return false;
                case ConfigValueKind.Float:
                    if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
                        && !float.IsNaN(f) && !float.IsInfinity(f))
                    {
                        FloatValue = f;
                        return true;
                    }
                    return false;
                default:
                    StringValue = raw ?? string.Empty;
                    return true;
            }
        }

        public void InitializeListStorageFromProperty()
        {
            ListValues.Clear();
            JToken token = Property?.Value;

            if (token is JArray array)
            {
                bool allIntegers = array.Count > 0;
                for (int i = 0; i < array.Count; i++)
                {
                    JToken elem = array[i];
                    if (elem == null || elem.Type == JTokenType.Null)
                    {
                        continue;
                    }

                    if (elem.Type != JTokenType.Integer)
                    {
                        allIntegers = false;
                    }

                    string text = elem.ToString().Trim();
                    if (!string.IsNullOrEmpty(text))
                    {
                        ListValues.Add(text);
                    }
                }

                if (array.Count == 0)
                {
                    ListStorageKind = EffectiveWidget == ConfigWidgetKind.ItemList
                        ? ConfigListStorageKind.IntArray
                        : ConfigListStorageKind.StringArray;
                }
                else
                {
                    ListStorageKind = allIntegers
                        ? ConfigListStorageKind.IntArray
                        : ConfigListStorageKind.StringArray;
                }
            }
            else
            {
                ListStorageKind = ConfigListStorageKind.CommaSeparatedString;
                string raw = token != null && token.Type == JTokenType.String
                    ? token.Value<string>()
                    : (StringValue ?? string.Empty);

                if (!string.IsNullOrWhiteSpace(raw))
                {
                    string[] parts = raw.Split(',');
                    for (int i = 0; i < parts.Length; i++)
                    {
                        string trimmed = parts[i].Trim();
                        if (!string.IsNullOrEmpty(trimmed))
                        {
                            ListValues.Add(trimmed);
                        }
                    }
                }
            }
        }

        public bool AddListValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string trimmed = value.Trim();
            for (int i = 0; i < ListValues.Count; i++)
            {
                if (string.Equals(ListValues[i], trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            ListValues.Add(trimmed);
            SortListValues();
            return true;
        }

        public bool RemoveListValue(string value)
        {
            for (int i = 0; i < ListValues.Count; i++)
            {
                if (string.Equals(ListValues[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    ListValues.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        internal bool TryStageValue(
            bool hasPendingRawInput,
            string pendingRawInput,
            LocaleContext locale,
            out StagedEntryCommit staged,
            out string errorMessage)
        {
            staged = default;
            errorMessage = null;
            LocaleContext active = locale ?? LocaleContext.English;

            try
            {
                ConfigWidgetKind widget = EffectiveWidget;
                if (widget == ConfigWidgetKind.ItemList || widget == ConfigWidgetKind.BlueprintList)
                {
                    JToken listToken = BuildListToken(out string joinedString);
                    staged = new StagedEntryCommit(this, listToken, BoolValue, IntValue, FloatValue, joinedString ?? StringValue);
                    return true;
                }

                if (IsReadOnlyRawJson)
                {
                    JToken preserved = Property?.Value?.DeepClone() ?? JValue.CreateNull();
                    staged = new StagedEntryCommit(this, preserved, BoolValue, IntValue, FloatValue, StringValue);
                    return true;
                }

                switch (Kind)
                {
                    case ConfigValueKind.Boolean:
                    {
                        bool targetBool = BoolValue;
                        if (hasPendingRawInput)
                        {
                            if (!bool.TryParse(pendingRawInput?.Trim(), out targetBool))
                            {
                                errorMessage = active.T(
                                    $"{GetDisplayLabel()} 必须是 true 或 false",
                                    $"{GetDisplayLabel()} must be true or false");
                                return false;
                            }
                        }

                        staged = new StagedEntryCommit(this, new JValue(targetBool), targetBool, IntValue, FloatValue, StringValue);
                        return true;
                    }
                    case ConfigValueKind.Integer:
                    {
                        int targetInt = IntValue;
                        if (hasPendingRawInput)
                        {
                            string raw = pendingRawInput?.Trim() ?? string.Empty;
                            if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out targetInt))
                            {
                                errorMessage = active.T(
                                    $"{GetDisplayLabel()} 必须是有效整数（当前输入: \"{raw}\"）",
                                    $"{GetDisplayLabel()} must be a valid integer (input: \"{raw}\")");
                                return false;
                            }
                        }

                        if (!ValidateRange(targetInt, active, out errorMessage))
                        {
                            return false;
                        }

                        staged = new StagedEntryCommit(this, new JValue(targetInt), BoolValue, targetInt, FloatValue, StringValue);
                        return true;
                    }
                    case ConfigValueKind.Float:
                    {
                        float targetFloat = FloatValue;
                        if (hasPendingRawInput)
                        {
                            string raw = pendingRawInput?.Trim() ?? string.Empty;
                            if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out targetFloat)
                                || float.IsNaN(targetFloat) || float.IsInfinity(targetFloat))
                            {
                                errorMessage = active.T(
                                    $"{GetDisplayLabel()} 必须是有效数值（当前输入: \"{raw}\"）",
                                    $"{GetDisplayLabel()} must be a valid number (input: \"{raw}\")");
                                return false;
                            }
                        }

                        if (float.IsNaN(targetFloat) || float.IsInfinity(targetFloat))
                        {
                            errorMessage = active.T(
                                $"{GetDisplayLabel()} 必须是有效数值",
                                $"{GetDisplayLabel()} must be a valid number");
                            return false;
                        }

                        if (!ValidateRange(targetFloat, active, out errorMessage, tolerance: 0.0001))
                        {
                            return false;
                        }

                        staged = new StagedEntryCommit(this, new JValue(targetFloat), BoolValue, IntValue, targetFloat, StringValue);
                        return true;
                    }
                    case ConfigValueKind.String:
                    {
                        string targetStr = hasPendingRawInput ? (pendingRawInput ?? string.Empty) : (StringValue ?? string.Empty);
                        staged = new StagedEntryCommit(this, new JValue(targetStr), BoolValue, IntValue, FloatValue, targetStr);
                        return true;
                    }
                    case ConfigValueKind.RawJson:
                    {
                        string targetRaw = hasPendingRawInput ? (pendingRawInput ?? string.Empty) : (StringValue ?? string.Empty);
                        JToken parsed = JToken.Parse(string.IsNullOrWhiteSpace(targetRaw) ? "null" : targetRaw);
                        staged = new StagedEntryCommit(this, parsed, BoolValue, IntValue, FloatValue, targetRaw);
                        return true;
                    }
                    default:
                        staged = new StagedEntryCommit(this, Property?.Value?.DeepClone() ?? JValue.CreateNull(), BoolValue, IntValue, FloatValue, StringValue);
                        return true;
                }
            }
            catch (Exception ex)
            {
                errorMessage = $"{GetDisplayLabel()}: {ex.Message}";
                return false;
            }
        }

        private bool ValidateRange(double value, LocaleContext locale, out string errorMessage, double tolerance = 0.0)
        {
            errorMessage = null;
            if (Schema == null)
            {
                return true;
            }

            if (Schema.Min.HasValue && value < Schema.Min.Value - tolerance)
            {
                errorMessage = locale.T(
                    $"{GetDisplayLabel()} 不能小于 {FormatBound(Schema.Min.Value)}",
                    $"{GetDisplayLabel()} cannot be less than {FormatBound(Schema.Min.Value)}");
                return false;
            }

            if (Schema.Max.HasValue && value > Schema.Max.Value + tolerance)
            {
                errorMessage = locale.T(
                    $"{GetDisplayLabel()} 不能大于 {FormatBound(Schema.Max.Value)}",
                    $"{GetDisplayLabel()} cannot be greater than {FormatBound(Schema.Max.Value)}");
                return false;
            }

            return true;
        }

        private JToken BuildListToken(out string joinedString)
        {
            joinedString = null;
            switch (ListStorageKind)
            {
                case ConfigListStorageKind.IntArray:
                {
                    JArray arr = new JArray();
                    for (int i = 0; i < ListValues.Count; i++)
                    {
                        if (int.TryParse(ListValues[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
                        {
                            arr.Add(id);
                        }
                        else
                        {
                            arr.Add(ListValues[i]);
                        }
                    }
                    return arr;
                }
                case ConfigListStorageKind.StringArray:
                {
                    JArray arr = new JArray();
                    for (int i = 0; i < ListValues.Count; i++)
                    {
                        arr.Add(ListValues[i]);
                    }
                    return arr;
                }
                default:
                {
                    joinedString = string.Join(", ", ListValues);
                    return new JValue(joinedString);
                }
            }
        }

        private void SortListValues()
        {
            ListValues.Sort((a, b) =>
            {
                bool aNum = int.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ai);
                bool bNum = int.TryParse(b, NumberStyles.Integer, CultureInfo.InvariantCulture, out int bi);
                if (aNum && bNum)
                {
                    return ai.CompareTo(bi);
                }

                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
        }

        public static string FormatBound(double value)
        {
            if (Math.Abs(value - Math.Round(value)) < 0.0000001)
            {
                return Math.Round(value).ToString(CultureInfo.InvariantCulture);
            }

            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        internal readonly struct StagedEntryCommit
        {
            public readonly ConfigEntry Entry;
            public readonly JToken Token;
            public readonly bool BoolValue;
            public readonly int IntValue;
            public readonly float FloatValue;
            public readonly string StringValue;

            public StagedEntryCommit(
                ConfigEntry entry,
                JToken token,
                bool boolValue,
                int intValue,
                float floatValue,
                string stringValue)
            {
                Entry = entry;
                Token = token;
                BoolValue = boolValue;
                IntValue = intValue;
                FloatValue = floatValue;
                StringValue = stringValue;
            }
        }
    }

    /// <summary>
    /// Deep, zero-Unity Config Workspace module: discovers module config files via allowlist policy,
    /// binds Sidecar Schemas, plans section layout, validates strictly, and commits atomically.
    /// </summary>
    internal sealed class ConfigWorkspace
    {
        private static readonly HashSet<string> AllowedConfigSubdirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "config",
            "configs",
            "settings"
        };

        private static readonly HashSet<string> BuildOutputSubdirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "bin",
            "obj",
            "libs",
            "dist"
        };

        public static List<string> DiscoverConfigFiles(string moduleDirectory)
        {
            List<string> results = new List<string>();
            if (string.IsNullOrEmpty(moduleDirectory) || !Directory.Exists(moduleDirectory))
            {
                return results;
            }

            try
            {
                foreach (string file in Directory.GetFiles(moduleDirectory, "*.json", SearchOption.TopDirectoryOnly))
                {
                    if (!ConfigSchemaDocument.IsSchemaFile(file))
                    {
                        results.Add(file);
                    }
                }

                foreach (string subDir in Directory.GetDirectories(moduleDirectory))
                {
                    string dirName = Path.GetFileName(subDir);
                    if (string.IsNullOrEmpty(dirName) || BuildOutputSubdirectories.Contains(dirName))
                    {
                        continue;
                    }

                    bool isAllowedConfigDir = AllowedConfigSubdirectories.Contains(dirName);
                    foreach (string file in Directory.GetFiles(subDir, "*.json", SearchOption.TopDirectoryOnly))
                    {
                        if (ConfigSchemaDocument.IsSchemaFile(file))
                        {
                            continue;
                        }

                        if (isAllowedConfigDir || HasSidecarSchema(file))
                        {
                            results.Add(file);
                        }
                    }
                }
            }
            catch
            {
                // Ignore unreadable directories.
            }

            return results
                .OrderBy(path => !string.Equals(Path.GetFileName(path), "config.json", StringComparison.OrdinalIgnoreCase))
                .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static bool HasSidecarSchema(string configFilePath)
        {
            string schemaPath = ConfigSchemaDocument.GetSidecarSchemaPath(configFilePath);
            return !string.IsNullOrEmpty(schemaPath) && File.Exists(schemaPath);
        }

        public static ConfigDocument LoadDocument(
            string moduleDirectory,
            string filePath,
            LocaleContext locale,
            out string errorMessage,
            out string schemaWarning)
        {
            errorMessage = null;
            schemaWarning = null;
            LocaleContext activeLocale = locale ?? LocaleContext.English;

            try
            {
                string raw = File.ReadAllText(filePath);
                JToken token = JToken.Parse(raw);
                JObject root = token as JObject;
                if (root == null)
                {
                    errorMessage = activeLocale.T(
                        "JSON 根节点必须是对象（{ ... }）",
                        "JSON root must be an object ({ ... })");
                    return null;
                }

                ConfigSchemaDocument schema = ConfigSchemaDocument.TryLoadForConfig(filePath, activeLocale, out schemaWarning);
                List<ConfigEntry> entries = new List<ConfigEntry>();
                CollectEntries(root, new List<string>(), entries, schema);

                string relativeName = filePath;
                if (!string.IsNullOrEmpty(moduleDirectory)
                    && filePath.StartsWith(moduleDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    relativeName = filePath.Substring(moduleDirectory.Length).TrimStart('\\', '/');
                }

                return new ConfigDocument(filePath, relativeName, root, entries, schema);
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return null;
            }
        }

        private static void CollectEntries(
            JObject obj,
            List<string> prefixSegments,
            List<ConfigEntry> entries,
            ConfigSchemaDocument schema)
        {
            foreach (JProperty property in obj.Properties())
            {
                prefixSegments.Add(property.Name);
                string[] segments = prefixSegments.ToArray();
                string path = string.Join(".", segments);
                JToken value = property.Value;

                if (value is JObject childObject)
                {
                    CollectEntries(childObject, prefixSegments, entries, schema);
                    prefixSegments.RemoveAt(prefixSegments.Count - 1);
                    continue;
                }

                ConfigEntry entry;
                switch (value.Type)
                {
                    case JTokenType.Boolean:
                        entry = new ConfigEntry(path, segments, property, ConfigValueKind.Boolean)
                        {
                            BoolValue = value.Value<bool>()
                        };
                        break;
                    case JTokenType.Integer:
                    {
                        long rawLong = value.Value<long>();
                        if (rawLong >= int.MinValue && rawLong <= int.MaxValue)
                        {
                            entry = new ConfigEntry(path, segments, property, ConfigValueKind.Integer)
                            {
                                IntValue = (int)rawLong
                            };
                        }
                        else
                        {
                            entry = new ConfigEntry(path, segments, property, ConfigValueKind.RawJson)
                            {
                                StringValue = value.ToString(Formatting.None)
                            };
                        }
                        break;
                    }
                    case JTokenType.Float:
                        entry = new ConfigEntry(path, segments, property, ConfigValueKind.Float)
                        {
                            FloatValue = value.Value<float>()
                        };
                        break;
                    case JTokenType.String:
                        entry = new ConfigEntry(path, segments, property, ConfigValueKind.String)
                        {
                            StringValue = value.Value<string>() ?? string.Empty
                        };
                        break;
                    default:
                        entry = new ConfigEntry(path, segments, property, ConfigValueKind.RawJson)
                        {
                            StringValue = value.ToString(Formatting.None)
                        };
                        break;
                }

                if (schema != null)
                {
                    entry.Schema = schema.GetField(path);
                }

                if (entry.EffectiveWidget == ConfigWidgetKind.ItemList
                    || entry.EffectiveWidget == ConfigWidgetKind.BlueprintList)
                {
                    entry.InitializeListStorageFromProperty();
                }

                entries.Add(entry);
                prefixSegments.RemoveAt(prefixSegments.Count - 1);
            }
        }
    }

    internal sealed class ConfigDocument
    {
        public string FilePath { get; }
        public string RelativeName { get; }
        public JObject Root { get; }
        public List<ConfigEntry> Entries { get; }
        public ConfigSchemaDocument Schema { get; }

        internal ConfigDocument(
            string filePath,
            string relativeName,
            JObject root,
            List<ConfigEntry> entries,
            ConfigSchemaDocument schema)
        {
            FilePath = filePath;
            RelativeName = relativeName;
            Root = root;
            Entries = entries;
            Schema = schema;
        }

        public List<ConfigSectionPlan> BuildSectionPlan(LocaleContext locale)
        {
            LocaleContext active = locale ?? LocaleContext.English;
            List<ConfigSectionPlan> plan = new List<ConfigSectionPlan>();

            if (Entries.Count == 0)
            {
                return plan;
            }

            if (Schema == null || Schema.Sections.Count == 0)
            {
                plan.Add(new ConfigSectionPlan(string.Empty, string.Empty, hasHeader: false, new List<ConfigEntry>(Entries)));
                return plan;
            }

            HashSet<ConfigEntry> assigned = new HashSet<ConfigEntry>();
            for (int s = 0; s < Schema.Sections.Count; s++)
            {
                ConfigSectionSchema section = Schema.Sections[s];
                List<ConfigEntry> sectionEntries = new List<ConfigEntry>();
                for (int i = 0; i < Entries.Count; i++)
                {
                    ConfigEntry entry = Entries[i];
                    if (entry.Schema != null
                        && string.Equals(entry.Schema.SectionId, section.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        sectionEntries.Add(entry);
                        assigned.Add(entry);
                    }
                }

                if (sectionEntries.Count > 0)
                {
                    plan.Add(new ConfigSectionPlan(section.Title, section.Description, hasHeader: true, sectionEntries));
                }
            }

            List<ConfigEntry> unsectioned = new List<ConfigEntry>();
            for (int i = 0; i < Entries.Count; i++)
            {
                if (!assigned.Contains(Entries[i]))
                {
                    unsectioned.Add(Entries[i]);
                }
            }

            if (unsectioned.Count > 0)
            {
                bool showOtherHeader = assigned.Count > 0;
                string otherTitle = showOtherHeader ? active.T("其他配置项", "Other Settings") : string.Empty;
                plan.Add(new ConfigSectionPlan(otherTitle, string.Empty, showOtherHeader, unsectioned));
            }

            return plan;
        }

        /// <summary>
        /// Strictly validates every Config Entry into a staging list before mutating memory or writing disk.
        /// If any entry fails parsing, range validation, or JSON parsing, Root and all entries remain untouched.
        /// </summary>
        public bool TryCommitAndSave(
            IReadOnlyDictionary<string, string> pendingRawInputs,
            LocaleContext locale,
            out string errorMessage)
        {
            errorMessage = null;
            List<ConfigEntry.StagedEntryCommit> staged = new List<ConfigEntry.StagedEntryCommit>(Entries.Count);

            for (int i = 0; i < Entries.Count; i++)
            {
                ConfigEntry entry = Entries[i];
                string rawInput = null;
                bool hasRawInput = pendingRawInputs != null && pendingRawInputs.TryGetValue(entry.DisplayPath, out rawInput);

                if (!entry.TryStageValue(hasRawInput, rawInput, locale, out ConfigEntry.StagedEntryCommit commit, out errorMessage))
                {
                    return false;
                }

                staged.Add(commit);
            }

            // Build formatted JSON on a clone first so disk write failures never half-mutate Root.
            JObject rootClone = (JObject)Root.DeepClone();
            for (int i = 0; i < staged.Count; i++)
            {
                SetByPath(rootClone, staged[i].Entry.PathSegments, staged[i].Token.DeepClone());
            }

            try
            {
                string formatted = rootClone.ToString(Formatting.Indented);
                File.WriteAllText(FilePath, formatted);
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                return false;
            }

            // Disk write succeeded — now commit staged values into live Root and Entries.
            for (int i = 0; i < staged.Count; i++)
            {
                ConfigEntry.StagedEntryCommit commit = staged[i];
                commit.Entry.BoolValue = commit.BoolValue;
                commit.Entry.IntValue = commit.IntValue;
                commit.Entry.FloatValue = commit.FloatValue;
                commit.Entry.StringValue = commit.StringValue;
                commit.Entry.Property.Value = commit.Token;
            }

            return true;
        }

        private static void SetByPath(JObject root, string[] segments, JToken value)
        {
            JObject current = root;
            for (int i = 0; i < segments.Length - 1; i++)
            {
                JObject next = current[segments[i]] as JObject;
                if (next == null)
                {
                    next = new JObject();
                    current[segments[i]] = next;
                }
                current = next;
            }

            current[segments[segments.Length - 1]] = value;
        }
    }
}
