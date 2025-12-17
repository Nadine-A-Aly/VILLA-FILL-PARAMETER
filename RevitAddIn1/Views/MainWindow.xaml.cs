using System.Windows;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitAddIn1.ViewModels;

namespace RevitAddIn1.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow(Document doc, UIDocument uidoc)
            : this(new MainWindowViewModel(doc, uidoc))
        {
        }

        public MainWindow(MainWindowViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            viewModel.SetWindow(this);
        }
    }
}