using Autodesk.Revit.Attributes;
using Nice3point.Revit.Toolkit.External;
using RevitAddIn1.ViewModels;
using RevitAddIn1.Views;
using Autodesk.Revit.DB;
using System;
using System.Windows;

namespace RevitAddIn1.Commands
{
    /// <summary>
    ///     External command entry point
    /// </summary>
    [UsedImplicitly]
    [Transaction(TransactionMode.Manual)]
    public class StartupCommand : ExternalCommand
    {
        public override void Execute()
        {
            try
            {
                System.Diagnostics.Debug.WriteLine("Testing transaction capability...");

                using (Transaction trans = new Transaction(Document, "Test Transaction"))
                {
                    TransactionStatus status = trans.Start();

                    System.Diagnostics.Debug.WriteLine($"Transaction start status: {status}");

                    if (status == TransactionStatus.Started)
                    {
                        System.Diagnostics.Debug.WriteLine("Transaction started successfully!");
                        trans.RollBack();
                    }
                    else
                    {
                        MessageBox.Show($"Transaction failed to start!\n\nStatus: {status}\n\n" +
                                      "The document may not be editable. Try:\n" +
                                      "1. Creating a new project\n" +
                                      "2. Linking a Revit file\n" +
                                      "3. Running the command again",
                            "Transaction Test Failed",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Transaction test FAILED:\n\n{ex.Message}\n\n" +
                              $"Type: {ex.GetType().Name}\n\n" +
                              "The document cannot be modified. Please:\n" +
                              "1. Create a NEW project (not workshared)\n" +
                              "2. Link a Revit file into it\n" +
                              "3. Save the project\n" +
                              "4. Try running the command again",
                    "Critical Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);

                System.Diagnostics.Debug.WriteLine($"Transaction test exception: {ex.Message}\nStack: {ex.StackTrace}");
                return;
            }

            var viewModel = new MainWindowViewModel(Document, UiDocument);
            var view = new MainWindow(viewModel);
            view.Show(UiApplication.MainWindowHandle);
        }
    }
}