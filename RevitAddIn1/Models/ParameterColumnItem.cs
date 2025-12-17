using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace RevitAddin1.Models
{
    /// <summary>
    /// Represents a column from the CSV/Excel file that can be imported as a parameter
    /// </summary>
    public class ParameterColumnItem : INotifyPropertyChanged
    {
        private bool _isSelected;
        private string _columnName;
        private bool _parameterExists;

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

        /// <summary>
        /// Gets or sets whether this parameter is selected for import
        /// </summary>
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }

        /// <summary>
        /// Gets or sets the name of the column/parameter
        /// </summary>
        public string ColumnName
        {
            get => _columnName;
            set => SetProperty(ref _columnName, value);
        }

        /// <summary>
        /// Gets or sets whether this parameter already exists in the Revit project
        /// </summary>
        public bool ParameterExists
        {
            get => _parameterExists;
            set => SetProperty(ref _parameterExists, value);
        }

        /// <summary>
        /// Gets the status text to display in the UI
        /// Returns "Exists" if parameter exists, "Will Create" if it will be created
        /// </summary>
        public string StatusText => ParameterExists ? "Exists" : "Will Create";
    }
}