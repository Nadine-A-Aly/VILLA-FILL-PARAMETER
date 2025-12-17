using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Win32;
using RevitAddin1.Models;
using RevitAddin1.Themes;
using RevitAddIn1.Handlers;
using RevitAddIn1.Utilities;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WpfColor = System.Windows.Media.Color;
using WpfColors = System.Windows.Media.Colors;
using WpfPoint = System.Windows.Point;

namespace RevitAddIn1.ViewModels
{
    public sealed class MainWindowViewModel : INotifyPropertyChanged
    {
        private readonly Document _doc;
        private readonly UIDocument _uidoc;
        private readonly LinkParameterImportHandler _importHandler;
        private readonly ExternalEvent _importEvent;

        private bool _isLightTheme;
        private LightThemeStyle _lightThemeStyle = LightThemeStyle.ClassicGray;
        private Window _currentWindow;

        // Link Parameter Importer Properties
        private string _selectedFilePath;
        private string _statusMessage;
        private bool _isProcessing;
        private string _selectedMatchColumn;
        private List<Dictionary<string, string>> _excelData;
        private ObservableCollection<ParameterColumnItem> _availableColumns;
        private ObservableCollection<string> _matchColumns;
        private int _currentTabIndex;

        // INotifyPropertyChanged Implementation
        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private bool SetProperty<T>(ref T storage, T value, [CallerMemberName] string propertyName = null)
        {
            if (Equals(storage, value))
                return false;

            storage = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        // Window Commands
        public ICommand CloseWindow { get; }
        public ICommand MaximizeRestoreCommand { get; }
        public ICommand MinimizeWindow { get; }
        public ICommand DragWindowCommand { get; }
        public ICommand BackCommand { get; }
        public ICommand NextCommand { get; }
        public ICommand CycleLightThemeCommand { get; }
        public ICommand LoadedCommand { get; }
        public ICommand ThemeToggleCommand { get; }

        // Link Parameter Importer Commands
        public ICommand BrowseFileCommand { get; }
        public ICommand ProcessDataCommand { get; }
        public ICommand SelectAllCommand { get; }
        public ICommand DeselectAllCommand { get; }
        public ICommand SwitchToTab1Command { get; }
        public ICommand SwitchToTab2Command { get; }
        public ICommand SwitchToTab3Command { get; }

        // Properties
        public string SelectedFilePath
        {
            get => _selectedFilePath;
            set => SetProperty(ref _selectedFilePath, value);
        }

        public string StatusMessage
        {
            get => _statusMessage;
            set => SetProperty(ref _statusMessage, value);
        }

        public bool IsProcessing
        {
            get => _isProcessing;
            set => SetProperty(ref _isProcessing, value);
        }

        public string SelectedMatchColumn
        {
            get => _selectedMatchColumn;
            set => SetProperty(ref _selectedMatchColumn, value);
        }

        public ObservableCollection<ParameterColumnItem> AvailableColumns
        {
            get => _availableColumns;
            set => SetProperty(ref _availableColumns, value);
        }

        public ObservableCollection<string> MatchColumns
        {
            get => _matchColumns;
            set => SetProperty(ref _matchColumns, value);
        }

        public int CurrentTabIndex
        {
            get => _currentTabIndex;
            set => SetProperty(ref _currentTabIndex, value);
        }

        public bool IsLightTheme
        {
            get => _isLightTheme;
            set
            {
                System.Diagnostics.Debug.WriteLine($"IsLightTheme changing from {_isLightTheme} to {value}");
                if (_isLightTheme != value)
                {
                    _isLightTheme = value;
                    OnPropertyChanged();
                    UpdateTheme(value);
                }
            }
        }

        public LightThemeStyle LightThemeStyle
        {
            get => _lightThemeStyle;
            set
            {
                if (_lightThemeStyle != value)
                {
                    _lightThemeStyle = value;
                    OnPropertyChanged();
                    if (_isLightTheme)
                    {
                        UpdateTheme(true);
                    }
                }
            }
        }

        public string CurrentLightThemeName => _lightThemeStyle.ToString();

        // Constructor
        public MainWindowViewModel(Document doc, UIDocument uidoc)
        {
            _doc = doc;
            _uidoc = uidoc;

            // Initialize the External Event Handler
            _importHandler = new LinkParameterImportHandler { Document = doc };
            _importEvent = ExternalEvent.Create(_importHandler);

            // Initialize Window Commands
            CloseWindow = new RelayCommand<object>(ExecuteClose);
            MaximizeRestoreCommand = new RelayCommand<object>(ExecuteMaximizeRestore);
            MinimizeWindow = new RelayCommand<object>(ExecuteMinimize);
            DragWindowCommand = new RelayCommand<object>(ExecuteDragWindow);
            BackCommand = new RelayCommand(ExecuteBack);
            NextCommand = new RelayCommand(ExecuteNext);
            CycleLightThemeCommand = new RelayCommand(ExecuteCycleLightTheme);
            LoadedCommand = new RelayCommand(ExecuteLoaded);
            ThemeToggleCommand = new RelayCommand<object>(ExecuteThemeToggle);

            // Initialize Link Parameter Importer Commands
            BrowseFileCommand = new RelayCommand(ExecuteBrowseFile);
            ProcessDataCommand = new RelayCommand(ExecuteProcessData, CanExecuteProcessData);
            SelectAllCommand = new RelayCommand(ExecuteSelectAll);
            DeselectAllCommand = new RelayCommand(ExecuteDeselectAll);
            SwitchToTab1Command = new RelayCommand(() => CurrentTabIndex = 0);
            SwitchToTab2Command = new RelayCommand(() => CurrentTabIndex = 1);
            SwitchToTab3Command = new RelayCommand(() => CurrentTabIndex = 2);

            // Initialize Collections
            AvailableColumns = new ObservableCollection<ParameterColumnItem>();
            MatchColumns = new ObservableCollection<string>();

            // Initialize Default Values
            _isLightTheme = false;
            CurrentTabIndex = 0;
            StatusMessage = "Please select a CSV file to begin.";
        }

        // Window Management Methods
        public void SetWindow(Window window)
        {
            _currentWindow = window;
        }

        public void UpdateTheme(bool isLight)
        {
            System.Diagnostics.Debug.WriteLine($"UpdateTheme called with isLight: {isLight}, style: {_lightThemeStyle}");

            try
            {
                ResourceDictionary resources = null;

                if (_currentWindow?.Resources != null && _currentWindow.Resources.MergedDictionaries.Count > 0)
                {
                    resources = _currentWindow.Resources.MergedDictionaries[0];
                }
                // ✅ Application.Current lines removed

                if (resources == null)
                {
                    System.Diagnostics.Debug.WriteLine("No resources found for theme update");
                    return;
                }

                System.Diagnostics.Debug.WriteLine($"Updating theme in resources with {resources.Count} items");

                var themeColors = isLight ? GetLightThemeColors(_lightThemeStyle) : GetDarkThemeColors();

                foreach (var colorPair in themeColors)
                {
                    if (resources.Contains(colorPair.Key))
                    {
                        resources[colorPair.Key] = colorPair.Value;
                    }
                    else
                    {
                        resources.Add(colorPair.Key, colorPair.Value);
                    }
                }

                System.Diagnostics.Debug.WriteLine($"Theme updated successfully to {(isLight ? $"Light ({_lightThemeStyle})" : "Dark")}");

                if (_currentWindow != null)
                {
                    _currentWindow.InvalidateVisual();
                    _currentWindow.UpdateLayout();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Theme switching error: {ex.Message}");
            }
        }

        private Dictionary<string, WpfColor> GetDarkThemeColors()
        {
            return new Dictionary<string, WpfColor>
            {
                ["ThemePrimaryDarkColor"] = WpfColor.FromRgb(0x1A, 0x33, 0x33),
                ["ThemeSecondaryColor"] = WpfColor.FromRgb(0x2D, 0x5A, 0x5A),
                ["ThemeWindowGradient1"] = WpfColor.FromRgb(0x51, 0x6B, 0x6E),
                ["ThemeWindowGradient2"] = WpfColor.FromRgb(0x2D, 0x44, 0x47),
                ["ThemeWindowGradient3"] = WpfColor.FromRgb(0x13, 0x28, 0x2B),
                ["ThemeTextColor"] = WpfColors.White,
                ["ThemeContentBackground"] = WpfColors.White,
                ["ThemeContentText"] = WpfColors.Black,
                ["TabHoverColor"] = WpfColor.FromRgb(0x4A, 0x7A, 0x7A),
                ["ButtonHoverColor"] = WpfColor.FromRgb(0x3A, 0x6A, 0x6A)
            };
        }

        private Dictionary<string, WpfColor> GetLightThemeColors(LightThemeStyle style)
        {
            Dictionary<string, WpfColor> colorDict;

            switch (style)
            {
                case LightThemeStyle.ClassicGray:
                    colorDict = LightThemeVariations.GetClassicGrayGradient();
                    break;
                case LightThemeStyle.BlueGray:
                    colorDict = LightThemeVariations.GetBlueGrayGradient();
                    break;
                case LightThemeStyle.WarmGray:
                    colorDict = LightThemeVariations.GetWarmGrayGradient();
                    break;
                case LightThemeStyle.Steel:
                    colorDict = LightThemeVariations.GetSteelGradient();
                    break;
                default:
                    colorDict = LightThemeVariations.GetClassicGrayGradient();
                    break;
            }

            return colorDict;
        }

        private void ExecuteCycleLightTheme()
        {
            var values = (LightThemeStyle[])Enum.GetValues(typeof(LightThemeStyle));
            var currentIndex = Array.IndexOf(values, _lightThemeStyle);
            var nextIndex = (currentIndex + 1) % values.Length;
            LightThemeStyle = values[nextIndex];

            System.Diagnostics.Debug.WriteLine($"Cycled to light theme: {_lightThemeStyle}");
        }

        private void ExecuteMinimize(object obj)
        {
            if (obj is Window window)
                window.WindowState = WindowState.Minimized;
        }

        private void ExecuteMaximizeRestore(object obj)
        {
            if (obj is Window window)
            {
                window.WindowState = window.WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized;
            }
        }

        private void ExecuteClose(object obj)
        {
            if (obj is Window window)
                window.Close();
        }

        private void ExecuteDragWindow(object obj)
        {
            if (obj is Window window && Mouse.LeftButton == MouseButtonState.Pressed)
            {
                if (window.WindowState == WindowState.Maximized)
                {
                    WpfPoint mousePos = Mouse.GetPosition(window);
                    double percentX = mousePos.X / window.ActualWidth;
                    window.WindowState = WindowState.Normal;
                    var screenPos = window.PointToScreen(mousePos);
                    window.Left = screenPos.X - (window.ActualWidth * percentX);
                    window.Top = screenPos.Y - mousePos.Y;
                }
                try
                {
                    window.DragMove();
                }
                catch (InvalidOperationException)
                {
                    // Handle edge case
                }
            }
        }

        private void ExecuteBack()
        {
            // Implement your back navigation logic here
        }

        private void ExecuteNext()
        {
            // Implement your next navigation logic here
        }

        private void ExecuteLoaded()
        {
            UpdateTheme(_isLightTheme);
        }

        private void ExecuteThemeToggle(object param)
        {
            if (param is bool isLight)
            {
                IsLightTheme = isLight;
            }
        }

        // ==================== LINK PARAMETER IMPORTER METHODS ====================

        private void ExecuteBrowseFile()
        {
            var openFileDialog = new OpenFileDialog
            {
                Title = "Select CSV File",
                Filter = "CSV Files (*.csv)|*.csv|All Files (*.*)|*.*",
                FilterIndex = 1
            };

            if (openFileDialog.ShowDialog() == true)
            {
                SelectedFilePath = openFileDialog.FileName;
                LoadFileData();
            }
        }

        private void LoadFileData()
        {
            try
            {
                IsProcessing = true;
                StatusMessage = "Loading file...";

                // Validate file path
                if (string.IsNullOrWhiteSpace(SelectedFilePath))
                {
                    StatusMessage = "No file selected.";
                    return;
                }

                if (!File.Exists(SelectedFilePath))
                {
                    StatusMessage = "File does not exist.";
                    MessageBox.Show($"The selected file does not exist:\n\n{SelectedFilePath}",
                        "File Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // Check for invalid path characters
                try
                {
                    Path.GetFullPath(SelectedFilePath);
                }
                catch (Exception pathEx)
                {
                    StatusMessage = "Invalid file path.";
                    MessageBox.Show($"The file path contains invalid characters:\n\n{pathEx.Message}",
                        "Invalid Path", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                _excelData = CsvReaderHelper.ReadCsv(SelectedFilePath);

                if (_excelData == null || _excelData.Count == 0)
                {
                    StatusMessage = "No data found in file.";
                    MessageBox.Show("The CSV file is empty or contains no valid data.",
                        "No Data", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var headers = _excelData[0].Keys.ToList();

                AvailableColumns.Clear();
                MatchColumns.Clear();

                foreach (var header in headers)
                {
                    bool exists = CheckParameterExists(header);
                    AvailableColumns.Add(new ParameterColumnItem
                    {
                        ColumnName = header,
                        ParameterExists = exists,
                        IsSelected = false
                    });

                    MatchColumns.Add(header);
                }

                if (MatchColumns.Count > 0)
                {
                    SelectedMatchColumn = MatchColumns[0];
                }

                StatusMessage = $"File loaded: {_excelData.Count} rows, {headers.Count} columns found.";
            }
            catch (UnauthorizedAccessException)
            {
                StatusMessage = "Access denied to file.";
                MessageBox.Show("Access denied. The file may be open in another program or you don't have permission to read it.",
                    "Access Denied", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (IOException ioEx)
            {
                StatusMessage = $"File error: {ioEx.Message}";
                MessageBox.Show($"Error reading file:\n\n{ioEx.Message}\n\nMake sure the file is not open in Excel or another program.",
                    "File Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error loading file: {ex.Message}";
                MessageBox.Show($"Error loading file:\n\n{ex.Message}\n\nPath: {SelectedFilePath}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsProcessing = false;
            }
        }

        private bool CheckParameterExists(string parameterName)
        {
            BindingMap bindingMap = _doc.ParameterBindings;
            DefinitionBindingMapIterator iterator = bindingMap.ForwardIterator();

            while (iterator.MoveNext())
            {
                Definition definition = iterator.Key;
                if (definition.Name.Equals(parameterName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private void ExecuteSelectAll()
        {
            foreach (var column in AvailableColumns)
            {
                column.IsSelected = true;
            }
        }

        private void ExecuteDeselectAll()
        {
            foreach (var column in AvailableColumns)
            {
                column.IsSelected = false;
            }
        }

        private bool CanExecuteProcessData()
        {
            return !string.IsNullOrEmpty(SelectedFilePath) &&
                   AvailableColumns != null &&
                   AvailableColumns.Any(c => c.IsSelected) &&
                   !string.IsNullOrEmpty(SelectedMatchColumn) &&
                   !IsProcessing;
        }

        private void ExecuteProcessData()
        {
            try
            {
                IsProcessing = true;
                StatusMessage = "Processing data...";

                var selectedColumns = AvailableColumns.Where(c => c.IsSelected).Select(c => c.ColumnName).ToList();

                // Prepare data for the handler
                _importHandler.SelectedColumns = selectedColumns;
                _importHandler.ExcelData = _excelData;
                _importHandler.SelectedMatchColumn = SelectedMatchColumn;

                // Raise the external event
                _importEvent.Raise();

                // Wait a bit for the event to process
                System.Threading.Thread.Sleep(100);

                // Check the results after a short delay
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        CheckImportResults();
                    }),
                    System.Windows.Threading.DispatcherPriority.Background);
            }
            catch (Exception ex)
            {
                StatusMessage = $"Error: {ex.Message}";
                MessageBox.Show($"Error processing data:\n\n{ex.Message}",
                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                IsProcessing = false;
            }
        }

        private void CheckImportResults()
        {
            // Poll for completion
            if (_importEvent.IsPending)
            {
                // Still processing, check again in a bit
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                    new Action(() => CheckImportResults()),
                    System.Windows.Threading.DispatcherPriority.Background);
                return;
            }

            IsProcessing = false;

            if (_importHandler.Success)
            {
                string resultMessage = $"Import completed!\n\n" +
                                     $"✓ Parameters created: {_importHandler.NewParametersCount}\n" +
                                     $"✓ Link instances matched: {_importHandler.MatchedCount} of {_excelData.Count}\n" +
                                     $"✓ Parameter values updated: {_importHandler.UpdatedCount}\n";

                if (_importHandler.UnmatchedRows.Count > 0)
                {
                    resultMessage += $"\n⚠ Unmatched rows: {_importHandler.UnmatchedRows.Count}\n";
                    if (_importHandler.UnmatchedRows.Count <= 5)
                    {
                        resultMessage += string.Join("\n", _importHandler.UnmatchedRows.Select(r => $"  • {r}"));
                    }
                    else
                    {
                        resultMessage += string.Join("\n", _importHandler.UnmatchedRows.Take(5).Select(r => $"  • {r}"));
                        resultMessage += $"\n  ... and {_importHandler.UnmatchedRows.Count - 5} more";
                    }
                }

                StatusMessage = $"Success! Created {_importHandler.NewParametersCount} params, matched {_importHandler.MatchedCount}/{_excelData.Count}, updated {_importHandler.UpdatedCount} values.";

                MessageBox.Show(resultMessage, "Import Complete",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                StatusMessage = "Import failed - see error details";

                // Show detailed error with full stack trace
                string detailedError = $"Import failed!\n\n{_importHandler.ErrorMessage}";

                // Copy error to clipboard for easy debugging
                try
                {
                    System.Windows.Clipboard.SetText(detailedError);
                    detailedError += "\n\n(Error copied to clipboard)";
                }
                catch { }

                MessageBox.Show(detailedError, "Import Failed - Detailed Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    // RelayCommand Implementation
    public class RelayCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;

        public RelayCommand(Action execute, Func<bool> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        public bool CanExecute(object parameter)
        {
            return _canExecute?.Invoke() ?? true;
        }

        public void Execute(object parameter)
        {
            _execute();
        }
    }

    public class RelayCommand<T> : ICommand
    {
        private readonly Action<T> _execute;
        private readonly Func<T, bool> _canExecute;

        public RelayCommand(Action<T> execute, Func<T, bool> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }

        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        public bool CanExecute(object parameter)
        {
            return _canExecute?.Invoke((T)parameter) ?? true;
        }

        public void Execute(object parameter)
        {
            _execute((T)parameter);
        }
    }
}