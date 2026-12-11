using System.Windows;
using System.Windows.Input;
using ParentalControl.Core.Security;

namespace ParentalControl.Admin.Views;

public partial class MasterCodeDialog : Window
{
    public MasterCodeDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => CodeBox.Focus();
    }

    private void OK_Click(object sender, RoutedEventArgs e) => TrySubmit();
    private void CodeBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) TrySubmit(); }

    private void TrySubmit()
    {
        ErrorText.Visibility = Visibility.Collapsed;
        if (!AdminPassword.Verify(CodeBox.Password))
        {
            ErrorText.Text = "Incorrect password. Try again.";
            ErrorText.Visibility = Visibility.Visible;
            CodeBox.Clear();
            CodeBox.Focus();
            return;
        }
        DialogResult = true;
    }
}
