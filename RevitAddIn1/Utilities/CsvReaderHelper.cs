using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RevitAddIn1.Utilities
{
    /// <summary>
    /// Enhanced CSV reader with proper handling of quotes, commas, and special characters
    /// </summary>
    public static class CsvReaderHelper
    {
        /// <summary>
        /// Reads a CSV file and returns a list of dictionaries (each row as a dictionary)
        /// </summary>
        public static List<Dictionary<string, string>> ReadCsv(string filePath, char delimiter = ',')
        {
            var data = new List<Dictionary<string, string>>();

            try
            {
                // Auto-detect delimiter if default comma doesn't work well
                if (delimiter == ',')
                {
                    delimiter = DetectDelimiter(filePath);
                }

                var lines = File.ReadAllLines(filePath, Encoding.UTF8);

                if (lines.Length == 0)
                    return data;

                // Parse header row
                var headers = ParseCsvLine(lines[0], delimiter);

                // Clean headers (trim whitespace)
                headers = headers.Select(h => h.Trim()).ToArray();

                // Parse data rows
                for (int i = 1; i < lines.Length; i++)
                {
                    // Skip empty lines
                    if (string.IsNullOrWhiteSpace(lines[i]))
                        continue;

                    var values = ParseCsvLine(lines[i], delimiter);
                    var row = new Dictionary<string, string>();

                    for (int j = 0; j < headers.Length; j++)
                    {
                        string value = j < values.Length ? values[j].Trim() : string.Empty;
                        row[headers[j]] = value;
                    }

                    data.Add(row);
                }
            }
            catch (Exception ex)
            {
                throw new Exception($"Error reading CSV file: {ex.Message}", ex);
            }

            return data;
        }

        /// <summary>
        /// Parses a single CSV line, properly handling quoted values and embedded delimiters
        /// </summary>
        private static string[] ParseCsvLine(string line, char delimiter)
        {
            var values = new List<string>();
            var currentValue = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];

                if (c == '"')
                {
                    // Check if this is an escaped quote (double quote)
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        currentValue.Append('"');
                        i++; // Skip the next quote
                    }
                    else
                    {
                        inQuotes = !inQuotes;
                    }
                }
                else if (c == delimiter && !inQuotes)
                {
                    // End of field
                    values.Add(currentValue.ToString());
                    currentValue.Clear();
                }
                else
                {
                    currentValue.Append(c);
                }
            }

            // Add the last value
            values.Add(currentValue.ToString());

            return values.ToArray();
        }

        /// <summary>
        /// Detects the delimiter used in the CSV file
        /// </summary>
        public static char DetectDelimiter(string filePath)
        {
            char[] possibleDelimiters = { ',', ';', '\t', '|' };

            var firstLine = File.ReadLines(filePath, Encoding.UTF8).FirstOrDefault();

            if (string.IsNullOrEmpty(firstLine))
                return ',';

            // Count occurrences of each delimiter
            var delimiterCounts = possibleDelimiters.ToDictionary(
                d => d,
                d => firstLine.Count(c => c == d)
            );

            // Return the delimiter with the highest count
            return delimiterCounts.OrderByDescending(kvp => kvp.Value).First().Key;
        }

        /// <summary>
        /// Validates that the CSV file has data
        /// </summary>
        public static bool ValidateCsvFile(string filePath, out string errorMessage)
        {
            errorMessage = string.Empty;

            if (!File.Exists(filePath))
            {
                errorMessage = "File does not exist.";
                return false;
            }

            try
            {
                var lines = File.ReadAllLines(filePath, Encoding.UTF8);

                if (lines.Length < 2)
                {
                    errorMessage = "File must contain at least a header row and one data row.";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = $"Error validating file: {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// Gets the column headers from a CSV file
        /// </summary>
        public static string[] GetHeaders(string filePath, char delimiter = ',')
        {
            var firstLine = File.ReadLines(filePath, Encoding.UTF8).FirstOrDefault();

            if (string.IsNullOrEmpty(firstLine))
                return new string[0];

            return ParseCsvLine(firstLine, delimiter)
                .Select(h => h.Trim())
                .ToArray();
        }
    }
}