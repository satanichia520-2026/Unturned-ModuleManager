using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace ModuleManager
{
    internal enum ConfigWidgetKind
    {
        Auto,
        Cycle,
        ItemList,
        BlueprintList
    }

    internal sealed class ConfigSectionSchema
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
    }

    internal sealed class ConfigOptionSchema
    {
        public string Value { get; set; }
        public string Label { get; set; }
    }

    internal sealed class ConfigFieldSchema
    {
        public string Path { get; set; }
        public string SectionId { get; set; }
        public string Label { get; set; }
        public string Description { get; set; }
        public ConfigWidgetKind Widget { get; set; } = ConfigWidgetKind.Auto;
        public double? Min { get; set; }
        public double? Max { get; set; }
        public List<ConfigOptionSchema> Options { get; } = new List<ConfigOptionSchema>();
    }

    /// <summary>
    /// Pure, runtime-agnostic Sidecar Schema (&lt;configName&gt;.schema.json) parser providing localized labels,
    /// descriptions, section grouping, numeric ranges, cycle options, and Asset Token pickers.
    /// </summary>
    internal sealed class ConfigSchemaDocument
    {
        public string SchemaPath { get; private set; }
        public string Title { get; private set; }
        public string Description { get; private set; }
        public List<ConfigSectionSchema> Sections { get; } = new List<ConfigSectionSchema>();
        public Dictionary<string, ConfigFieldSchema> Fields { get; } =
            new Dictionary<string, ConfigFieldSchema>(StringComparer.OrdinalIgnoreCase);

        public ConfigFieldSchema GetField(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            return Fields.TryGetValue(path, out ConfigFieldSchema field) ? field : null;
        }

        public static string GetSidecarSchemaPath(string configFilePath)
        {
            if (string.IsNullOrEmpty(configFilePath))
            {
                return null;
            }

            string dir = Path.GetDirectoryName(configFilePath) ?? string.Empty;
            string stem = Path.GetFileNameWithoutExtension(configFilePath);
            return Path.Combine(dir, stem + ".schema.json");
        }

        public static bool IsSchemaFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return false;
            }

            return filePath.EndsWith(".schema.json", StringComparison.OrdinalIgnoreCase);
        }

        public static ConfigSchemaDocument TryLoadForConfig(
            string configFilePath,
            LocaleContext locale,
            out string warningMessage)
        {
            warningMessage = null;
            string schemaPath = GetSidecarSchemaPath(configFilePath);
            if (string.IsNullOrEmpty(schemaPath) || !File.Exists(schemaPath))
            {
                return null;
            }

            try
            {
                string raw = File.ReadAllText(schemaPath);
                return Parse(raw, locale, schemaPath, out warningMessage);
            }
            catch (Exception ex)
            {
                warningMessage = $"Failed to load schema file '{schemaPath}': {ex.Message}";
                return null;
            }
        }

        public static ConfigSchemaDocument Parse(
            string rawJson,
            LocaleContext locale,
            string schemaPath,
            out string errorMessage)
        {
            errorMessage = null;
            LocaleContext activeLocale = locale ?? LocaleContext.English;

            try
            {
                JObject root = JToken.Parse(rawJson) as JObject;
                if (root == null)
                {
                    errorMessage = $"Schema root must be a JSON object: {schemaPath}";
                    return null;
                }

                ConfigSchemaDocument doc = new ConfigSchemaDocument
                {
                    SchemaPath = schemaPath ?? string.Empty,
                    Title = activeLocale.Resolve(root["title"], string.Empty),
                    Description = activeLocale.Resolve(root["description"], string.Empty)
                };

                if (root["sections"] is JArray sectionArray)
                {
                    for (int i = 0; i < sectionArray.Count; i++)
                    {
                        JObject secObj = sectionArray[i] as JObject;
                        if (secObj == null)
                        {
                            continue;
                        }

                        string id = secObj.Value<string>("id");
                        if (string.IsNullOrWhiteSpace(id))
                        {
                            continue;
                        }

                        string trimmedId = id.Trim();
                        doc.Sections.Add(new ConfigSectionSchema
                        {
                            Id = trimmedId,
                            Title = activeLocale.Resolve(secObj["title"], trimmedId),
                            Description = activeLocale.Resolve(secObj["description"], string.Empty)
                        });
                    }
                }

                if (root["fields"] is JObject fieldsObj)
                {
                    foreach (JProperty prop in fieldsObj.Properties())
                    {
                        JObject fieldObj = prop.Value as JObject;
                        if (fieldObj == null)
                        {
                            continue;
                        }

                        ConfigFieldSchema field = new ConfigFieldSchema
                        {
                            Path = prop.Name,
                            SectionId = fieldObj.Value<string>("section")?.Trim() ?? string.Empty,
                            Label = activeLocale.Resolve(fieldObj["label"], string.Empty),
                            Description = activeLocale.Resolve(fieldObj["description"], string.Empty),
                            Widget = ParseWidgetKind(fieldObj.Value<string>("widget")),
                            Min = TryReadNullableDouble(fieldObj["min"]),
                            Max = TryReadNullableDouble(fieldObj["max"])
                        };

                        if (fieldObj["options"] is JArray optionsArr)
                        {
                            for (int i = 0; i < optionsArr.Count; i++)
                            {
                                JToken optToken = optionsArr[i];
                                if (optToken == null)
                                {
                                    continue;
                                }

                                if (optToken is JObject optObj)
                                {
                                    string val = optObj["value"]?.ToString();
                                    if (val == null)
                                    {
                                        continue;
                                    }

                                    string lbl = activeLocale.Resolve(optObj["label"], val);
                                    field.Options.Add(new ConfigOptionSchema
                                    {
                                        Value = val,
                                        Label = string.IsNullOrEmpty(lbl) ? val : lbl
                                    });
                                }
                                else
                                {
                                    string val = optToken.ToString();
                                    field.Options.Add(new ConfigOptionSchema
                                    {
                                        Value = val,
                                        Label = val
                                    });
                                }
                            }
                        }

                        if (field.Widget == ConfigWidgetKind.Auto && field.Options.Count > 0)
                        {
                            field.Widget = ConfigWidgetKind.Cycle;
                        }

                        doc.Fields[prop.Name] = field;
                    }
                }

                return doc;
            }
            catch (Exception ex)
            {
                errorMessage = $"Failed to parse schema '{schemaPath}': {ex.Message}";
                return null;
            }
        }

        private static ConfigWidgetKind ParseWidgetKind(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return ConfigWidgetKind.Auto;
            }

            switch (raw.Trim().ToLowerInvariant())
            {
                case "cycle":
                case "enum":
                case "select":
                    return ConfigWidgetKind.Cycle;
                case "item_list":
                case "itemlist":
                case "unturned.itemlist":
                    return ConfigWidgetKind.ItemList;
                case "blueprint_list":
                case "blueprintlist":
                case "unturned.blueprintlist":
                    return ConfigWidgetKind.BlueprintList;
                default:
                    return ConfigWidgetKind.Auto;
            }
        }

        private static double? TryReadNullableDouble(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return null;
            }

            if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
            {
                return token.Value<double>();
            }

            return null;
        }
    }
}
