using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;

namespace ModuleManager.Tests
{
    internal static class Program
    {
        private static int passed;
        private static int failed;

        private static int Main()
        {
            Run("LocaleContext.Canonicalize maps Unturned and OS languages", TestLocaleCanonicalize);
            Run("LocaleContext.Resolve obeys prioritized multilingual fallback", TestLocaleResolveFallback);

            Run("ConfigSchema.Parse reads bilingual metadata, aliases and auto-cycle", TestSchemaParse);
            Run("ConfigSchema.Parse returns error on invalid JSON without throwing", TestSchemaMalformed);

            Run("ConfigWorkspace.DiscoverConfigFiles enforces allowlist and skips waypoints", TestWorkspaceDiscoveryAllowlist);
            Run("ConfigDocument flattens nested objects and preserves keys containing dots", TestDocumentNestedAndDottedKeys);
            Run("ConfigDocument.BuildSectionPlan groups sections and appends Other Settings", TestDocumentSectionPlan);
            Run("ConfigEntry.StepCycleOption wraps forward and backward", TestCycleStepping);
            Run("ConfigEntry preserves IntArray, StringArray and CommaSeparated list storage", TestListStoragePreservation);
            Run("ConfigEntry.FormatBound preserves small decimal precision", TestFormatBoundPrecision);
            Run("ConfigDocument.TryCommitAndSave is strictly atomic on invalid integer input", TestAtomicSaveRejectsInvalidInt);
            Run("ConfigDocument.TryCommitAndSave is strictly atomic on out-of-range float and NaN", TestAtomicSaveRejectsOutOfRangeFloat);
            Run("ConfigDocument.TryCommitAndSave rejects invalid RawJson without touching disk", TestAtomicSaveRejectsInvalidRawJson);
            Run("ConfigDocument.TryCommitAndSave preserves oversized read-only RawJson untouched", TestOversizedRawJsonPreserved);

            Run("WorkshopReloadCoordinator completes happy path with single-decimal elapsed time", TestWorkshopReloadHappyPath);
            Run("WorkshopReloadCoordinator emits progress only on phase transitions", TestWorkshopReloadNoFrameSpam);
            Run("WorkshopReloadCoordinator rejects concurrent or busy-assets begin", TestWorkshopReloadRejectsBusy);
            Run("WorkshopReloadCoordinator restores flags on pre-reload timeout without calling RequestReloadAllAssets", TestWorkshopReloadPreWaitTimeout);
            Run("WorkshopReloadCoordinator proceeds cleanly if Steam query times out", TestWorkshopReloadQueryTimeout);
            Run("WorkshopReloadCoordinator.AbortAndRestore restores flags before RequestReloadAllAssets", TestWorkshopReloadAbortBeforeRequest);
            Run("WorkshopReloadCoordinator.AbortAndRestore preserves flags after RequestReloadAllAssets", TestWorkshopReloadAbortAfterRequest);

            Run("AssetTokenCodec parses and formats item and blueprint tokens strictly", TestAssetTokenCodec);
            Run("AssetCatalog filters invalid items/blueprints and caps search results", TestAssetCatalogBuildAndQuery);
            Run("AssetCatalog.ComputeFormulaMaxWidth adapts to resolution and UI scale", TestFormulaMaxWidthScaling);

            Console.WriteLine();
            Console.WriteLine($"ModuleManager.Tests summary: {passed} passed, {failed} failed.");
            return failed == 0 ? 0 : 1;
        }

        #region LocaleContext Tests

        private static void TestLocaleCanonicalize()
        {
            AssertEqual("zh-CN", LocaleContext.Canonicalize("Schinese"));
            AssertEqual("zh-TW", LocaleContext.Canonicalize("Tchinese"));
            AssertEqual("en", LocaleContext.Canonicalize("English"));
            AssertEqual("ja", LocaleContext.Canonicalize("Japanese"));
            AssertEqual("ko", LocaleContext.Canonicalize("Koreana"));
            AssertEqual("zh-CN", LocaleContext.Canonicalize("", "zh-CN"));

            LocaleContext zh = new LocaleContext("Schinese");
            AssertTrue(zh.IsChinese, "Schinese should be Chinese");
            AssertEqual("中文", zh.T("中文", "English"));

            LocaleContext en = new LocaleContext("English");
            AssertTrue(!en.IsChinese, "English should not be Chinese");
            AssertEqual("English", en.T("中文", "English"));
        }

        private static void TestLocaleResolveFallback()
        {
            JObject zhTwMap = JObject.Parse(@"{ ""zh-CN"": ""简体"", ""en"": ""English"" }");
            LocaleContext tw = new LocaleContext("Tchinese");
            AssertEqual("简体", tw.Resolve(zhTwMap));

            JObject onlyFrMap = JObject.Parse(@"{ ""fr"": ""Bonjour"" }");
            AssertEqual("Bonjour", tw.Resolve(onlyFrMap));

            JObject caseMap = JObject.Parse(@"{ ""ZH-cn"": ""忽略大小写"" }");
            AssertEqual("忽略大小写", new LocaleContext("Schinese").Resolve(caseMap));

            AssertEqual("fallback", tw.Resolve(JValue.CreateNull(), "fallback"));
            AssertEqual("plain", tw.Resolve(new JValue("plain"), "fallback"));
        }

        #endregion

        #region ConfigSchema Tests

        private static void TestSchemaParse()
        {
            string json = @"{
                ""title"": { ""zh-CN"": ""测试标题"", ""en"": ""Test Title"" },
                ""description"": { ""zh-CN"": ""说明"", ""en"": ""Desc"" },
                ""sections"": [
                    { ""id"": ""general"", ""title"": { ""zh-CN"": ""常规"", ""en"": ""General"" } }
                ],
                ""fields"": {
                    ""Mode"": {
                        ""section"": ""general"",
                        ""label"": { ""zh-CN"": ""模式"", ""en"": ""Mode"" },
                        ""options"": [
                            { ""value"": ""Fast"", ""label"": { ""zh-CN"": ""快速"", ""en"": ""Fast"" } },
                            { ""value"": ""Safe"", ""label"": { ""zh-CN"": ""安全"", ""en"": ""Safe"" } }
                        ]
                    },
                    ""Items"": { ""section"": ""general"", ""widget"": ""item_list"" },
                    ""Recipes"": { ""section"": ""general"", ""widget"": ""blueprint_list"" },
                    ""Scale"": { ""section"": ""general"", ""min"": 0.005, ""max"": 2.5 }
                }
            }";

            ConfigSchemaDocument doc = ConfigSchemaDocument.Parse(json, LocaleContext.SimplifiedChinese, "test.schema.json", out string err);
            AssertTrue(doc != null && err == null, $"Expected clean parse, got: {err}");
            AssertEqual("测试标题", doc.Title);
            AssertEqual("说明", doc.Description);
            AssertEqual(1, doc.Sections.Count);
            AssertEqual("常规", doc.Sections[0].Title);
            AssertEqual(ConfigWidgetKind.Cycle, doc.GetField("Mode").Widget);
            AssertEqual(2, doc.GetField("Mode").Options.Count);
            AssertEqual(ConfigWidgetKind.ItemList, doc.GetField("Items").Widget);
            AssertEqual(ConfigWidgetKind.BlueprintList, doc.GetField("Recipes").Widget);
            AssertEqual(0.005, doc.GetField("Scale").Min.Value);
            AssertTrue(ConfigSchemaDocument.IsSchemaFile("config.schema.json"), "Should detect schema file");
            AssertTrue(!ConfigSchemaDocument.IsSchemaFile("config.json"), "Regular config is not schema file");
        }

        private static void TestSchemaMalformed()
        {
            ConfigSchemaDocument doc = ConfigSchemaDocument.Parse("{ invalid json", LocaleContext.English, "bad.schema.json", out string err);
            AssertTrue(doc == null, "Malformed schema must return null");
            AssertTrue(!string.IsNullOrEmpty(err), "Malformed schema must return warning message");
        }

        #endregion

        #region ConfigWorkspace & ConfigDocument Tests

        private static void TestWorkspaceDiscoveryAllowlist()
        {
            WithTempDir(dir =>
            {
                File.WriteAllText(Path.Combine(dir, "config.json"), "{}");
                File.WriteAllText(Path.Combine(dir, "config.schema.json"), "{}");
                File.WriteAllText(Path.Combine(dir, "server_config.json"), "{}");

                Directory.CreateDirectory(Path.Combine(dir, "Config"));
                File.WriteAllText(Path.Combine(dir, "Config", "extra.json"), "{}");

                Directory.CreateDirectory(Path.Combine(dir, "custom_sub"));
                File.WriteAllText(Path.Combine(dir, "custom_sub", "backed.json"), "{}");
                File.WriteAllText(Path.Combine(dir, "custom_sub", "backed.schema.json"), "{}");
                File.WriteAllText(Path.Combine(dir, "custom_sub", "unbacked_runtime.json"), "{}");

                Directory.CreateDirectory(Path.Combine(dir, "waypoints"));
                File.WriteAllText(Path.Combine(dir, "waypoints", "PEI.json"), "{}");

                Directory.CreateDirectory(Path.Combine(dir, "data"));
                File.WriteAllText(Path.Combine(dir, "data", "cache.json"), "{}");

                Directory.CreateDirectory(Path.Combine(dir, "bin"));
                File.WriteAllText(Path.Combine(dir, "bin", "ignored.json"), "{}");

                List<string> discovered = ConfigWorkspace.DiscoverConfigFiles(dir);
                AssertEqual(4, discovered.Count);
                AssertEqual("config.json", Path.GetFileName(discovered[0]));
                AssertTrue(discovered.Exists(p => p.EndsWith("server_config.json")), "Root server_config.json should be discovered");
                AssertTrue(discovered.Exists(p => p.EndsWith("extra.json")), "Allowlisted Config/ subdir JSON should be discovered");
                AssertTrue(discovered.Exists(p => p.EndsWith("backed.json")), "Sidecar-backed subdir JSON should be discovered");
                AssertTrue(!discovered.Exists(p => p.EndsWith("PEI.json")), "Runtime waypoints/ must be excluded without hardcoding");
                AssertTrue(!discovered.Exists(p => p.EndsWith("cache.json")), "Runtime data/ must be excluded");
                AssertTrue(!discovered.Exists(p => p.EndsWith("unbacked_runtime.json")), "Unbacked arbitrary subdir JSON must be excluded");
                AssertTrue(!discovered.Exists(p => p.EndsWith(".schema.json")), "Schema files must never appear as configs");
            });
        }

        private static void TestDocumentNestedAndDottedKeys()
        {
            WithTempDir(dir =>
            {
                string path = Path.Combine(dir, "config.json");
                File.WriteAllText(path, @"{ ""Nested"": { ""Rate"": 1.5 }, ""literal.key"": 7 }");

                ConfigDocument doc = ConfigWorkspace.LoadDocument(dir, path, LocaleContext.English, out string err, out _);
                AssertTrue(doc != null && err == null, $"Load failed: {err}");
                AssertEqual(2, doc.Entries.Count);

                Dictionary<string, string> edits = new Dictionary<string, string>
                {
                    ["Nested.Rate"] = "2.25",
                    ["literal.key"] = "42"
                };

                bool saved = doc.TryCommitAndSave(edits, LocaleContext.English, out string saveErr);
                AssertTrue(saved && saveErr == null, $"Save failed: {saveErr}");

                JObject reloaded = JObject.Parse(File.ReadAllText(path));
                AssertEqual(2.25, reloaded["Nested"]["Rate"].Value<double>());
                AssertEqual(42, reloaded["literal.key"].Value<int>());
                AssertTrue(reloaded["literal"] == null, "Literal dotted key must NOT be split into a nested object");
            });
        }

        private static void TestDocumentSectionPlan()
        {
            WithTempDir(dir =>
            {
                string cfg = Path.Combine(dir, "config.json");
                string sch = Path.Combine(dir, "config.schema.json");
                File.WriteAllText(cfg, @"{ ""A"": 1, ""B"": 2, ""C"": 3 }");
                File.WriteAllText(sch, @"{
                    ""sections"": [
                        { ""id"": ""s1"", ""title"": ""First"" },
                        { ""id"": ""empty"", ""title"": ""Empty"" },
                        { ""id"": ""s2"", ""title"": ""Second"" }
                    ],
                    ""fields"": {
                        ""B"": { ""section"": ""s1"" },
                        ""A"": { ""section"": ""s2"" }
                    }
                }");

                ConfigDocument doc = ConfigWorkspace.LoadDocument(dir, cfg, LocaleContext.SimplifiedChinese, out _, out _);
                List<ConfigSectionPlan> plan = doc.BuildSectionPlan(LocaleContext.SimplifiedChinese);

                AssertEqual(3, plan.Count);
                AssertEqual("First", plan[0].Title);
                AssertEqual("B", plan[0].Entries[0].DisplayPath);
                AssertEqual("Second", plan[1].Title);
                AssertEqual("A", plan[1].Entries[0].DisplayPath);
                AssertEqual("其他配置项", plan[2].Title);
                AssertEqual("C", plan[2].Entries[0].DisplayPath);
            });
        }

        private static void TestCycleStepping()
        {
            WithTempDir(dir =>
            {
                string cfg = Path.Combine(dir, "config.json");
                string sch = Path.Combine(dir, "config.schema.json");
                File.WriteAllText(cfg, @"{ ""Mode"": ""Fast"" }");
                File.WriteAllText(sch, @"{
                    ""fields"": {
                        ""Mode"": {
                            ""widget"": ""cycle"",
                            ""options"": [
                                { ""value"": ""Fast"", ""label"": ""快速"" },
                                { ""value"": ""Balanced"", ""label"": ""均衡"" },
                                { ""value"": ""Safe"", ""label"": ""安全"" }
                            ]
                        }
                    }
                }");

                ConfigDocument doc = ConfigWorkspace.LoadDocument(dir, cfg, LocaleContext.SimplifiedChinese, out _, out _);
                ConfigEntry mode = doc.Entries[0];

                AssertEqual("快速", mode.GetCurrentCycleLabel());
                AssertTrue(mode.StepCycleOption(+1), "Forward step should succeed");
                AssertEqual("Balanced", mode.StringValue);
                AssertEqual("均衡", mode.GetCurrentCycleLabel());
                AssertTrue(mode.StepCycleOption(-2), "Backward wrap step should succeed");
                AssertEqual("Safe", mode.StringValue);
                AssertEqual("安全", mode.GetCurrentCycleLabel());
            });
        }

        private static void TestListStoragePreservation()
        {
            WithTempDir(dir =>
            {
                string cfg = Path.Combine(dir, "config.json");
                string sch = Path.Combine(dir, "config.schema.json");
                File.WriteAllText(cfg, @"{
                    ""Ids"": [363, 15],
                    ""Recipes"": [""363:0""],
                    ""Csv"": ""15, 363""
                }");
                File.WriteAllText(sch, @"{
                    ""fields"": {
                        ""Ids"": { ""widget"": ""item_list"" },
                        ""Recipes"": { ""widget"": ""blueprint_list"" },
                        ""Csv"": { ""widget"": ""item_list"" }
                    }
                }");

                ConfigDocument doc = ConfigWorkspace.LoadDocument(dir, cfg, LocaleContext.English, out _, out _);
                ConfigEntry ids = doc.Entries[0];
                ConfigEntry recipes = doc.Entries[1];
                ConfigEntry csv = doc.Entries[2];

                AssertTrue(ids.AddListValue("100"), "Add new ID should succeed");
                AssertTrue(!ids.AddListValue("15"), "Duplicate ID should be ignored");
                AssertTrue(recipes.AddListValue("15:1"), "Add new recipe should succeed");
                AssertTrue(csv.RemoveListValue("15"), "Remove CSV value should succeed");
                AssertTrue(csv.AddListValue("81"), "Add CSV value should succeed");

                AssertTrue(doc.TryCommitAndSave(null, LocaleContext.English, out string err), $"Save failed: {err}");

                JObject saved = JObject.Parse(File.ReadAllText(cfg));
                AssertTrue(saved["Ids"] is JArray idArr && idArr.Count == 3 && idArr[0].Value<int>() == 15 && idArr[1].Value<int>() == 100 && idArr[2].Value<int>() == 363,
                    "IntArray must stay sorted integers");
                AssertTrue(saved["Recipes"] is JArray recArr && recArr.Count == 2, "StringArray must remain JSON string array");
                AssertEqual("81, 363", saved["Csv"].Value<string>());
            });
        }

        private static void TestFormatBoundPrecision()
        {
            AssertEqual("5", ConfigEntry.FormatBound(5.0));
            AssertEqual("0.005", ConfigEntry.FormatBound(0.005));
            AssertEqual("1.25", ConfigEntry.FormatBound(1.25));
        }

        private static void TestAtomicSaveRejectsInvalidInt()
        {
            WithTempDir(dir =>
            {
                string cfg = Path.Combine(dir, "config.json");
                string original = "{\n  \"Width\": 8,\n  \"Height\": 5\n}";
                File.WriteAllText(cfg, original);

                ConfigDocument doc = ConfigWorkspace.LoadDocument(dir, cfg, LocaleContext.English, out _, out _);
                Dictionary<string, string> edits = new Dictionary<string, string>
                {
                    ["Width"] = "12",
                    ["Height"] = "not-a-number"
                };

                bool ok = doc.TryCommitAndSave(edits, LocaleContext.English, out string err);
                AssertTrue(!ok, "Invalid integer text must fail save");
                AssertTrue(err != null && err.Contains("Height"), $"Error should name Height, got: {err}");
                AssertEqual(8, doc.Entries[0].IntValue);
                AssertEqual(8, doc.Root["Width"].Value<int>());
                AssertEqual(original, File.ReadAllText(cfg));
            });
        }

        private static void TestAtomicSaveRejectsOutOfRangeFloat()
        {
            WithTempDir(dir =>
            {
                string cfg = Path.Combine(dir, "config.json");
                string sch = Path.Combine(dir, "config.schema.json");
                string original = @"{ ""First"": 10, ""Scale"": 1.0 }";
                File.WriteAllText(cfg, original);
                File.WriteAllText(sch, @"{ ""fields"": { ""Scale"": { ""min"": 0.005, ""max"": 2.0 } } }");

                ConfigDocument doc = ConfigWorkspace.LoadDocument(dir, cfg, LocaleContext.English, out _, out _);
                Dictionary<string, string> edits = new Dictionary<string, string>
                {
                    ["First"] = "99",
                    ["Scale"] = "0.001"
                };

                bool ok = doc.TryCommitAndSave(edits, LocaleContext.English, out string err);
                AssertTrue(!ok, "Out-of-range float must fail save");
                AssertTrue(err != null && err.Contains("0.005"), $"Error should include exact bound 0.005, got: {err}");
                AssertEqual(10, doc.Root["First"].Value<int>());
                AssertEqual(original, File.ReadAllText(cfg));

                edits["Scale"] = "NaN";
                bool nanOk = doc.TryCommitAndSave(edits, LocaleContext.English, out string nanErr);
                AssertTrue(!nanOk && !string.IsNullOrEmpty(nanErr), "NaN must be rejected");
            });
        }

        private static void TestAtomicSaveRejectsInvalidRawJson()
        {
            WithTempDir(dir =>
            {
                string cfg = Path.Combine(dir, "config.json");
                string original = @"{ ""Enabled"": true, ""Data"": [1, 2] }";
                File.WriteAllText(cfg, original);

                ConfigDocument doc = ConfigWorkspace.LoadDocument(dir, cfg, LocaleContext.English, out _, out _);
                Dictionary<string, string> edits = new Dictionary<string, string>
                {
                    ["Enabled"] = "false",
                    ["Data"] = "[1, 2,"
                };

                bool ok = doc.TryCommitAndSave(edits, LocaleContext.English, out string err);
                AssertTrue(!ok && !string.IsNullOrEmpty(err), "Malformed RawJson must fail save");
                AssertTrue(doc.Root["Enabled"].Value<bool>(), "Earlier entry must remain untouched in memory");
                AssertEqual(original, File.ReadAllText(cfg));
            });
        }

        private static void TestOversizedRawJsonPreserved()
        {
            WithTempDir(dir =>
            {
                string cfg = Path.Combine(dir, "config.json");
                JArray bigArray = new JArray();
                for (int i = 0; i < 3000; i++)
                {
                    bigArray.Add($"entry_{i:D4}");
                }
                JObject root = new JObject
                {
                    ["Enabled"] = true,
                    ["BigBlob"] = bigArray
                };
                File.WriteAllText(cfg, root.ToString());

                ConfigDocument doc = ConfigWorkspace.LoadDocument(dir, cfg, LocaleContext.English, out _, out _);
                ConfigEntry blob = doc.Entries[1];
                AssertTrue(blob.IsReadOnlyRawJson, "RawJson > 16384 chars must be marked read-only");

                Dictionary<string, string> edits = new Dictionary<string, string>
                {
                    ["Enabled"] = "false"
                };

                bool ok = doc.TryCommitAndSave(edits, LocaleContext.English, out string err);
                AssertTrue(ok && err == null, $"Save failed: {err}");

                JObject reloaded = JObject.Parse(File.ReadAllText(cfg));
                AssertTrue(!reloaded["Enabled"].Value<bool>(), "Enabled should be saved as false");
                AssertEqual(3000, ((JArray)reloaded["BigBlob"]).Count);
            });
        }

        #endregion

        #region WorkshopReloadCoordinator Tests

        private sealed class FakeWorkshopReloadPort : IWorkshopReloadPort
        {
            public float MonotonicSeconds { get; set; }
            public bool IsAssetsLoading { get; set; }
            public bool HasLoadedUgc { get; set; } = true;
            public bool HasLoadedMaps { get; set; } = true;
            public bool HasWorkshopService { get; set; } = true;
            public bool IsSubscribedQueryPending { get; set; }
            public int RemovedMapsResult { get; set; } = 3;
            public int EnabledUgc { get; set; } = 4;
            public int TotalUgc { get; set; } = 7;

            public int RefreshCalls { get; private set; }
            public int PurgeCalls { get; private set; }
            public int RequestReloadCalls { get; private set; }
            public int BroadcastCalls { get; private set; }
            public List<string> Logs { get; } = new List<string>();

            public void GetAssetsLoadedFlags(out bool hasLoadedUgc, out bool hasLoadedMaps)
            {
                hasLoadedUgc = HasLoadedUgc;
                hasLoadedMaps = HasLoadedMaps;
            }

            public void SetAssetsLoadedFlags(bool hasLoadedUgc, bool hasLoadedMaps)
            {
                HasLoadedUgc = hasLoadedUgc;
                HasLoadedMaps = hasLoadedMaps;
            }

            public bool StartWorkshopRefresh()
            {
                if (!HasWorkshopService)
                {
                    return false;
                }
                RefreshCalls++;
                return true;
            }

            public int PurgeWorkshopCaches()
            {
                PurgeCalls++;
                return RemovedMapsResult;
            }

            public void RequestReloadAllAssets()
            {
                RequestReloadCalls++;
                IsAssetsLoading = true;
            }

            public void BroadcastLevelsRefreshed()
            {
                BroadcastCalls++;
            }

            public void GetWorkshopUgcCounts(out int enabledCount, out int totalCount)
            {
                enabledCount = EnabledUgc;
                totalCount = TotalUgc;
            }

            public void LogInfo(string message) => Logs.Add(message);
        }

        private static void TestWorkshopReloadHappyPath()
        {
            FakeWorkshopReloadPort port = new FakeWorkshopReloadPort
            {
                MonotonicSeconds = 100f,
                IsSubscribedQueryPending = true
            };
            WorkshopReloadCoordinator coord = new WorkshopReloadCoordinator(port);
            bool? completedSuccess = null;
            string completedMsg = null;
            coord.Completed += (ok, msg) => { completedSuccess = ok; completedMsg = msg; };

            AssertTrue(coord.TryBegin(LocaleContext.SimplifiedChinese, out _), "TryBegin should succeed");
            AssertTrue(!port.HasLoadedUgc && !port.HasLoadedMaps, "Flags must be suppressed immediately");
            AssertEqual(1, port.RefreshCalls);

            // First tick yields once
            port.MonotonicSeconds = 100.5f;
            coord.Tick(LocaleContext.SimplifiedChinese);
            AssertEqual(0, port.PurgeCalls);

            // Query finishes
            port.IsSubscribedQueryPending = false;
            port.MonotonicSeconds = 101.0f;
            coord.Tick(LocaleContext.SimplifiedChinese);
            AssertEqual(1, port.PurgeCalls);
            AssertEqual(1, port.RequestReloadCalls);
            AssertEqual(WorkshopReloadPhase.ReloadingAssets, coord.Phase);

            // One yield tick + loading tick + finish tick
            port.MonotonicSeconds = 105.0f;
            coord.Tick(LocaleContext.SimplifiedChinese);
            port.MonotonicSeconds = 110.0f;
            coord.Tick(LocaleContext.SimplifiedChinese);
            port.IsAssetsLoading = false;
            port.MonotonicSeconds = 118.14f;
            coord.Tick(LocaleContext.SimplifiedChinese);

            AssertTrue(!coord.IsReloading, "Should return to Idle");
            AssertEqual(1, port.BroadcastCalls);
            AssertTrue(completedSuccess == true, "Should complete with success=true");
            AssertTrue(completedMsg.Contains("4/7") && completedMsg.Contains("18.1s"), $"Unexpected summary: {completedMsg}");
        }

        private static void TestWorkshopReloadNoFrameSpam()
        {
            FakeWorkshopReloadPort port = new FakeWorkshopReloadPort
            {
                HasWorkshopService = false,
                MonotonicSeconds = 10f
            };
            WorkshopReloadCoordinator coord = new WorkshopReloadCoordinator(port);
            int statusEmitCount = 0;
            coord.StatusChanged += _ => statusEmitCount++;

            AssertTrue(coord.TryBegin(LocaleContext.English, out _), "TryBegin should succeed");
            AssertEqual(1, statusEmitCount); // "Unloading old bundles..."

            // First reload tick yields
            coord.Tick(LocaleContext.English);
            // Next 50 frames while Assets.isLoading == true must only emit ONCE
            for (int i = 0; i < 50; i++)
            {
                port.MonotonicSeconds += 0.016f;
                coord.Tick(LocaleContext.English);
            }

            AssertEqual(2, statusEmitCount);
        }

        private static void TestWorkshopReloadRejectsBusy()
        {
            FakeWorkshopReloadPort port = new FakeWorkshopReloadPort { IsAssetsLoading = true };
            WorkshopReloadCoordinator coord = new WorkshopReloadCoordinator(port);

            AssertTrue(!coord.TryBegin(LocaleContext.English, out string msg), "Must reject when Assets.isLoading");
            AssertTrue(!string.IsNullOrEmpty(msg), "Should provide busy message");
            AssertTrue(port.HasLoadedUgc && port.HasLoadedMaps, "Flags must stay untouched when rejected");

            port.IsAssetsLoading = false;
            port.IsSubscribedQueryPending = true;
            AssertTrue(coord.TryBegin(LocaleContext.English, out _), "Should start when idle");
            AssertTrue(!coord.TryBegin(LocaleContext.English, out string dupMsg), "Must reject concurrent reload");
            AssertTrue(!string.IsNullOrEmpty(dupMsg), "Should provide already-in-progress message");
        }

        private static void TestWorkshopReloadPreWaitTimeout()
        {
            FakeWorkshopReloadPort port = new FakeWorkshopReloadPort
            {
                HasWorkshopService = true,
                IsSubscribedQueryPending = false,
                MonotonicSeconds = 50f
            };
            WorkshopReloadCoordinator coord = new WorkshopReloadCoordinator(port);
            bool? completedSuccess = null;
            string completedMsg = null;
            coord.Completed += (ok, msg) => { completedSuccess = ok; completedMsg = msg; };

            AssertTrue(coord.TryBegin(LocaleContext.English, out _), "TryBegin should succeed");
            coord.Tick(LocaleContext.English); // yield once

            // Background asset worker starts before purge completes
            port.IsAssetsLoading = true;
            port.MonotonicSeconds = 51f;
            coord.Tick(LocaleContext.English);
            AssertEqual(WorkshopReloadPhase.WaitingPreReloadAssets, coord.Phase);

            // Exceed 15s pre-wait timeout
            port.MonotonicSeconds = 67f;
            coord.Tick(LocaleContext.English);

            AssertTrue(!coord.IsReloading, "Must abort to Idle on timeout");
            AssertTrue(completedSuccess == false, "Timeout must report failure");
            AssertTrue(completedMsg.Contains("Timed out"), $"Expected timeout message, got: {completedMsg}");
            AssertEqual(0, port.RequestReloadCalls);
            AssertTrue(port.HasLoadedUgc && port.HasLoadedMaps, "Suppressed flags MUST be restored on timeout");
        }

        private static void TestWorkshopReloadQueryTimeout()
        {
            FakeWorkshopReloadPort port = new FakeWorkshopReloadPort
            {
                HasWorkshopService = true,
                IsSubscribedQueryPending = true,
                MonotonicSeconds = 0f
            };
            WorkshopReloadCoordinator coord = new WorkshopReloadCoordinator(port);

            AssertTrue(coord.TryBegin(LocaleContext.English, out _), "TryBegin should succeed");
            coord.Tick(LocaleContext.English); // yield once
            port.MonotonicSeconds = 5f;
            coord.Tick(LocaleContext.English);
            AssertEqual(WorkshopReloadPhase.WaitingSubscribedQuery, coord.Phase);

            // Exceed 8s query timeout -> proceeds to purge + full reload
            port.MonotonicSeconds = 9f;
            coord.Tick(LocaleContext.English);
            AssertEqual(1, port.PurgeCalls);
            AssertEqual(1, port.RequestReloadCalls);
            AssertEqual(WorkshopReloadPhase.ReloadingAssets, coord.Phase);
        }

        private static void TestWorkshopReloadAbortBeforeRequest()
        {
            FakeWorkshopReloadPort port = new FakeWorkshopReloadPort
            {
                HasWorkshopService = true,
                IsSubscribedQueryPending = true,
                HasLoadedUgc = true,
                HasLoadedMaps = true
            };
            WorkshopReloadCoordinator coord = new WorkshopReloadCoordinator(port);

            AssertTrue(coord.TryBegin(LocaleContext.English, out _), "TryBegin should succeed");
            AssertTrue(!port.HasLoadedUgc && !port.HasLoadedMaps, "Flags should be suppressed");

            // Simulate MonoBehaviour.OnDestroy mid-query
            coord.AbortAndRestore();
            AssertTrue(!coord.IsReloading, "Should reset to Idle");
            AssertTrue(port.HasLoadedUgc && port.HasLoadedMaps, "Flags MUST be restored when destroyed pre-reload");
        }

        private static void TestWorkshopReloadAbortAfterRequest()
        {
            FakeWorkshopReloadPort port = new FakeWorkshopReloadPort
            {
                HasWorkshopService = false,
                HasLoadedUgc = true,
                HasLoadedMaps = true
            };
            WorkshopReloadCoordinator coord = new WorkshopReloadCoordinator(port);

            AssertTrue(coord.TryBegin(LocaleContext.English, out _), "TryBegin should succeed");
            AssertEqual(1, port.RequestReloadCalls);
            AssertTrue(!port.HasLoadedUgc && !port.HasLoadedMaps, "Flags still false while engine reloads");

            // Destroy after RequestReloadAllAssets has already been handed off to Unturned
            coord.AbortAndRestore();
            AssertTrue(!coord.IsReloading, "Should reset to Idle");
            AssertTrue(!port.HasLoadedUgc && !port.HasLoadedMaps, "Must NOT clobber flags after engine reload started");
        }

        #endregion

        #region AssetCatalog & AssetTokenCodec Tests

        private static void TestAssetTokenCodec()
        {
            AssertTrue(AssetTokenCodec.TryParseItemId("363", out ushort id) && id == 363, "Valid item ID");
            AssertTrue(!AssetTokenCodec.TryParseItemId("0", out _), "Item ID 0 invalid");
            AssertTrue(!AssetTokenCodec.TryParseItemId("abc", out _), "Non-numeric item ID invalid");

            AssertTrue(AssetTokenCodec.TryParseBlueprintToken("363:2", out ushort owner, out byte idx) && owner == 363 && idx == 2, "Valid blueprint token");
            AssertTrue(!AssetTokenCodec.TryParseBlueprintToken("363", out _, out _), "Missing colon invalid");
            AssertTrue(!AssetTokenCodec.TryParseBlueprintToken("0:1", out _, out _), "Owner 0 invalid");
            AssertTrue(!AssetTokenCodec.TryParseBlueprintToken("363:999", out _, out _), "Byte overflow invalid");
            AssertEqual("363:2", AssetTokenCodec.FormatBlueprintToken(363, 2));
        }

        private static void TestAssetCatalogBuildAndQuery()
        {
            List<AssetItemDescriptor> rawItems = new List<AssetItemDescriptor>
            {
                new AssetItemDescriptor(0, "Invalid", "Invalid", ""),
                new AssetItemDescriptor(15, "Medkit", "Medkit_Item", "Heals wounds"),
                new AssetItemDescriptor(363, "Maplestrike", "Maplestrike_Item", "Assault rifle"),
                new AssetItemDescriptor(99, "   ", "Blank", "")
            };

            List<AssetCatalogEntry> items = AssetCatalog.BuildItems(rawItems);
            AssertEqual(2, items.Count);
            AssertEqual("363", items[0].Token); // "Maplestrike" < "Medkit"

            AssetQueryResult filtered = AssetCatalog.Query(items, "rifle", defaultLimit: 1, filteredLimit: 10);
            AssertEqual(1, filtered.TotalMatched);
            AssertEqual("363", filtered.VisibleEntries[0].Token);
            AssertTrue(!filtered.IsTruncated, "Single match should not truncate");

            AssetQueryResult capped = AssetCatalog.Query(items, "", defaultLimit: 1, filteredLimit: 10);
            AssertEqual(2, capped.TotalMatched);
            AssertEqual(1, capped.VisibleEntries.Count);
            AssertTrue(capped.IsTruncated, "Empty query should respect defaultLimit");

            List<AssetBlueprintDescriptor> rawBps = new List<AssetBlueprintDescriptor>
            {
                new AssetBlueprintDescriptor(
                    363, "Maplestrike", 0,
                    new[] { new AssetIngredientDescriptor(67, "Metal Scrap", 3) },
                    new[] { new AssetIngredientDescriptor(363, "Maplestrike", 1) }),
                new AssetBlueprintDescriptor(
                    15, "Broken", 1,
                    new[] { new AssetIngredientDescriptor(0, "", 1) },
                    new[] { new AssetIngredientDescriptor(15, "Medkit", 1) })
            };

            List<AssetCatalogEntry> bps = AssetCatalog.BuildBlueprints(rawBps);
            AssertEqual(1, bps.Count);
            AssertEqual("363:0", bps[0].Token);
            AssertEqual(1, AssetCatalog.Query(bps, "metal scrap").TotalMatched);
        }

        private static void TestFormulaMaxWidthScaling()
        {
            float w1080 = AssetCatalog.ComputeFormulaMaxWidth(1920f, 1.0f, 128f);
            float w4k = AssetCatalog.ComputeFormulaMaxWidth(3840f, 1.0f, 128f);
            float wScaled = AssetCatalog.ComputeFormulaMaxWidth(1920f, 1.5f, 128f);
            float wTiny = AssetCatalog.ComputeFormulaMaxWidth(640f, 2.0f, 300f);

            AssertTrue(w4k > w1080, "4K must yield wider formula row than 1080p");
            AssertTrue(wScaled < w1080, "1.5x UI scale must shrink virtual width cleanly");
            AssertTrue(wTiny >= 220f, "Minimum floor must prevent collapsed layout");
        }

        #endregion

        #region Test Harness Helpers

        private static void Run(string name, Action body)
        {
            try
            {
                body();
                passed++;
                Console.WriteLine($"[PASS] {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"[FAIL] {name}: {ex.Message}");
            }
        }

        private static void WithTempDir(Action<string> action)
        {
            string dir = Path.Combine(Path.GetTempPath(), "ModuleManagerTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                action(dir);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
            {
                throw new Exception(message);
            }
        }

        private static void AssertEqual<T>(T expected, T actual)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new Exception($"Expected '{expected}', got '{actual}'.");
            }
        }

        #endregion
    }
}
