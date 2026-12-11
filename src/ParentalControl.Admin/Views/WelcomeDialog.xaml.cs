using System.Windows;
using System.Windows.Input;
using ParentalControl.Core.Security;

namespace ParentalControl.Admin.Views;

public partial class WelcomeDialog : Window
{
    public WelcomeDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => PasswordBox.Focus();
    }

    private void GetStarted_Click(object sender, RoutedEventArgs e) => TrySubmit();
    private void ConfirmBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) TrySubmit(); }

    private void TrySubmit()
    {
        ErrorText.Visibility = Visibility.Collapsed;

        if (PasswordBox.Password.Length < 4)
        {
            ErrorText.Text = "Password must be at least 4 characters.";
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        if (PasswordBox.Password != ConfirmBox.Password)
        {
            ErrorText.Text = "Passwords do not match.";
            ErrorText.Visibility = Visibility.Visible;
            ConfirmBox.Clear();
            ConfirmBox.Focus();
            return;
        }

        AdminPassword.Set(PasswordBox.Password);
        DialogResult = true;
    }
}
