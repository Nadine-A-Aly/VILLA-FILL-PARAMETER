using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitAddIn1.Handlers
{
    /// <summary>
    /// VILLA-SPECIFIC External Event Handler for importing villa link parameters
    /// Optimized for villa naming: JGE-P2-V04S-V-001, JGE-P2-V05N-V-092, etc.
    /// NOW SUPPORTS WORKSHARED FILES WITHOUT DETACHING!
    /// </summary>
    public class VillaLinkParameterImportHandler : IExternalEventHandler
    {
        public Document Document { get; set; }
        public List<string> SelectedColumns { get; set; }
        public List<Dictionary<string, string>> ExcelData { get; set; }
        public string SelectedMatchColumn { get; set; }

        // Result data
        public int NewParametersCount { get; private set; }
        public int MatchedCount { get; private set; }
        public int UpdatedCount { get; private set; }
        public List<string> UnmatchedRows { get; private set; }
        public bool Success { get; private set; }
        public string ErrorMessage { get; private set; }

        // Performance caches
        private Dictionary<string, string> _parameterNameCache;
        private Dictionary<string, RevitLinkInstance> _linkLookupCache;
        private HashSet<string> _existingParameters;

        public void Execute(UIApplication app)
        {
            Stopwatch totalTimer = Stopwatch.StartNew();
            Debug.WriteLine("=== VILLA LINK IMPORT STARTED ===");

            try
            {
                Success = false;
                UnmatchedRows = new List<string>();
                ErrorMessage = "";

                // Initialize caches
                _parameterNameCache = new Dictionary<string, string>();
                _linkLookupCache = new Dictionary<string, RevitLinkInstance>(StringComparer.OrdinalIgnoreCase);
                _existingParameters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // ✅ CHECK IF WORKSHARED AND HANDLE APPROPRIATELY
                if (Document.IsWorkshared)
                {
                    Debug.WriteLine("Document is workshared - checking worksets and permissions");

                    // Check if user has permission to edit
                    if (!CanEditWorksharedDocument())
                    {
                        ErrorMessage = "⚠️ WORKSHARED FILE - PERMISSION ISSUE\n\n" +
                                      "This is a workshared (central) file.\n\n" +
                                      "SOLUTIONS:\n" +
                                      "1. Make sure you have 'Editable' worksets active\n" +
                                      "2. Synchronize with Central before running\n" +
                                      "3. Make sure no one else is editing the same elements\n\n" +
                                      "Or open the file as 'Detached from Central' if you just want to test.";
                        Success = false;
                        return;
                    }
                }

                Transaction trans = null;

                try
                {
                    // ✅ USE TRANSACTION GROUP FOR WORKSHARED FILES
                    TransactionGroup transGroup = null;

                    if (Document.IsWorkshared)
                    {
                        transGroup = new TransactionGroup(Document, "Import Villa Link Parameters");
                        transGroup.Start();
                        Debug.WriteLine("Started TransactionGroup for workshared document");
                    }

                    trans = new Transaction(Document, "Import Villa Link Parameters");
                    TransactionStatus status = trans.Start();

                    if (status != TransactionStatus.Started)
                    {
                        ErrorMessage = "⚠️ Cannot start transaction.\n\n" +
                                      "POSSIBLE CAUSES:\n" +
                                      "• Another command is currently running\n" +
                                      "• Document is in read-only mode\n" +
                                      "• Worksets need to be made editable\n\n" +
                                      $"Transaction Status: {status}";
                        Success = false;
                        trans?.Dispose();
                        transGroup?.RollBack();
                        transGroup?.Dispose();
                        return;
                    }

                    Debug.WriteLine("Transaction started successfully");

                    // Build parameter cache
                    BuildExistingParametersCache();

                    // Pre-clean parameter names
                    foreach (var columnName in SelectedColumns)
                    {
                        string cleanName = CleanParameterName(columnName);
                        _parameterNameCache[columnName] = cleanName;
                    }

                    // Create missing parameters in batch
                    var parametersToCreate = _parameterNameCache.Values
                        .Where(cleanName => !_existingParameters.Contains(cleanName))
                        .Distinct()
                        .ToList();

                    if (parametersToCreate.Count > 0)
                    {
                        CreateParametersBatch(parametersToCreate);
                        NewParametersCount = parametersToCreate.Count;
                        Document.Regenerate();
                        Debug.WriteLine($"Created {NewParametersCount} parameters");
                    }

                    // Get all link instances
                    var linkInstances = new FilteredElementCollector(Document)
                        .OfClass(typeof(RevitLinkInstance))
                        .Cast<RevitLinkInstance>()
                        .ToList();

                    Debug.WriteLine($"Found {linkInstances.Count} link instances");

                    if (linkInstances.Count == 0)
                    {
                        ErrorMessage = "No Revit Link Instances found in the project.\n\n" +
                                      "Please ensure:\n" +
                                      "• You have linked Revit files in this project\n" +
                                      "• Links are loaded (not unloaded)\n" +
                                      "• Use Insert → Link Revit to add villa links";
                        trans.RollBack();
                        trans.Dispose();
                        transGroup?.RollBack();
                        transGroup?.Dispose();
                        Success = false;
                        return;
                    }

                    // ✅ CHECK WORKSETS FOR LINK INSTANCES
                    if (Document.IsWorkshared)
                    {
                        CheckAndMakeWorksetEditable(linkInstances);
                    }

                    // Build VILLA-SPECIFIC lookup cache
                    BuildVillaLinkLookupCache(linkInstances);
                    Debug.WriteLine($"Built villa lookup cache with {_linkLookupCache.Count} entries");

                    // Process villa data
                    ProcessVillaData();

                    trans.Commit();
                    trans.Dispose();

                    // ✅ ASSIMILATE TRANSACTION GROUP FOR WORKSHARED
                    if (transGroup != null)
                    {
                        transGroup.Assimilate();
                        transGroup.Dispose();
                        Debug.WriteLine("TransactionGroup assimilated successfully");
                    }

                    Success = true;

                    totalTimer.Stop();
                    Debug.WriteLine($"=== VILLA IMPORT COMPLETED in {totalTimer.ElapsedMilliseconds}ms ===");
                    Debug.WriteLine($"Matched: {MatchedCount}/{ExcelData.Count}, Updated: {UpdatedCount} values");
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException invEx)
                {
                    ErrorMessage = $"⚠️ WORKSHARED FILE ERROR\n\n" +
                                  $"{invEx.Message}\n\n" +
                                  "SOLUTIONS:\n" +
                                  "1. Synchronize with Central first\n" +
                                  "2. Make sure required worksets are editable\n" +
                                  "3. Close and reopen the file\n" +
                                  "4. Check that no one else is editing the same elements\n\n" +
                                  "If testing: Open as 'Detached from Central'";
                    Success = false;
                    trans?.RollBack();
                    trans?.Dispose();
                    Debug.WriteLine($"InvalidOperationException: {invEx.Message}");
                }
                catch (Exception ex)
                {
                    ErrorMessage = $"Error: {ex.Message}\n\nType: {ex.GetType().Name}";
                    Success = false;
                    trans?.RollBack();
                    trans?.Dispose();
                    Debug.WriteLine($"HANDLER EXCEPTION: {ex.Message}");
                }
            }
            catch (Exception outerEx)
            {
                Success = false;
                ErrorMessage = $"Outer Error: {outerEx.Message}";
                Debug.WriteLine($"OUTER EXCEPTION: {outerEx.Message}");
            }
        }

        public string GetName()
        {
            return "VillaLinkParameterImportHandler";
        }

        /// <summary>
        /// Check if user can edit workshared document
        /// </summary>
        private bool CanEditWorksharedDocument()
        {
            try
            {
                if (!Document.IsWorkshared)
                    return true;

                // Check if document is read-only
                if (Document.IsReadOnly)
                {
                    Debug.WriteLine("Document is read-only");
                    return false;
                }

                // Document seems editable
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error checking workshared permissions: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Check and make worksets editable for link instances
        /// </summary>
        private void CheckAndMakeWorksetEditable(List<RevitLinkInstance> linkInstances)
        {
            try
            {
                if (!Document.IsWorkshared)
                    return;

                HashSet<WorksetId> worksetIds = new HashSet<WorksetId>();

                // Collect all worksets used by links
                foreach (var link in linkInstances)
                {
                    try
                    {
                        WorksetId worksetId = link.WorksetId;
                        if (worksetId != WorksetId.InvalidWorksetId)
                        {
                            worksetIds.Add(worksetId);
                        }
                    }
                    catch { }
                }

                Debug.WriteLine($"Links are on {worksetIds.Count} different worksets");

                // Check if worksets are editable
                foreach (WorksetId worksetId in worksetIds)
                {
                    Workset workset = Document.GetWorksetTable().GetWorkset(worksetId);

                    if (workset.IsEditable)
                    {
                        Debug.WriteLine($"Workset '{workset.Name}' is editable - OK");
                    }
                    else
                    {
                        Debug.WriteLine($"WARNING: Workset '{workset.Name}' is NOT editable");
                        ErrorMessage += $"\n⚠ Workset '{workset.Name}' is not editable. Some links may not be updated.";
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error checking worksets: {ex.Message}");
            }
        }

        /// <summary>
        /// Build cache of existing parameters
        /// </summary>
        private void BuildExistingParametersCache()
        {
            _existingParameters.Clear();
            BindingMap bindingMap = Document.ParameterBindings;
            DefinitionBindingMapIterator iterator = bindingMap.ForwardIterator();

            while (iterator.MoveNext())
            {
                Definition definition = iterator.Key;
                _existingParameters.Add(definition.Name);
            }
        }

        /// <summary>
        /// Build VILLA-SPECIFIC lookup dictionary with intelligent matching
        /// Handles names like: JGE-P2-V04S-V-001, V04S-V-001, V-001, 001, etc.
        /// </summary>
        private void BuildVillaLinkLookupCache(List<RevitLinkInstance> linkInstances)
        {
            _linkLookupCache.Clear();

            foreach (var link in linkInstances)
            {
                string linkName = link.Name;

                // Strategy 1: Full name 
                AddToCache(linkName, link);

                // Strategy 2: Without extension 
                try
                {
                    string nameNoExt = Path.GetFileNameWithoutExtension(linkName);
                    AddToCache(nameNoExt, link);
                }
                catch { }

                // Strategy 3: Without instance number "Model : 1" -> "Model"
                int colonIndex = linkName.IndexOf(':');
                if (colonIndex > 0)
                {
                    string baseName = linkName.Substring(0, colonIndex).Trim();
                    AddToCache(baseName, link);
                }

                // Strategy 4: Extract villa code (V04S-V-001, V05N-V-092)
                string villaCode = ExtractVillaCode(linkName);
                if (!string.IsNullOrEmpty(villaCode))
                {
                    AddToCache(villaCode, link);
                }

                // Strategy 5: Extract just the number (001, 092)
                string villaNumber = ExtractVillaNumber(linkName);
                if (!string.IsNullOrEmpty(villaNumber))
                {
                    AddToCache(villaNumber, link);
                }

                // Strategy 6: Extract super plot + number (V04-001, V05-092)
                string superPlotVilla = ExtractSuperPlotVilla(linkName);
                if (!string.IsNullOrEmpty(superPlotVilla))
                {
                    AddToCache(superPlotVilla, link);
                }
            }

            Debug.WriteLine($"Created {_linkLookupCache.Count} lookup entries for {linkInstances.Count} links");
        }

        /// <summary>
        /// Add to cache with null check and duplicate handling
        /// </summary>
        private void AddToCache(string key, RevitLinkInstance link)
        {
            if (string.IsNullOrEmpty(key))
                return;

            try
            {
                if (!_linkLookupCache.ContainsKey(key))
                {
                    _linkLookupCache.Add(key, link);
                }
            }
            catch (ArgumentException)
            {
                // Key already exists due to case-insensitive comparison or race condition
                // This is not an error - just means we already have this key
                Debug.WriteLine($"Duplicate key ignored during villa cache building: {key}");
            }
        }

        /// <summary>
        /// Extract villa code from name
        /// </summary>
        private string ExtractVillaCode(string name)
        {
            // Pattern: V##X-V-###
            var match = Regex.Match(name, @"(V\d{2}[NS]-V-\d{3})", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>
        /// Extract just the villa number
        /// </summary>
        private string ExtractVillaNumber(string name)
        {
            // Pattern: Last 3 digits
            var match = Regex.Match(name, @"-(\d{3})(?:\.|$|:)", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>
        /// Extract super plot + villa number
        /// </summary>
        private string ExtractSuperPlotVilla(string name)
        {
            var match = Regex.Match(name, @"(V\d{2})[NS]-V-(\d{3})", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                return $"{match.Groups[1].Value}-{match.Groups[2].Value}";
            }
            return null;
        }

        /// <summary>
        /// Batch create all parameters
        /// </summary>
        private void CreateParametersBatch(List<string> parameterNames)
        {
            string sharedParamFile = Document.Application.SharedParametersFilename;

            if (string.IsNullOrEmpty(sharedParamFile) || !File.Exists(sharedParamFile))
            {
                string tempPath = Path.Combine(Path.GetTempPath(), "VillaLinkParameters.txt");
                if (!File.Exists(tempPath))
                {
                    using (File.Create(tempPath)) { }
                }
                Document.Application.SharedParametersFilename = tempPath;
            }

            DefinitionFile defFile = Document.Application.OpenSharedParameterFile();
            if (defFile == null)
            {
                throw new Exception("Could not open or create shared parameter file.");
            }

            DefinitionGroup defGroup = defFile.Groups.get_Item("VillaLinkParameters");
            if (defGroup == null)
            {
                defGroup = defFile.Groups.Create("VillaLinkParameters");
            }

            Category category = Document.Settings.Categories.get_Item(BuiltInCategory.OST_RvtLinks);
            if (category == null)
            {
                throw new Exception("Could not find Revit Links category.");
            }

            CategorySet categorySet = Document.Application.Create.NewCategorySet();
            categorySet.Insert(category);

            foreach (string paramName in parameterNames)
            {
                Definition definition = defGroup.Definitions.get_Item(paramName);

                if (definition == null)
                {
                    ExternalDefinitionCreationOptions options =
                        new ExternalDefinitionCreationOptions(paramName, SpecTypeId.String.Text);
                    definition = defGroup.Definitions.Create(options);
                }

                InstanceBinding binding = Document.Application.Create.NewInstanceBinding(categorySet);
                BindingMap bindingMap = Document.ParameterBindings;

                bool bindResult = bindingMap.Insert(
                    definition,
                    binding,
                    BuiltInParameterGroup.PG_IDENTITY_DATA);

                if (!bindResult)
                {
                    bindingMap.ReInsert(
                        definition,
                        binding,
                        BuiltInParameterGroup.PG_IDENTITY_DATA);
                }
            }
        }

        /// <summary>
        /// Process villa data with optimized matching
        /// </summary>
        private void ProcessVillaData()
        {
            MatchedCount = 0;
            UpdatedCount = 0;

            foreach (var row in ExcelData)
            {
                if (!row.ContainsKey(SelectedMatchColumn))
                    continue;

                string matchValue = row[SelectedMatchColumn];
                if (string.IsNullOrWhiteSpace(matchValue))
                    continue;

                // Find matching villa link
                RevitLinkInstance matchingLink = FindVillaLinkOptimized(matchValue);

                if (matchingLink != null)
                {
                    MatchedCount++;

                    // Unpin if needed
                    try
                    {
                        if (matchingLink.Pinned)
                        {
                            matchingLink.Pinned = false;
                        }
                    }
                    catch { }

                    // Set parameters
                    foreach (var originalColumnName in SelectedColumns)
                    {
                        if (row.ContainsKey(originalColumnName))
                        {
                            string cleanParamName = _parameterNameCache[originalColumnName];
                            string value = row[originalColumnName];

                            if (SetParameterValue(matchingLink, cleanParamName, value))
                            {
                                UpdatedCount++;
                            }
                        }
                    }
                }
                else
                {
                    UnmatchedRows.Add(matchValue);
                    Debug.WriteLine($"No match found for: {matchValue}");
                }
            }
        }

        /// <summary>
        /// Find villa link with intelligent matching
        /// Tries multiple strategies for maximum match rate
        /// </summary>
        private RevitLinkInstance FindVillaLinkOptimized(string matchValue)
        {
            // Direct lookups (O(1))
            if (_linkLookupCache.TryGetValue(matchValue, out RevitLinkInstance link))
                return link;

            // Try without extension
            try
            {
                string noExt = Path.GetFileNameWithoutExtension(matchValue);
                if (_linkLookupCache.TryGetValue(noExt, out link))
                    return link;
            }
            catch { }

            // Try extracting villa code
            string villaCode = ExtractVillaCode(matchValue);
            if (!string.IsNullOrEmpty(villaCode) && _linkLookupCache.TryGetValue(villaCode, out link))
                return link;

            // Try extracting just number
            string villaNumber = ExtractVillaNumber(matchValue);
            if (!string.IsNullOrEmpty(villaNumber) && _linkLookupCache.TryGetValue(villaNumber, out link))
                return link;

            // Try super plot + number
            string superPlotVilla = ExtractSuperPlotVilla(matchValue);
            if (!string.IsNullOrEmpty(superPlotVilla) && _linkLookupCache.TryGetValue(superPlotVilla, out link))
                return link;

            // Fallback: Partial match (slower)
            foreach (var kvp in _linkLookupCache)
            {
                if (kvp.Key.IndexOf(matchValue, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    matchValue.IndexOf(kvp.Key, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return kvp.Value;
                }
            }

            return null;
        }

        private bool SetParameterValue(Element element, string parameterName, string value)
        {
            Parameter param = element.LookupParameter(parameterName);

            if (param != null && !param.IsReadOnly)
            {
                try
                {
                    param.Set(value);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        private string CleanParameterName(string parameterName)
        {
            if (string.IsNullOrWhiteSpace(parameterName))
                return "UnnamedParameter";

            string cleanName = parameterName;

            // Replace problematic characters
            char[] invalidChars = new[] { ':', '/', '\\', '*', '?', '"', '<', '>', '|',
                                         '[', ']', '{', '}', '(', ')', '#', '%', '&',
                                         '+', '=', '@', '!', '$', '^', '~', '`' };

            foreach (char c in invalidChars)
            {
                cleanName = cleanName.Replace(c, '_');
            }

            cleanName = cleanName.Trim();
            while (cleanName.Contains("__"))
            {
                cleanName = cleanName.Replace("__", "_");
            }

            cleanName = cleanName.Trim('_');

            if (string.IsNullOrWhiteSpace(cleanName))
                cleanName = "Parameter";

            if (cleanName.Length > 200)
                cleanName = cleanName.Substring(0, 200);

            return cleanName;
        }
    }
}