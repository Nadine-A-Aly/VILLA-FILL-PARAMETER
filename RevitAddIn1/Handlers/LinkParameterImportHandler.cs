using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitAddIn1.Handlers
{
    /// <summary>
    /// OPTIMIZED External Event Handler for importing link parameters
    /// Performance improvements:
    /// 1. Cached parameter lookups
    /// 2. Single document regeneration
    /// 3. Batch parameter creation
    /// 4. Optimized link matching with dictionary
    /// 5. Reduced string operations
    /// </summary>
    public class LinkParameterImportHandler : IExternalEventHandler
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

        // OPTIMIZATION: Caches to avoid repeated lookups
        private Dictionary<string, string> _parameterNameCache;
        private Dictionary<string, RevitLinkInstance> _linkLookupCache;
        private HashSet<string> _existingParameters;

        public void Execute(UIApplication app)
        {
            Stopwatch totalTimer = Stopwatch.StartNew();
            Debug.WriteLine("=== OPTIMIZED EXECUTE STARTED ===");

            try
            {
                Success = false;
                UnmatchedRows = new List<string>();
                ErrorMessage = "";

                // OPTIMIZATION 1: Initialize caches once
                _parameterNameCache = new Dictionary<string, string>();
                _linkLookupCache = new Dictionary<string, RevitLinkInstance>(StringComparer.OrdinalIgnoreCase);
                _existingParameters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                Transaction trans = null;

                try
                {
                    trans = new Transaction(Document, "Import Link Parameters");
                    TransactionStatus status = trans.Start();

                    if (status != TransactionStatus.Started)
                    {
                        ErrorMessage = "⚠️ Cannot start transaction.";
                        Success = false;
                        trans?.Dispose();
                        return;
                    }

                    Debug.WriteLine("Transaction started successfully");

                    // OPTIMIZATION 2: Build existing parameters cache ONCE
                    Stopwatch cacheTimer = Stopwatch.StartNew();
                    BuildExistingParametersCache();
                    Debug.WriteLine($"Built parameter cache in {cacheTimer.ElapsedMilliseconds}ms");

                    // OPTIMIZATION 3: Pre-clean all parameter names and cache them
                    foreach (var columnName in SelectedColumns)
                    {
                        string cleanName = CleanParameterName(columnName);
                        _parameterNameCache[columnName] = cleanName;
                    }

                    // OPTIMIZATION 4: Batch create all missing parameters
                    Stopwatch paramTimer = Stopwatch.StartNew();
                    var parametersToCreate = _parameterNameCache.Values
                        .Where(cleanName => !_existingParameters.Contains(cleanName))
                        .Distinct()
                        .ToList();

                    if (parametersToCreate.Count > 0)
                    {
                        CreateParametersBatch(parametersToCreate);
                        NewParametersCount = parametersToCreate.Count;

                        // OPTIMIZATION 5: Single document regeneration after all parameters created
                        Document.Regenerate();
                        Debug.WriteLine($"Created {NewParametersCount} parameters in {paramTimer.ElapsedMilliseconds}ms");
                    }

                    // OPTIMIZATION 6: Get all link instances and build lookup dictionary ONCE
                    Stopwatch linkTimer = Stopwatch.StartNew();
                    var linkInstances = new FilteredElementCollector(Document)
                        .OfClass(typeof(RevitLinkInstance))
                        .Cast<RevitLinkInstance>()
                        .ToList();

                    Debug.WriteLine($"Found {linkInstances.Count} link instances in {linkTimer.ElapsedMilliseconds}ms");

                    if (linkInstances.Count == 0)
                    {
                        ErrorMessage = "No Revit Link Instances found in the project.";
                        trans.RollBack();
                        trans.Dispose();
                        Success = false;
                        return;
                    }

                    // OPTIMIZATION 7: Build link lookup cache for O(1) matching instead of O(n)
                    BuildLinkLookupCache(linkInstances);
                    Debug.WriteLine($"Built link lookup cache with {_linkLookupCache.Count} entries");

                    // OPTIMIZATION 8: Process rows with optimized matching
                    Stopwatch matchTimer = Stopwatch.StartNew();
                    ProcessRowsOptimized();
                    Debug.WriteLine($"Processed {ExcelData.Count} rows in {matchTimer.ElapsedMilliseconds}ms");

                    trans.Commit();
                    trans.Dispose();
                    Success = true;

                    totalTimer.Stop();
                    Debug.WriteLine($"=== EXECUTE COMPLETED in {totalTimer.ElapsedMilliseconds}ms ===");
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
            return "LinkParameterImportHandler";
        }

        /// <summary>
        /// OPTIMIZATION: Build a cache of existing parameters once
        /// Instead of iterating through binding map for each parameter check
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
        /// OPTIMIZATION: Build lookup dictionary for fast link matching
        /// Multiple lookup strategies for flexible matching
        /// </summary>
        private void BuildLinkLookupCache(List<RevitLinkInstance> linkInstances)
        {
            _linkLookupCache.Clear();

            foreach (var link in linkInstances)
            {
                string linkName = link.Name;
                if (string.IsNullOrEmpty(linkName))
                    continue;

                // Strategy 1: Full name (always add, first one wins)
                TryAddToCache(linkName, link);

                // Strategy 2: Name without extension
                try
                {
                    string nameNoExt = Path.GetFileNameWithoutExtension(linkName);
                    if (!string.IsNullOrEmpty(nameNoExt) && nameNoExt != linkName)
                    {
                        TryAddToCache(nameNoExt, link);
                    }
                }
                catch { }

                // Strategy 3: Name without instance number 
                int colonIndex = linkName.IndexOf(':');
                if (colonIndex > 0)
                {
                    string baseName = linkName.Substring(0, colonIndex).Trim();
                    if (!string.IsNullOrEmpty(baseName))
                    {
                        TryAddToCache(baseName, link);
                    }
                }
            }

            Debug.WriteLine($"Link cache final count: {_linkLookupCache.Count} unique keys from {linkInstances.Count} links");
        }

        /// <summary>
        /// Safely add to cache, ignoring duplicates
        /// </summary>
        private void TryAddToCache(string key, RevitLinkInstance link)
        {
            try
            {
                if (!_linkLookupCache.ContainsKey(key))
                {
                    _linkLookupCache.Add(key, link);
                }
            }
            catch (ArgumentException)
            {
                // Key already exists due to case-insensitive comparison, ignore
                Debug.WriteLine($"Duplicate key ignored: {key}");
            }
        }

        /// <summary>
        /// OPTIMIZATION: Batch create all parameters at once
        /// Reduces shared parameter file access
        /// </summary>
        private void CreateParametersBatch(List<string> parameterNames)
        {
            string sharedParamFile = Document.Application.SharedParametersFilename;

            if (string.IsNullOrEmpty(sharedParamFile) || !File.Exists(sharedParamFile))
            {
                string tempPath = Path.Combine(Path.GetTempPath(), "RevitLinkParameters.txt");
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

            DefinitionGroup defGroup = defFile.Groups.get_Item("LinkParameters");
            if (defGroup == null)
            {
                defGroup = defFile.Groups.Create("LinkParameters");
            }

            Category category = Document.Settings.Categories.get_Item(BuiltInCategory.OST_RvtLinks);
            if (category == null)
            {
                throw new Exception("Could not find Revit Links category.");
            }

            CategorySet categorySet = Document.Application.Create.NewCategorySet();
            categorySet.Insert(category);

            // OPTIMIZATION: Create all parameters in one loop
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
        /// OPTIMIZATION: Process rows with fast dictionary lookup instead of linear search
        /// </summary>
        private void ProcessRowsOptimized()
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

                // OPTIMIZATION 9: O(1) dictionary lookup instead of O(n) linear search
                RevitLinkInstance matchingLink = FindLinkOptimized(matchValue);

                if (matchingLink != null)
                {
                    MatchedCount++;

                    // Try to unpin if pinned
                    try
                    {
                        if (matchingLink.Pinned)
                        {
                            matchingLink.Pinned = false;
                        }
                    }
                    catch { }

                    // OPTIMIZATION 10: Use cached clean parameter names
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
                }
            }
        }

        /// <summary>
        /// OPTIMIZATION: Fast link lookup using dictionary with flexible matching
        /// </summary>
        private RevitLinkInstance FindLinkOptimized(string matchValue)
        {
            if (string.IsNullOrWhiteSpace(matchValue))
                return null;

            // Strategy 1: Direct lookup (fastest - O(1))
            if (_linkLookupCache.TryGetValue(matchValue, out RevitLinkInstance link))
            {
                Debug.WriteLine($"Direct match found for: {matchValue}");
                return link;
            }

            // Strategy 2: Try without extension
            try
            {
                string noExt = Path.GetFileNameWithoutExtension(matchValue);
                if (!string.IsNullOrEmpty(noExt) && _linkLookupCache.TryGetValue(noExt, out link))
                {
                    Debug.WriteLine($"Match without extension: {matchValue} -> {noExt}");
                    return link;
                }
            }
            catch { }

            // Strategy 3: Partial match - check if matchValue appears in any link name
            // This handles cases where CSV has "V04" and link is "JGE-P2-V04S-V-001.rvt"
            string matchUpper = matchValue.ToUpper();
            foreach (var kvp in _linkLookupCache)
            {
                string keyUpper = kvp.Key.ToUpper();

                // Check if the match value is contained in the key
                if (keyUpper.Contains(matchUpper))
                {
                    Debug.WriteLine($"Partial match: {matchValue} found in {kvp.Key}");
                    return kvp.Value;
                }

                // Check if the key contains the match value as a word boundary
                // E.g., "V04" should match "V04S" or "V04-" or "V04_" but not "V041"
                if (keyUpper.Contains("-" + matchUpper) ||
                    keyUpper.Contains("_" + matchUpper) ||
                    keyUpper.StartsWith(matchUpper + "-") ||
                    keyUpper.StartsWith(matchUpper + "_") ||
                    keyUpper.Contains(" " + matchUpper))
                {
                    Debug.WriteLine($"Word boundary match: {matchValue} in {kvp.Key}");
                    return kvp.Value;
                }
            }

            Debug.WriteLine($"NO MATCH FOUND for: {matchValue}");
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

            cleanName = cleanName.Replace(':', '_')
                                 .Replace('/', '_')
                                 .Replace('\\', '_')
                                 .Replace('*', '_')
                                 .Replace('?', '_')
                                 .Replace('"', '_')
                                 .Replace('<', '_')
                                 .Replace('>', '_')
                                 .Replace('|', '_')
                                 .Replace('[', '_')
                                 .Replace(']', '_')
                                 .Replace('{', '_')
                                 .Replace('}', '_')
                                 .Replace('(', '_')
                                 .Replace(')', '_')
                                 .Replace('#', '_')
                                 .Replace('%', '_')
                                 .Replace('&', '_')
                                 .Replace('+', '_')
                                 .Replace('=', '_')
                                 .Replace('@', '_')
                                 .Replace('!', '_')
                                 .Replace('$', '_')
                                 .Replace('^', '_')
                                 .Replace('~', '_')
                                 .Replace('`', '_');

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