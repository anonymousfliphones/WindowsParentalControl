using System.Windows;
using System.Windows.Input;
using ParentalControl.Core.Security;

namespace ParentalControl.Admin.Views;

public partial class ChangePasswordDialog : Window
{
    public ChangePasswordDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => CurrentBox.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e) => TrySave();
    private void ConfirmBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) TrySave(); }

    private void TrySave()
    {
        ErrorText.Visibility = Visibility.Collapsed;

        if (!AdminPassword.Verify(CurrentBox.Password))
        {
            ShowError("Current password is incorrect.");
            CurrentBox.Clear();
            CurrentBox.Focus();
            return;
        }

        if (NewBox.Password.Length < 4)
        {
            ShowError("New password must be at least 4 characters.");
            NewBox.Focus();
            return;
        }

        if (NewBox.Password != ConfirmBox.Password)
        {
            ShowError("New passwords do not match.");
            ConfirmBox.Clear();
            ConfirmBox.Focus();
            return;
        }

        AdminPassword.Set(NewBox.Password);
        MessageBox.Show(this, "Admin password changed.", "Password Changed",
            MessageBoxButton.OK, MessageBoxImage.Information);
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
